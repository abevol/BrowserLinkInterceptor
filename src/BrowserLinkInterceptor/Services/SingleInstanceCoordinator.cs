using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace BrowserLinkInterceptor.Services;

/// <summary>
/// 基于命名互斥体和命名管道的单实例协调器，将后续拦截到的链接转发给已运行窗口。
/// </summary>
public sealed class SingleInstanceCoordinator : IDisposable
{
    public const string DefaultMutexName = @"Local\BrowserLinkInterceptor_SingleInstance_v1";
    public const string DefaultPipeName = "BrowserLinkInterceptor_Pipe_v1";

    private readonly string _mutexName;
    private readonly string _pipeName;
    private Mutex? _mutex;
    private bool _ownsMutex;
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private bool _disposed;

    private sealed record PipePayload(string? Url);

    public SingleInstanceCoordinator(
        string mutexName = DefaultMutexName,
        string pipeName = DefaultPipeName)
    {
        _mutexName = mutexName;
        _pipeName = pipeName;
    }

    public bool TryAcquirePrimary()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_ownsMutex && _mutex is not null)
        {
            return true;
        }

        var mutex = new Mutex(false, _mutexName, out var createdNew);
        if (createdNew)
        {
            _mutex = mutex;
            _ownsMutex = true;
            return true;
        }

        mutex.Dispose();
        return false;
    }

    public async Task<bool> SendToPrimaryAsync(string? url, TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.Out,
                PipeOptions.Asynchronous);

            var timeoutMs = Math.Max(100, (int)timeout.TotalMilliseconds);
            await client.ConnectAsync(timeoutMs).ConfigureAwait(false);

            var json = JsonSerializer.Serialize(new PipePayload(url));
            var bytes = Encoding.UTF8.GetBytes(json);
            await client.WriteAsync(bytes).ConfigureAwait(false);
            await client.FlushAsync().ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartListening(Action<string?> onMessageReceived)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(onMessageReceived);

        if (_listenTask is not null)
        {
            return;
        }

        _listenCts = new CancellationTokenSource();
        var ct = _listenCts.Token;
        _listenTask = Task.Run(() => ListenLoopAsync(onMessageReceived, ct), ct);
    }

    private async Task ListenLoopAsync(Action<string?> onMessageReceived, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                using var ms = new MemoryStream();
                await server.CopyToAsync(ms, ct).ConfigureAwait(false);
                var json = Encoding.UTF8.GetString(ms.ToArray());

                if (!string.IsNullOrWhiteSpace(json))
                {
                    var payload = JsonSerializer.Deserialize<PipePayload>(json);
                    if (payload is not null)
                    {
                        onMessageReceived(payload.Url);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (!ct.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(50, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _listenCts?.Cancel();
            _listenTask?.Wait(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // 忽略退出清理阶段的异步任务取消异常
        }
        finally
        {
            _listenCts?.Dispose();
            _listenCts = null;
            _listenTask = null;
        }

        if (_ownsMutex && _mutex is not null)
        {
            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
    }
}
