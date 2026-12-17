# 浏览器链接拦截器

一个纯本地运行的 Windows 11 桌面工具，用于拦截系统弹窗或其他应用程序打开网页链接的行为。将本程序设为系统默认浏览器后，任何由系统或第三方程序触发的浏览器链接都会直接转交本程序展示，绝不会打开任何其他浏览器，也不会发起任何网络请求。

## 核心特性

- 一键注册为系统默认浏览器候选项，采用当前用户级 `HKCU` 注册，无需管理员权限。
- 自动跳转 Windows 11 官方「默认应用」设置页面，由系统安全完成默认浏览器绑定。
- 完整展示拦截到的原始 URL，不做截断、转义或参数剔除，支持文本自由选区、全选与换行阅读。
- 提供显眼的「复制到剪贴板」按钮与 `Ctrl+C` 快捷复制，并刷新剪贴板确保关闭窗口后内容依然可用。
- 支持单实例通信：在程序已打开时再次拦截到新链接，会自动唤起现有窗口并将链接加入本次会话记录列表。
- 支持随时查看或切换默认浏览器，并提供一键取消注册清理本地注册表项。

## 构建与运行

需要安装 .NET 8 SDK 及 Windows 桌面运行时。

### 编译与测试

```powershell
dotnet test BrowserLinkInterceptor.sln -c Release
```

### 发布单文件可执行程序

```powershell
dotnet publish src/BrowserLinkInterceptor/BrowserLinkInterceptor.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -o publish
```

发布完成后，主程序位于 `publish\BrowserLinkInterceptor.exe`。

## 使用方法

1. 运行 `BrowserLinkInterceptor.exe`。
2. 点击顶部「设为系统默认浏览器」，程序会将自身注册到当前用户的 Windows 浏览器列表，并自动打开 Windows 设置中的「默认应用」页面。
3. 在设置页面点击「设为默认值」，即可拦截 `http`、`https` 链接以及 `.htm`、`.html` 打开请求。
4. 此后当其他软件尝试弹窗打开网页时，本程序窗口将置前并完整显示目标链接，点击「复制到剪贴板」即可复制。

## 取消注册与恢复原浏览器

1. 若不再需要拦截链接，可先点击「打开默认应用设置」将系统默认浏览器切换回常用浏览器。
2. 点击「取消注册」并确认，即可清除当前用户注册表中由本程序写入的全部注册项。
