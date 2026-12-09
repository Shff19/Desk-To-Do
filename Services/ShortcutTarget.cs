namespace DeskTodoWidget.Services;

public static class ShortcutTarget
{
    // Store the user-supplied reference without opening the file or requesting a URL.
    internal static bool TryCaptureSource(string? input, out string target)
    {
        target = (input ?? "").Trim().Trim('"');
        if (target.Length == 0 || target.Any(char.IsControl)) return false;
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            return uri.Host.Length > 0;
        return target.Length >= 3 && char.IsAsciiLetter(target[0]) && target[1] == ':' && Path.IsPathFullyQualified(target)
            && target.IndexOfAny(Path.GetInvalidPathChars()) < 0;
    }

    public static bool TryNormalize(string input, out string target)
    {
        target = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
        if (File.Exists(target) || Directory.Exists(target)) return true;
        if (Path.IsPathRooted(target)) return false;
        if (!target.Contains(":") && target.Contains('.') && !target.Any(char.IsWhiteSpace)) target = "https://" + target;
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.IsFile || uri.Scheme.Length < 2) return false;
        if (uri.Scheme is "javascript" or "data" or "vbscript") return false;
        if ((uri.Scheme is "https" or "http") && string.IsNullOrWhiteSpace(uri.Host)) return false;
        target = uri.AbsoluteUri; return true;
    }
}
