using BrowserLinkInterceptor.Services;
using Xunit;

namespace BrowserLinkInterceptor.Tests;

public class ClipboardHelperTests
{
    private sealed class FakeClipboardBackend : IClipboardNativeBackend
    {
        private readonly Queue<bool> _openResults = new();
        public List<string> CallLog { get; } = new();
        public IntPtr LastOwnerHwnd { get; private set; }
        public nuint AllocatedBytes { get; private set; }
        public char[]? CopiedChars { get; private set; }
        public bool FailSetClipboardData { get; set; }
        public IntPtr OpenClipboardWindowToReturn { get; set; }
        public string? ProcessNameToReturn { get; set; }
        public int LastErrorToReturn { get; set; } = 5;

        public void EnqueueOpenResults(params bool[] results)
        {
            foreach (var r in results)
            {
                _openResults.Enqueue(r);
            }
        }

        public bool OpenClipboard(IntPtr hWndNewOwner)
        {
            CallLog.Add("OpenClipboard");
            LastOwnerHwnd = hWndNewOwner;
            return _openResults.Count > 0 ? _openResults.Dequeue() : true;
        }

        public bool EmptyClipboard()
        {
            CallLog.Add("EmptyClipboard");
            return true;
        }

        public IntPtr SetClipboardData(uint uFormat, IntPtr hMem)
        {
            CallLog.Add($"SetClipboardData:{uFormat}");
            return FailSetClipboardData ? IntPtr.Zero : hMem;
        }

        public bool CloseClipboard()
        {
            CallLog.Add("CloseClipboard");
            return true;
        }

        public IntPtr GlobalAlloc(uint uFlags, nuint dwBytes)
        {
            CallLog.Add($"GlobalAlloc:{uFlags}:{dwBytes}");
            AllocatedBytes = dwBytes;
            return new IntPtr(0x1234);
        }

        public IntPtr GlobalLock(IntPtr hMem)
        {
            CallLog.Add("GlobalLock");
            return new IntPtr(0x5678);
        }

        public bool GlobalUnlock(IntPtr hMem)
        {
            CallLog.Add("GlobalUnlock");
            return true;
        }

        public IntPtr GlobalFree(IntPtr hMem)
        {
            CallLog.Add("GlobalFree");
            return IntPtr.Zero;
        }

        public void CopyUnicodeChars(IntPtr destination, char[] chars)
        {
            CallLog.Add("CopyUnicodeChars");
            CopiedChars = (char[])chars.Clone();
        }

        public IntPtr GetOpenClipboardWindow() => OpenClipboardWindowToReturn;

        public string? ResolveProcessName(IntPtr hWnd) => ProcessNameToReturn;

        public int GetLastError() => LastErrorToReturn;
    }

    [Fact]
    public void TrySetTextCore_PerformsSingleAtomicSequenceAndDoesNotFreeOnSuccess()
    {
        var backend = new FakeClipboardBackend();
        var owner = new IntPtr(0xABCD);
        const string url = "https://example.com/oauth?code=123&name=测试链接#hash";

        var ok = ClipboardHelper.TrySetTextCore(url, owner, backend, maxRetries: 5, retryDelayMs: 0, out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(owner, backend.LastOwnerHwnd);

        Assert.Equal(
            [
                "OpenClipboard",
                "EmptyClipboard",
                $"GlobalAlloc:{ClipboardHelper.GmemMoveable}:{(url.Length + 1) * sizeof(char)}",
                "GlobalLock",
                "CopyUnicodeChars",
                "GlobalUnlock",
                $"SetClipboardData:{ClipboardHelper.CfUnicodeText}",
                "CloseClipboard"
            ],
            backend.CallLog);

        Assert.DoesNotContain("GlobalFree", backend.CallLog);
        Assert.NotNull(backend.CopiedChars);
        Assert.Equal(url.Length + 1, backend.CopiedChars!.Length);
        Assert.Equal('\0', backend.CopiedChars[^1]);
        Assert.Equal(url, new string(backend.CopiedChars, 0, url.Length));
    }

    [Fact]
    public void TrySetTextCore_RetriesAndRecovers_WhenOpenClipboardTemporarilyFails()
    {
        var backend = new FakeClipboardBackend();
        backend.EnqueueOpenResults(false, false, false, true);

        var ok = ClipboardHelper.TrySetTextCore(
            "https://example.com/ok",
            IntPtr.Zero,
            backend,
            maxRetries: 5,
            retryDelayMs: 0,
            out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(4, backend.CallLog.Count(c => c == "OpenClipboard"));
        Assert.Equal(1, backend.CallLog.Count(c => c == "CloseClipboard"));
    }

    [Fact]
    public void TrySetTextCore_ReportsOccupyingProcess_WhenOpenClipboardPersistentlyFails()
    {
        var backend = new FakeClipboardBackend
        {
            OpenClipboardWindowToReturn = new IntPtr(0x9999),
            ProcessNameToReturn = "ClipboardTools"
        };
        backend.EnqueueOpenResults(false, false, false);

        var ok = ClipboardHelper.TrySetTextCore(
            "https://example.com",
            IntPtr.Zero,
            backend,
            maxRetries: 3,
            retryDelayMs: 0,
            out var error);

        Assert.False(ok);
        Assert.NotNull(error);
        Assert.Contains("ClipboardTools", error);
        Assert.DoesNotContain("CloseClipboard", backend.CallLog);
    }

    [Fact]
    public void TrySetTextCore_FreesGlobalMemoryAndClosesClipboard_WhenSetClipboardDataFails()
    {
        var backend = new FakeClipboardBackend
        {
            FailSetClipboardData = true,
            LastErrorToReturn = 1418
        };

        var ok = ClipboardHelper.TrySetTextCore(
            "https://example.com",
            IntPtr.Zero,
            backend,
            maxRetries: 1,
            retryDelayMs: 0,
            out var error);

        Assert.False(ok);
        Assert.NotNull(error);
        Assert.Contains("1418", error);
        Assert.Contains("GlobalFree", backend.CallLog);
        Assert.Contains("CloseClipboard", backend.CallLog);
    }

    [Fact]
    public void TrySetTextCore_HandlesEmptyStringWithNullTerminator()
    {
        var backend = new FakeClipboardBackend();

        var ok = ClipboardHelper.TrySetTextCore(
            string.Empty,
            IntPtr.Zero,
            backend,
            maxRetries: 1,
            retryDelayMs: 0,
            out var error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal((nuint)2, backend.AllocatedBytes);
        Assert.NotNull(backend.CopiedChars);
        Assert.Equal(['\0'], backend.CopiedChars!);
    }
}
