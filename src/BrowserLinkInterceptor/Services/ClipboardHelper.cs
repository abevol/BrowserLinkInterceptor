using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BrowserLinkInterceptor.Services;

internal interface IClipboardNativeBackend
{
    bool OpenClipboard(IntPtr hWndNewOwner);
    bool EmptyClipboard();
    IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    bool CloseClipboard();
    IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    IntPtr GlobalLock(IntPtr hMem);
    bool GlobalUnlock(IntPtr hMem);
    IntPtr GlobalFree(IntPtr hMem);
    void CopyUnicodeChars(IntPtr destination, char[] chars);
    IntPtr GetOpenClipboardWindow();
    string? ResolveProcessName(IntPtr hWnd);
    int GetLastError();
}

/// <summary>
/// 基于原生 Win32 剪贴板 API 的单次原子写入实现，彻底避免 WPF/OLE 双重开锁引发的 0x800401D0 冲突，
/// 同时使复制内容在程序退出后仍由系统原生保留。
/// </summary>
public static class ClipboardHelper
{
    internal const uint CfUnicodeText = 13;
    internal const uint GmemMoveable = 0x0002;
    private const int DefaultMaxRetries = 20;
    private const int DefaultRetryDelayMs = 25;

    private static readonly IClipboardNativeBackend DefaultBackend = new Win32ClipboardBackend();

    public static bool TrySetText(string text, out string? errorMessage)
        => TrySetText(text, IntPtr.Zero, out errorMessage);

    public static bool TrySetText(string text, IntPtr ownerWindowHandle, out string? errorMessage)
        => TrySetTextCore(
            text,
            ownerWindowHandle,
            DefaultBackend,
            DefaultMaxRetries,
            DefaultRetryDelayMs,
            out errorMessage);

    internal static bool TrySetTextCore(
        string text,
        IntPtr ownerWindowHandle,
        IClipboardNativeBackend backend,
        int maxRetries,
        int retryDelayMs,
        out string? errorMessage)
    {
        if (text is null)
        {
            errorMessage = "没有可复制的链接内容。";
            return false;
        }

        var opened = false;
        for (var attempt = 0; attempt < maxRetries; attempt++)
        {
            if (backend.OpenClipboard(ownerWindowHandle))
            {
                opened = true;
                break;
            }

            if (attempt < maxRetries - 1 && retryDelayMs > 0)
            {
                Thread.Sleep(retryDelayMs);
            }
        }

        if (!opened)
        {
            errorMessage = BuildLockedErrorMessage(backend);
            return false;
        }

        var hGlobal = IntPtr.Zero;
        var ownershipTransferred = false;

        try
        {
            if (!backend.EmptyClipboard())
            {
                var err = backend.GetLastError();
                errorMessage = $"清空剪贴板失败（Win32 错误码：{err}）。";
                return false;
            }

            var chars = new char[text.Length + 1];
            text.CopyTo(0, chars, 0, text.Length);
            chars[text.Length] = '\0';

            var byteCount = (nuint)(chars.Length * sizeof(char));
            hGlobal = backend.GlobalAlloc(GmemMoveable, byteCount);
            if (hGlobal == IntPtr.Zero)
            {
                var err = backend.GetLastError();
                errorMessage = $"分配剪贴板内存失败（Win32 错误码：{err}）。";
                return false;
            }

            var lockedPtr = backend.GlobalLock(hGlobal);
            if (lockedPtr == IntPtr.Zero)
            {
                var err = backend.GetLastError();
                errorMessage = $"锁定剪贴板内存失败（Win32 错误码：{err}）。";
                return false;
            }

            try
            {
                backend.CopyUnicodeChars(lockedPtr, chars);
            }
            finally
            {
                backend.GlobalUnlock(hGlobal);
            }

            if (backend.SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero)
            {
                var err = backend.GetLastError();
                errorMessage = $"写入剪贴板数据失败（Win32 错误码：{err}）。";
                return false;
            }

            // SetClipboardData 成功后由系统接管 hGlobal 所有权，绝不能再调用 GlobalFree
            ownershipTransferred = true;
            errorMessage = null;
            return true;
        }
        finally
        {
            if (!ownershipTransferred && hGlobal != IntPtr.Zero)
            {
                backend.GlobalFree(hGlobal);
            }

            backend.CloseClipboard();
        }
    }

    private static string BuildLockedErrorMessage(IClipboardNativeBackend backend)
    {
        var openHwnd = backend.GetOpenClipboardWindow();
        if (openHwnd != IntPtr.Zero)
        {
            var processName = backend.ResolveProcessName(openHwnd);
            if (!string.IsNullOrWhiteSpace(processName))
            {
                return $"剪贴板正被程序「{processName}」占用，请稍后重试。";
            }
        }

        var lastError = backend.GetLastError();
        return lastError != 0
            ? $"剪贴板正被其他程序占用，复制失败（Win32 错误码：{lastError}）。"
            : "剪贴板正被其他程序占用，请稍后重试。";
    }

    private sealed class Win32ClipboardBackend : IClipboardNativeBackend
    {
        public bool OpenClipboard(IntPtr hWndNewOwner) => NativeMethods.OpenClipboard(hWndNewOwner);

        public bool EmptyClipboard() => NativeMethods.EmptyClipboard();

        public IntPtr SetClipboardData(uint uFormat, IntPtr hMem) => NativeMethods.SetClipboardData(uFormat, hMem);

        public bool CloseClipboard() => NativeMethods.CloseClipboard();

        public IntPtr GlobalAlloc(uint uFlags, nuint dwBytes) => NativeMethods.GlobalAlloc(uFlags, dwBytes);

        public IntPtr GlobalLock(IntPtr hMem) => NativeMethods.GlobalLock(hMem);

        public bool GlobalUnlock(IntPtr hMem) => NativeMethods.GlobalUnlock(hMem);

        public IntPtr GlobalFree(IntPtr hMem) => NativeMethods.GlobalFree(hMem);

        public void CopyUnicodeChars(IntPtr destination, char[] chars)
            => Marshal.Copy(chars, 0, destination, chars.Length);

        public IntPtr GetOpenClipboardWindow() => NativeMethods.GetOpenClipboardWindow();

        public string? ResolveProcessName(IntPtr hWnd)
        {
            try
            {
                _ = NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
                if (pid == 0)
                {
                    return null;
                }

                using var proc = Process.GetProcessById((int)pid);
                return proc.ProcessName;
            }
            catch
            {
                return null;
            }
        }

        public int GetLastError() => Marshal.GetLastWin32Error();
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        public static extern IntPtr GetOpenClipboardWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalFree(IntPtr hMem);
    }
}
