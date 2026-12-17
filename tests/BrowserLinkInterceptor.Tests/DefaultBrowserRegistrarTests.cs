using BrowserLinkInterceptor.Services;
using Microsoft.Win32;
using Xunit;

namespace BrowserLinkInterceptor.Tests;

public sealed class DefaultBrowserRegistrarTests : IDisposable
{
    private readonly string _testBasePath = $@"Software\BrowserLinkInterceptor_UnitTest_{Guid.NewGuid():N}";
    private readonly DefaultBrowserRegistrar _registrar;

    public DefaultBrowserRegistrarTests()
    {
        _registrar = new DefaultBrowserRegistrar(_testBasePath);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_testBasePath, throwOnMissingSubKey: false);
    }

    [Fact]
    public void Register_WritesExpectedKeysAndGetStatusDetectsRegistration()
    {
        const string exePath = @"C:\Tools\BrowserLinkInterceptor\BrowserLinkInterceptor.exe";

        _registrar.Register(exePath);

        var status = _registrar.GetStatus(exePath);
        Assert.True(status.IsRegistered);
        Assert.True(status.IsExecutablePathCurrent);
        Assert.Equal(exePath, status.RegisteredExecutablePath);

        using var regApps = Registry.CurrentUser.OpenSubKey($@"{_testBasePath}\RegisteredApplications");
        Assert.NotNull(regApps);
        Assert.Equal(
            $@"{_testBasePath}\Clients\StartMenuInternet\{DefaultBrowserRegistrar.AppKeyName}\Capabilities",
            regApps.GetValue(DefaultBrowserRegistrar.AppKeyName) as string);

        using var urlProtocolKey = Registry.CurrentUser.OpenSubKey($@"{_testBasePath}\Classes\{DefaultBrowserRegistrar.ProgId}");
        Assert.NotNull(urlProtocolKey);
        Assert.Equal(string.Empty, urlProtocolKey.GetValue("URL Protocol") as string);

        using var urlCmdKey = Registry.CurrentUser.OpenSubKey($@"{_testBasePath}\Classes\{DefaultBrowserRegistrar.ProgId}\shell\open\command");
        Assert.NotNull(urlCmdKey);
        Assert.Equal($"\"{exePath}\" --url \"%1\"", urlCmdKey.GetValue(null) as string);

        using var urlAssocKey = Registry.CurrentUser.OpenSubKey(
            $@"{_testBasePath}\Clients\StartMenuInternet\{DefaultBrowserRegistrar.AppKeyName}\Capabilities\URLAssociations");
        Assert.NotNull(urlAssocKey);
        Assert.Equal(DefaultBrowserRegistrar.ProgId, urlAssocKey.GetValue("http") as string);
        Assert.Equal(DefaultBrowserRegistrar.ProgId, urlAssocKey.GetValue("https") as string);

        using var fileAssocKey = Registry.CurrentUser.OpenSubKey(
            $@"{_testBasePath}\Clients\StartMenuInternet\{DefaultBrowserRegistrar.AppKeyName}\Capabilities\FileAssociations");
        Assert.NotNull(fileAssocKey);
        Assert.Equal(DefaultBrowserRegistrar.ProgId, fileAssocKey.GetValue(".htm") as string);
        Assert.Equal(DefaultBrowserRegistrar.ProgId, fileAssocKey.GetValue(".html") as string);
    }

    [Fact]
    public void GetStatus_DetectsPathDrift_WhenExecutableMoved()
    {
        const string oldPath = @"C:\Old\BrowserLinkInterceptor.exe";
        const string newPath = @"C:\New\BrowserLinkInterceptor.exe";

        _registrar.Register(oldPath);

        var status = _registrar.GetStatus(newPath);
        Assert.True(status.IsRegistered);
        Assert.False(status.IsExecutablePathCurrent);
        Assert.Equal(oldPath, status.RegisteredExecutablePath);
    }

    [Fact]
    public void GetStatus_DetectsDefault_WhenMockedUserChoiceMatchesProgId()
    {
        const string exePath = @"C:\Tools\BrowserLinkInterceptor.exe";
        _registrar.Register(exePath);

        using (var httpChoice = Registry.CurrentUser.CreateSubKey(
                   $@"{_testBasePath}\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoiceLatest\ProgId"))
        {
            httpChoice.SetValue("ProgId", DefaultBrowserRegistrar.ProgId);
        }

        using (var httpsChoice = Registry.CurrentUser.CreateSubKey(
                   $@"{_testBasePath}\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))
        {
            httpsChoice.SetValue("ProgId", DefaultBrowserRegistrar.ProgId);
        }

        var status = _registrar.GetStatus(exePath);
        Assert.True(status.IsHttpDefault);
        Assert.True(status.IsHttpsDefault);
        Assert.True(status.IsFullyDefault);
    }

    [Fact]
    public void Unregister_RemovesAllCreatedKeysAndValues()
    {
        const string exePath = @"C:\Tools\BrowserLinkInterceptor.exe";
        _registrar.Register(exePath);

        _registrar.Unregister();

        var status = _registrar.GetStatus(exePath);
        Assert.False(status.IsRegistered);
        Assert.Null(status.RegisteredExecutablePath);

        using var regApps = Registry.CurrentUser.OpenSubKey($@"{_testBasePath}\RegisteredApplications");
        Assert.Null(regApps?.GetValue(DefaultBrowserRegistrar.AppKeyName));
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{_testBasePath}\Classes\{DefaultBrowserRegistrar.ProgId}"));
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{_testBasePath}\Clients\StartMenuInternet\{DefaultBrowserRegistrar.AppKeyName}"));
    }
}
