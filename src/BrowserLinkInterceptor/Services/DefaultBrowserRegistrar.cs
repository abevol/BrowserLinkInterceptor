using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BrowserLinkInterceptor.Services;

public sealed record DefaultBrowserStatus(
    bool IsRegistered,
    string? RegisteredExecutablePath,
    bool IsExecutablePathCurrent,
    bool IsHttpDefault,
    bool IsHttpsDefault,
    string? CurrentHttpProgId,
    string? CurrentHttpsProgId,
    string? CurrentHttpFriendlyName,
    string? CurrentHttpsFriendlyName)
{
    public bool IsFullyDefault => IsHttpDefault && IsHttpsDefault;
}

/// <summary>
/// 负责在 HKCU 用户级注册表中注册、检测和注销本程序作为 Windows 浏览器候选项，
/// 并通过系统官方 ms-settings:defaultapps URI 引导用户完成默认浏览器切换。
/// </summary>
public sealed class DefaultBrowserRegistrar
{
    public const string AppKeyName = "BrowserLinkInterceptor";
    public const string ProgId = "BrowserLinkInterceptorURL";
    public const string DisplayName = "浏览器链接拦截器";
    public const string Description = "拦截系统打开的浏览器链接并完整显示，支持一键复制，不打开任何其他浏览器";

    private const string SoftwarePrefix = @"Software\";
    private const string RegisteredApplicationsPath = @"Software\RegisteredApplications";
    private const string StartMenuInternetBasePath = @"Software\Clients\StartMenuInternet";
    private const string ClassesBasePath = @"Software\Classes";

    private readonly string _registryBasePath;

    public DefaultBrowserRegistrar(string registryBasePath = "")
    {
        _registryBasePath = (registryBasePath ?? string.Empty).Trim().TrimEnd('\\');
    }

    private string CombineSubKey(string relativeSoftwarePath)
    {
        if (string.IsNullOrEmpty(_registryBasePath))
        {
            return relativeSoftwarePath;
        }

        var trimmed = relativeSoftwarePath.StartsWith(SoftwarePrefix, StringComparison.OrdinalIgnoreCase)
            ? relativeSoftwarePath[SoftwarePrefix.Length..]
            : relativeSoftwarePath;

        return $@"{_registryBasePath}\{trimmed}";
    }

    public void Register(string? executablePath = null)
    {
        var exePath = ResolveExecutablePath(executablePath);
        if (!exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"无效的可执行文件路径：{exePath}");
        }

        var progIdKeyPath = CombineSubKey($@"{ClassesBasePath}\{ProgId}");
        var startMenuAppPath = CombineSubKey($@"{StartMenuInternetBasePath}\{AppKeyName}");
        var capabilitiesPath = $@"{startMenuAppPath}\Capabilities";
        var registeredAppsPath = CombineSubKey(RegisteredApplicationsPath);
        var iconValue = $"{exePath},0";

        // 1. 注册自定义 URL ProgId（用于接收 http / https / .htm / .html 调起）
        using (var progIdKey = Registry.CurrentUser.CreateSubKey(progIdKeyPath))
        {
            progIdKey.SetValue(null, "浏览器链接拦截器 URL");
            progIdKey.SetValue("URL Protocol", string.Empty);

            using var appKey = progIdKey.CreateSubKey("Application");
            appKey.SetValue("ApplicationName", DisplayName);
            appKey.SetValue("ApplicationDescription", Description);
            appKey.SetValue("ApplicationIcon", iconValue);
            appKey.SetValue("ApplicationCompany", AppKeyName);

            using var defaultIconKey = progIdKey.CreateSubKey("DefaultIcon");
            defaultIconKey.SetValue(null, iconValue);

            using var commandKey = progIdKey.CreateSubKey(@"shell\open\command");
            commandKey.SetValue(null, $"\"{exePath}\" --url \"%1\"");
        }

        // 2. 注册 StartMenuInternet 浏览器应用与 Capabilities
        using (var browserKey = Registry.CurrentUser.CreateSubKey(startMenuAppPath))
        {
            browserKey.SetValue(null, DisplayName);

            using var defaultIconKey = browserKey.CreateSubKey("DefaultIcon");
            defaultIconKey.SetValue(null, iconValue);

            using var commandKey = browserKey.CreateSubKey(@"shell\open\command");
            commandKey.SetValue(null, $"\"{exePath}\"");

            using var capKey = browserKey.CreateSubKey("Capabilities");
            capKey.SetValue("ApplicationName", DisplayName);
            capKey.SetValue("ApplicationDescription", Description);
            capKey.SetValue("ApplicationIcon", iconValue);

            using (var startMenuKey = capKey.CreateSubKey("Startmenu"))
            {
                startMenuKey.SetValue("StartMenuInternet", AppKeyName);
            }

            using (var urlAssocKey = capKey.CreateSubKey("URLAssociations"))
            {
                urlAssocKey.SetValue("http", ProgId);
                urlAssocKey.SetValue("https", ProgId);
            }

            using (var fileAssocKey = capKey.CreateSubKey("FileAssociations"))
            {
                fileAssocKey.SetValue(".htm", ProgId);
                fileAssocKey.SetValue(".html", ProgId);
            }
        }

