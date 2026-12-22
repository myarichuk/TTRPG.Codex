namespace Codex.Web;

public static class UrlHelper
{
    /// <summary>
    /// Returns true if the URL is local to the host: the rules of ASP.NET Core's <c>Url.IsLocalUrl</c> ('/' or '~/', not followed by
    /// another '/' or '\'), and no control character or backslash anywhere. A browser drops tabs and line breaks from an address and
    /// reads '\' as '/', so "/&lt;tab&gt;/host" would leave this server.
    /// </summary>
    public static bool IsLocalUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Any(c => char.IsControl(c) || c == '\\'))
        {
            return false;
        }

        var path = url.StartsWith("~/", StringComparison.Ordinal) ? url.AsSpan(1) : url.AsSpan();
        return path[0] == '/' && (path.Length == 1 || path[1] != '/');
    }
}
