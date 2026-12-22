using System.Net;
using Codex.Web;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Codex.Tests;

/// <summary>A proxy on the server's own computer makes every visitor's address 127.0.0.1. Without <c>Codex:PublicExposure</c> the
/// headers it adds are not believed, but their presence says the visitor is not at this computer.</summary>
public class ProxiedRequestTests
{
    private static DefaultHttpContext From(string address, string? header = null)
    {
        var context = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(address) } };
        if (header != null) context.Request.Headers[header] = "127.0.0.1";
        return context;
    }

    [Theory]
    [InlineData("X-Forwarded-For")]
    [InlineData("x-forwarded-host")]
    [InlineData("X-Forwarded-Proto")]
    [InlineData("Forwarded")]
    [InlineData("X-Real-IP")]
    [InlineData("CF-Connecting-IP")]
    [InlineData("Tailscale-User-Login")]
    [InlineData("Tailscale-Headers-Info")]
    [InlineData("X-Original-For")]
    public void AProxiedRequest_IsNotThisComputer_AndIsRationed(string header)
    {
        var request = From("127.0.0.1", header);

        Assert.False(ExposurePolicy.MayClaimFirstAdmin(exposed: false, request));
        Assert.NotNull(ExposurePolicy.GuessBucket(request));
        // One ration and one count for everyone behind the proxy, apart from the browser on this computer.
        Assert.Equal(ExposurePolicy.GuessBucket(request), ExposurePolicy.GuessBucket(From("::1", header)));
        Assert.NotEqual(ExposurePolicy.ClientKey(From("127.0.0.1")), ExposurePolicy.ClientKey(request));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void ABrowserOnThisComputer_IsAsBefore(string address)
    {
        var request = From(address);

        Assert.True(ExposurePolicy.MayClaimFirstAdmin(exposed: false, request));
        Assert.Null(ExposurePolicy.GuessBucket(request));
        Assert.Equal(ExposurePolicy.ClientKey(IPAddress.Parse(address)), ExposurePolicy.ClientKey(request));
    }

    /// <summary>Open to the internet, the forwarded-headers step has already put the visitor's address on the request.</summary>
    [Fact]
    public void AVisitorsOwnAddress_IsAsBefore()
    {
        var request = From("203.0.113.7", "Tailscale-Funnel-Request");

        Assert.False(ExposurePolicy.MayClaimFirstAdmin(exposed: true, request));
        Assert.Equal("203.0.113.7", ExposurePolicy.GuessBucket(request));
        Assert.Equal("203.0.113.7", ExposurePolicy.ClientKey(request));
    }
}
