using System.Windows;
using BrowserLinkInterceptor.Services;

namespace BrowserLinkInterceptor;

public partial class App : System.Windows.Application
{
    private SingleInstanceCoordinator? _coordinator;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var parsed = CommandLineParser.Parse(e.Args);
        _coordinator = new SingleInstanceCoordinator();

        if (!_coordinator.TryAcquirePrimary())
        {
            var sent = await _coordinator.SendToPrimaryAsync(
                parsed.InterceptedUrl,
                TimeSpan.FromMilliseconds(2000));

            if (sent)
            {
                Shutdown(0);
                return;
            }

            // 若主实例刚刚退出导致发送失败，尝试重新抢占主实例
            if (!_coordinator.TryAcquirePrimary())
            {
                Shutdown(0);
                return;
            }
        }

        var window = new MainWindow();
        MainWindow = window;

        _coordinator.StartListening(incomingUrl =>
        {
            Dispatcher.BeginInvoke(() => window.HandleIncomingLink(incomingUrl));
        });

        window.Show();

        if (!string.IsNullOrEmpty(parsed.InterceptedUrl))
        {
            window.HandleIncomingLink(parsed.InterceptedUrl);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _coordinator?.Dispose();
        _coordinator = null;
        base.OnExit(e);
    }
}
