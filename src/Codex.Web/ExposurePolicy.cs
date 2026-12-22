using System.Net;
using System.Net.Sockets;
using Codex.Persistence;
using Codex.Runtime;

namespace Codex.Web;

/// <summary>What changes while the launcher has the server open to the whole internet (Tailscale Funnel,
/// <c>Codex:PublicExposure</c>). Anyone with the address can then reach it, so a stranger may not make an
/// account without an invite, and may not spend the server's AI key.</summary>
public static class ExposurePolicy
{
    public const string ConfigKey = "Codex:PublicExposure";
    public const string ServerAdminRole = UserRoles.ServerAdmin;
    private const string JoinPrefix = "/campaigns/join/";

    public const int GuessesPerMinute = 30;

    /// <summary>The pages and endpoints where a visitor can learn whether a password or an invite code is right.</summary>
    public static bool IsGuessable(PathString path) =>
        path.StartsWithSegments("/login") || path.StartsWithSegments("/register") || path.StartsWithSegments("/campaigns/join")
        || path.StartsWithSegments("/reset-password")
        // Deleting your own account and changing its password ask for the password, so they are places to try passwords too.
        || path.StartsWithSegments("/account/delete") || path.StartsWithSegments("/account/password");

    /// <summary>The rate-limit bucket for a client: its address, or for IPv6 its whole /64, which one subscriber can rotate through freely.</summary>
    public static string ClientKey(IPAddress? address)
    {
        if (address == null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes).ToString();
    }

    public static bool IsExposed(IConfiguration? configuration) => configuration?.GetValue<bool>(ConfigKey) == true;

    /// <summary>The invite code in a return address that points at a join link, or <c>null</c>. Accepts the
    /// absolute form a browser reports as well as the local path.</summary>
    public static string? InviteCodeFrom(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl)) return null;
        string path;
        if (UrlHelper.IsLocalUrl(returnUrl)) path = returnUrl.Split('?', '#')[0];
        else if (Uri.TryCreate(returnUrl, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https") path = absolute.AbsolutePath;
        else return null;

        if (!path.StartsWith(JoinPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        var code = path[JoinPrefix.Length..].TrimEnd('/');
        return code.Length > 0 && !code.Contains('/') ? Uri.UnescapeDataString(code) : null;
    }

    /// <summary>Whether a new account may claim the server's first ServerAdmin seat: never while open to the internet, and only
    /// from this computer. The launcher's "Host" opens the server to the network before the DM has an account, and the first
    /// player to sign up from there must not run the server (R13). <c>Codex:AdminUsername</c> names an admin from anywhere.</summary>
    public static bool MayClaimFirstAdmin(bool exposed, HttpContext? context) => !exposed && IsThisComputer(context);

    private static readonly string[] ProxyHeaders =
        ["X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "Forwarded", "X-Real-IP", "CF-Connecting-IP", "X-Original-For"];

    private const string ProxiedBucket = "proxy";

    private static bool CameThroughProxy(HttpRequest request) =>
        request.Headers.Keys.Any(name => ProxyHeaders.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("Tailscale-", StringComparison.OrdinalIgnoreCase));

    // A proxy on this machine that the server was not told about: the socket says loopback, the visitor is somewhere else.
    private static bool IsUntrustedProxy(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address) && CameThroughProxy(context.Request);

    /// <summary>Whether the request is from a browser on this computer: a loopback connection that no proxy passed on. The headers'
    /// values are not believed, only that a browser here never sends them.</summary>
    public static bool IsThisComputer(HttpContext? context) =>
        context?.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address) && !CameThroughProxy(context.Request);

    /// <summary>The bucket a request's guesses are rationed in, or null for this computer's own, which is not rationed.</summary>
    public static string? GuessBucket(HttpContext context) =>
        IsThisComputer(context) || context.Connection.RemoteIpAddress is null ? null : ClientKey(context);

    /// <summary>Who the request is from, for counting failed passwords.</summary>
    public static string ClientKey(HttpContext context) =>
        IsUntrustedProxy(context) ? ProxiedBucket : ClientKey(context.Connection.RemoteIpAddress);

    /// <summary>Whether <paramref name="user"/> may fall back to the key in the server's own configuration. The admin's choice
    /// (<paramref name="rule"/>) stands whether or not the server is open to the internet, where every account is invited or
    /// approved. With no choice stored (a server from before the setting), the rule it always had: everyone at home, only the admin
    /// while open to the internet. "Game Masters" is the server role, not a co-GM seat in someone else's campaign.</summary>
    public static bool MayUseServerAi(bool exposed, UserDocument? user, ServerAiRule? rule = null)
    {
        var admin = user?.Roles.Contains(ServerAdminRole) == true;
        return ServerAiFor(exposed, rule) switch
        {
            ServerAiRule.Admins => admin,
            ServerAiRule.GameMasters => admin || user?.Roles.Contains(UserRoles.GameMaster) == true,
            _ => true
        };
    }

    /// <summary>The rule in force: the stored choice, or for a server with none the one it always had.</summary>
    public static ServerAiRule ServerAiFor(bool exposed, ServerAiRule? rule) => rule ?? (exposed ? ServerAiRule.Admins : ServerAiRule.Everyone);

    /// <summary>Whether an address a user typed in points at this computer or its private network: a name with no dots,
    /// <c>localhost</c>, <c>*.local</c>, or a loopback, link-local, private or tailnet address. While the server is open to
    /// the internet a stranger's own AI provider may not aim at those, or it would reach the DM's local model and database.</summary>
    public static bool IsInternalEndpoint(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.Trim('[', ']').TrimEnd('.');
        if (IPAddress.TryParse(host, out var ip)) return IsInternalAddress(ip);
        return !host.Contains('.')
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInternalAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] >= 224 || (b[0] == 198 && b[1] is 18 or 19) || b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and <= 127) || b[0] == 0;
        }

        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC
            || (b[0] == 0 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B); // NAT64 reaches IPv4 hosts, private ones included
    }

    /// <summary>The one client used for a stranger's own AI provider while the server is open: it connects only to public
    /// addresses, redirects included, so no hostname or answer from their server can lead to this computer. Requests are
    /// timed by the AI clients themselves.</summary>
    public static readonly HttpClient PublicOnlyClient = new(new SocketsHttpHandler { ConnectCallback = ConnectPublicOnlyAsync, UseProxy = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>For fetching a picture from a player's own provider on this computer or its network: redirects are not
    /// followed, so the caller judges where each one leads.</summary>
    public static readonly HttpClient NoRedirectClient = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>Connects like a normal client, but only to public addresses, judged after the name is resolved so a
    /// public-looking name or a redirect cannot lead inside.</summary>
    public static async ValueTask<Stream> ConnectPublicOnlyAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
        var allowed = addresses.Where(a => !IsInternalAddress(a)).ToArray();
        if (allowed.Length == 0) throw new HttpRequestException("That address is not public.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
