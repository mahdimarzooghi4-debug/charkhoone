using Charkhoone.Api.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public class CustomerBootstrapAuthDiagnosticsTests
{
    [Fact]
    public void ReportsOnlyBoundedReasonsAndScopesToExactBootstrap()
    {
        Assert.Equal("audience", CustomerBootstrapAuthDiagnostics.Classify(new SecurityTokenInvalidAudienceException("sensitive fixture")));
        Assert.Equal("issuer", CustomerBootstrapAuthDiagnostics.Classify(new SecurityTokenInvalidIssuerException("sensitive fixture")));
        Assert.Equal("signature", CustomerBootstrapAuthDiagnostics.Classify(new SecurityTokenInvalidSignatureException("sensitive fixture")));
        Assert.Equal("lifetime", CustomerBootstrapAuthDiagnostics.Classify(new SecurityTokenExpiredException("sensitive fixture")));
        Assert.Equal("authentication_failed", CustomerBootstrapAuthDiagnostics.Classify(new Exception("secret fixture")));
        var http = new DefaultHttpContext();
        http.Request.Method = "GET";
        http.Request.Path = "/api/v1/mobile/bootstrap";
        Assert.True(CustomerBootstrapAuthDiagnostics.IsBootstrap(http));
        http.Request.Path = "/api/v1/admin/users";
        Assert.False(CustomerBootstrapAuthDiagnostics.IsBootstrap(http));
    }
}
