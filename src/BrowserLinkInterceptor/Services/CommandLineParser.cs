namespace BrowserLinkInterceptor.Services;

public sealed record ParsedLaunchArgs(string? InterceptedUrl, bool FocusOnly);

/// <summary>
/// 解析命令行启动参数，原样保留通过 --url 或位置参数传入的完整链接。
/// </summary>
public static class CommandLineParser
{
    public static ParsedLaunchArgs Parse(string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return new ParsedLaunchArgs(null, true);
        }

        for (var i = 0; i < args.Length; i++)
        {
            var current = args[i];
            if (string.IsNullOrWhiteSpace(current))
            {
                continue;
            }

            if (string.Equals(current, "--url", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return new ParsedLaunchArgs(args[i + 1], false);
                }

                return new ParsedLaunchArgs(null, true);
            }

            const string prefix = "--url=";
            if (current.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var value = current[prefix.Length..];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return new ParsedLaunchArgs(value, false);
                }

                return new ParsedLaunchArgs(null, true);
            }
        }

        foreach (var arg in args)
        {
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            if (arg.Contains("://", StringComparison.Ordinal) || !arg.StartsWith("--", StringComparison.Ordinal))
            {
                return new ParsedLaunchArgs(arg, false);
            }
        }

        return new ParsedLaunchArgs(null, true);
    }
}
