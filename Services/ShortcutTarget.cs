namespace DeskTodoWidget.Services;

public static class ShortcutTarget
{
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