        // 3. 在 RegisteredApplications 中声明本应用
        using (var regAppsKey = Registry.CurrentUser.CreateSubKey(registeredAppsPath))
        {
            regAppsKey.SetValue(AppKeyName, capabilitiesPath);
        }

        if (string.IsNullOrEmpty(_registryBasePath))
        {
            NotifyShellAssociationChanged();
        }
    }

    public void Unregister()
    {
        var registeredAppsPath = CombineSubKey(RegisteredApplicationsPath);
        using (var regAppsKey = Registry.CurrentUser.OpenSubKey(registeredAppsPath, writable: true))
        {
            regAppsKey?.DeleteValue(AppKeyName, throwOnMissingValue: false);
        }

        Registry.CurrentUser.DeleteSubKeyTree(
            CombineSubKey($@"{StartMenuInternetBasePath}\{AppKeyName}"),
            throwOnMissingSubKey: false);

        Registry.CurrentUser.DeleteSubKeyTree(
            CombineSubKey($@"{ClassesBasePath}\{ProgId}"),
            throwOnMissingSubKey: false);

        if (string.IsNullOrEmpty(_registryBasePath))
        {
            NotifyShellAssociationChanged();
        }
    }

    public DefaultBrowserStatus GetStatus(string? currentExecutablePath = null)
    {
        var currentExe = ResolveOptionalExecutablePath(currentExecutablePath);

        var registeredAppsPath = CombineSubKey(RegisteredApplicationsPath);
        var expectedCapabilitiesPath = CombineSubKey($@"{StartMenuInternetBasePath}\{AppKeyName}\Capabilities");
        string? registeredCapValue = null;

        using (var regAppsKey = Registry.CurrentUser.OpenSubKey(registeredAppsPath))
        {
            registeredCapValue = regAppsKey?.GetValue(AppKeyName) as string;
        }

        var progIdCommandPath = CombineSubKey($@"{ClassesBasePath}\{ProgId}\shell\open\command");
        string? commandLine = null;
        using (var cmdKey = Registry.CurrentUser.OpenSubKey(progIdCommandPath))
        {
            commandLine = cmdKey?.GetValue(null) as string;
        }

        var registeredExe = ExtractExecutablePathFromCommand(commandLine);
        var isRegistered = !string.IsNullOrWhiteSpace(registeredCapValue)
            && string.Equals(registeredCapValue, expectedCapabilitiesPath, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(registeredExe);

        var isPathCurrent = isRegistered
            && !string.IsNullOrWhiteSpace(currentExe)
            && string.Equals(registeredExe, currentExe, StringComparison.OrdinalIgnoreCase);

        var httpProgId = QueryEffectiveProtocolProgId("http");
        var httpsProgId = QueryEffectiveProtocolProgId("https");

        return new DefaultBrowserStatus(
            IsRegistered: isRegistered,
            RegisteredExecutablePath: registeredExe,
            IsExecutablePathCurrent: isPathCurrent,
            IsHttpDefault: string.Equals(httpProgId, ProgId, StringComparison.OrdinalIgnoreCase),
            IsHttpsDefault: string.Equals(httpsProgId, ProgId, StringComparison.OrdinalIgnoreCase),
            CurrentHttpProgId: httpProgId,
            CurrentHttpsProgId: httpsProgId,
            CurrentHttpFriendlyName: ResolveFriendlyName(httpProgId),
            CurrentHttpsFriendlyName: ResolveFriendlyName(httpsProgId));
    }

    public static void OpenWindowsDefaultAppsSettings(bool targetThisApp = true)
    {
        var primaryUri = targetThisApp
            ? $"ms-settings:defaultapps?registeredAppUser={AppKeyName}"
            : "ms-settings:defaultapps";

        try
        {
            StartSystemSettingsUri(primaryUri);
        }
        catch when (targetThisApp)
        {
            StartSystemSettingsUri("ms-settings:defaultapps");
        }
    }

    private static void StartSystemSettingsUri(string uri)
    {
        // 严格安全守卫：仅允许打开 Windows 系统设置 URI，绝不调用任何浏览器或网页链接
        if (!uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("仅允许打开 Windows 系统设置页面。");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = uri,
            UseShellExecute = true
        });
    }

    internal static string? ExtractExecutablePathFromCommand(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                return trimmed[1..endQuote];
            }
        }

        var exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx >= 0)
        {
            return trimmed[..(exeIdx + 4)];
        }

        var firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed[..firstSpace] : trimmed;
    }

    private string? QueryEffectiveProtocolProgId(string scheme)
    {
        if (string.IsNullOrEmpty(_registryBasePath))
        {
            try
            {
                var registration = (IApplicationAssociationRegistration)new ApplicationAssociationRegistration();
                var hr = registration.QueryCurrentDefault(
                    scheme,
                    AssociationType.UrlProtocol,
                    AssociationLevel.Effective,
                    out var progId);

                if (hr == 0 && !string.IsNullOrWhiteSpace(progId))
                {
                    return progId;
                }
            }
            catch
            {
                // 回退至注册表读取
            }
        }

        var userChoiceLatest = $@"{CombineSubKey($@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{scheme}\UserChoiceLatest\ProgId")}";
        using (var latestKey = Registry.CurrentUser.OpenSubKey(userChoiceLatest))
        {
            var progId = latestKey?.GetValue("ProgId") as string;
            if (!string.IsNullOrWhiteSpace(progId))
            {
                return progId;
            }
        }

        var userChoice = $@"{CombineSubKey($@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{scheme}\UserChoice")}";
        using (var choiceKey = Registry.CurrentUser.OpenSubKey(userChoice))
        {
            var progId = choiceKey?.GetValue("ProgId") as string;
            if (!string.IsNullOrWhiteSpace(progId))
            {
                return progId;
            }
        }

        return null;
    }

    private string? ResolveFriendlyName(string? progId)
    {
        if (string.IsNullOrWhiteSpace(progId))
        {
            return null;
        }

        if (string.Equals(progId, ProgId, StringComparison.OrdinalIgnoreCase))
        {
            return DisplayName;
        }

        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            var classesPath = root == Registry.CurrentUser
                ? CombineSubKey($@"{ClassesBasePath}\{progId}")
                : $@"{ClassesBasePath}\{progId}";

            using var progKey = root.OpenSubKey(classesPath);
            if (progKey is null)
            {
                continue;
            }

            using var appKey = progKey.OpenSubKey("Application");
            var appName = appKey?.GetValue("ApplicationName") as string;
            if (!string.IsNullOrWhiteSpace(appName))
            {
                return appName;
            }

            var defaultVal = progKey.GetValue(null) as string;
            if (!string.IsNullOrWhiteSpace(defaultVal))
            {
                return defaultVal;
            }
        }

        return progId;
    }

    private static string ResolveExecutablePath(string? executablePath)
    {
        var path = ResolveOptionalExecutablePath(executablePath);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("无法确定当前应用程序的可执行文件路径。");
        }

        return Path.GetFullPath(path);
    }

    private static string? ResolveOptionalExecutablePath(string? executablePath)
    {
        var candidate = string.IsNullOrWhiteSpace(executablePath)
            ? Environment.ProcessPath
            : executablePath;

        return string.IsNullOrWhiteSpace(candidate) ? null : candidate.Trim();
    }

    private static void NotifyShellAssociationChanged()
    {
        const uint SHCNE_ASSOCCHANGED = 0x08000000;
        const uint SHCNF_IDLIST = 0x0000;
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    private enum AssociationType
    {
        FileExtension = 0,
        UrlProtocol = 1,
        StartMenuClient = 2,
        MimeType = 3
    }

    private enum AssociationLevel
    {
        Machine = 0,
        User = 1,
        Effective = 2
    }

    [ComImport]
    [Guid("591209c7-767b-42b2-9fba-44ee4615f2c7")]
    private class ApplicationAssociationRegistration
    {
    }

    [ComImport]
    [Guid("4e530b0a-e611-4c77-a3ac-9031d022281b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationAssociationRegistration
    {
        [PreserveSig]
        int QueryCurrentDefault(
            [MarshalAs(UnmanagedType.LPWStr)] string pszQuery,
            AssociationType atQueryType,
            AssociationLevel alQueryLevel,
            [MarshalAs(UnmanagedType.LPWStr)] out string ppszAssociation);
    }
}
