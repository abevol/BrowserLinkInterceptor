namespace BrowserLinkInterceptor.Models;

/// <summary>
/// 表示一条被拦截的浏览器链接记录，完整保留原始链接字符串。
/// </summary>
public sealed class InterceptedLinkItem
{
    private const int MaxPreviewLength = 140;

    private InterceptedLinkItem(
        Guid id,
        string rawUrl,
        DateTimeOffset capturedAt,
        string scheme,
        string host,
        string previewText)
    {
        Id = id;
        RawUrl = rawUrl;
        CapturedAt = capturedAt;
        Scheme = scheme;
        Host = host;
        PreviewText = previewText;
    }

    public Guid Id { get; }

    public string RawUrl { get; }

    public DateTimeOffset CapturedAt { get; }

    public string Scheme { get; }

    public string Host { get; }

    public int Length => RawUrl.Length;

    public string CapturedAtText => CapturedAt.ToLocalTime().ToString("HH:mm:ss");

    public string PreviewText { get; }

    public static InterceptedLinkItem Create(string rawUrl, DateTimeOffset? capturedAt = null)
    {
        ArgumentNullException.ThrowIfNull(rawUrl);

        var timestamp = capturedAt ?? DateTimeOffset.UtcNow;
        var (scheme, host) = ExtractUriMetadata(rawUrl);
        var preview = BuildSingleLinePreview(rawUrl);

        return new InterceptedLinkItem(
            Guid.NewGuid(),
            rawUrl,
            timestamp,
            scheme,
            host,
            preview);
    }

    private static (string Scheme, string Host) ExtractUriMetadata(string rawUrl)
    {
        if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            var scheme = string.IsNullOrWhiteSpace(uri.Scheme) ? "未知" : uri.Scheme.ToLowerInvariant();
            string host;
            if (string.Equals(scheme, "file", StringComparison.OrdinalIgnoreCase))
            {
                host = "(本地路径)";
            }
            else if (string.IsNullOrWhiteSpace(uri.Host))
            {
                host = "(无主机名)";
            }
            else
            {
                host = uri.Host;
            }

            return (scheme, host);
        }

        // 处理未被 Uri.TryCreate 识别的自定义协议或非常规字符串
        var schemeSep = rawUrl.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep > 0)
        {
            var scheme = rawUrl[..schemeSep].Trim().ToLowerInvariant();
            return (string.IsNullOrEmpty(scheme) ? "未知" : scheme, "(未解析主机)");
        }

        return ("未知", "(无主机名)");
    }

    private static string BuildSingleLinePreview(string rawUrl)
    {
        var singleLine = rawUrl.Replace("\r", " ").Replace("\n", " ").Trim();
        if (singleLine.Length <= MaxPreviewLength)
        {
            return singleLine;
        }

        return string.Concat(singleLine.AsSpan(0, MaxPreviewLength), "...");
    }
}
