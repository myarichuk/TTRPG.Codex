using Codex.Web;
using Xunit;

namespace Codex.Tests;

/// <summary>A return address is followed after sign-in, so it must not lead off this server. Browsers drop tabs and line breaks from an
/// address and read a backslash as a slash, so "/&lt;tab&gt;/evil.example" is "//evil.example" to them.</summary>
public class UrlHelperRedirectTests
{
    [Theory]
    [InlineData("/\t/evil.example")]
    [InlineData("/\r/evil.example")]
    [InlineData("/\n/evil.example")]
    [InlineData("/\t\\evil.example")]
    [InlineData("/campaigns\t/1")]
    [InlineData("/x\u007f")]
    [InlineData("/x\0")]
    [InlineData("/campaigns\\..\\x")]
    [InlineData("/\\/evil.example")]
    [InlineData("\\/evil.example")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("~//evil.example")]
    [InlineData("~/\\evil.example")]
    [InlineData("~/\t/evil.example")]
    [InlineData("~")]
    public void AnAddressABrowserWouldReadAsAnotherSite_IsNotLocal(string url) => Assert.False(UrlHelper.IsLocalUrl(url));

    [Theory]
    [InlineData("/campaigns/1")]
    [InlineData("/ok?next=//evil.example")]
    [InlineData("/campaigns/join/abc123")]
    [InlineData("~/campaigns/1")]
    public void AnOrdinaryPath_IsStillLocal(string url) => Assert.True(UrlHelper.IsLocalUrl(url));
}
