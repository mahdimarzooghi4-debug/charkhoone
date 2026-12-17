using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class OtpIssuerBridgeTests
{
    private const string Issuer = "https://issuer.example.test/realms/charkhoone-test";
    private const string Audience = "otp-bridge-test";
    private const string Service = "issuer-service-test";
    private const string Subject = "issuer-subject-test";

    [Fact]
    public async Task IsolatedBearerScheme_RejectsWrongIdentityAudienceAndSignature_BeforeOperations()
    {
        using var rsa = RSA.Create(2048);
        using var foreignRsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test-key" };
        var settings = new OtpIssuerBridgeOptions(Issuer, Audience, "application-api", Service, Subject,
            "test-realm", new[] { "web", "mobile" });
        var resolver = new Resolver();
        var operations = new Operations();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        // Match the existing application scheme's ordinary audience validation.
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = Issuer,
                    ValidAudience = "application-api",
                    IssuerSigningKey = key,
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                };
            });
        builder.Services.AddOtpIssuerBridgeCandidate(settings);
        builder.Services.AddSingleton<IOtpIssuerFlowResolver>(resolver);
        builder.Services.AddSingleton<IOtpIssuerOperations>(operations);
        // Actual bearer validation with a local synthetic RSA key; no external issuer.
        builder.Services.Configure<JwtBearerOptions>(OtpIssuerBridge.Scheme, options =>
        {
            var config = new OpenIdConnectConfiguration { Issuer = Issuer };
            config.SigningKeys.Add(key);
            options.Configuration = config;
        });
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapOtpIssuerBridgeCandidate();
        app.MapGet("/fixture-ordinary-api", () => Results.Ok()).RequireAuthorization();
        await app.StartAsync();
        using var client = app.GetTestClient();
        var flow = new OtpIssuerFlow("test-realm", "mobile", "session-a", "Login");

        async Task<HttpStatusCode> Issue(string? token, OtpIssuerFlow requested)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/identity/otp/issue")
            { Content = JsonContent.Create(new OtpIssuerIssueRequest(requested)) };
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        string Token(string subject = Subject, string azp = Service, string audience = Audience,
            string issuer = Issuer, bool expired = false, bool foreignSignature = false,
            bool extraAudience = false, string type = "Bearer")
        {
            var now = DateTime.UtcNow;
            var claims = new List<Claim>
            {
                new("sub", subject), new("azp", azp), new("typ", type),
            };
            if (extraAudience) claims.Add(new Claim("aud", "application-api"));
            var signingKey = foreignSignature ? new RsaSecurityKey(foreignRsa) { KeyId = "test-key" } : key;
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(issuer, audience, claims,
                now.AddMinutes(-5), expired ? now.AddMinutes(-1) : now.AddMinutes(2),
                new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256)));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Issue(null, flow));
        foreach (var bad in new[]
        {
            Token(subject: "ordinary-user"), Token(azp: "mobile"), Token(audience: "application-api"),
            Token(issuer: "https://other.example.test/realms/test"), Token(expired: true),
            Token(foreignSignature: true), Token(extraAudience: true), Token(type: "ID"),
        })
            Assert.Equal(HttpStatusCode.Unauthorized, await Issue(bad, flow));
        Assert.Equal(0, resolver.Calls);
        Assert.Equal(0, operations.Calls);

        var valid = Token();
        async Task<HttpStatusCode> OrdinaryApi(string bearer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/fixture-ordinary-api");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.OK, await OrdinaryApi(Token(subject: "ordinary-user", azp: "mobile",
            audience: "application-api")));
        Assert.Equal(HttpStatusCode.Unauthorized, await OrdinaryApi(valid));
        Assert.Equal(HttpStatusCode.Unauthorized, await OrdinaryApi(Token(extraAudience: true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await OrdinaryApi(Token(audience: "application-api")));
        Assert.Equal(HttpStatusCode.Unauthorized, await OrdinaryApi(Token(subject: "other", audience: "application-api")));
        Assert.Equal(HttpStatusCode.Unauthorized, await OrdinaryApi(Token(azp: "other", audience: "application-api")));
        Assert.Equal(HttpStatusCode.Unauthorized, await OrdinaryApi(Token(subject: "ordinary-user", azp: "mobile",
            extraAudience: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await Issue(valid, flow with { ClientId = "foreign" }));
        Assert.Equal(HttpStatusCode.Forbidden, await Issue(valid, flow with { Purpose = "1" }));
        Assert.Equal(0, resolver.Calls);
        resolver.Binding = null;
        Assert.Equal(HttpStatusCode.Forbidden, await Issue(valid, flow));
        resolver.Binding = new OtpBinding(flow.Realm, flow.ClientId, "different-session",
            OtpPurpose.Login, "account-a", "09120000000");
        Assert.Equal(HttpStatusCode.Forbidden, await Issue(valid, flow));
        Assert.Equal(0, operations.Calls);
        resolver.Binding = resolver.Binding with { AuthenticationSessionId = flow.SessionId };
        Assert.Equal(HttpStatusCode.OK, await Issue(valid, flow));
        Assert.Equal(1, operations.Calls);

        using var forged = new HttpRequestMessage(HttpMethod.Post, "/internal/identity/otp/issue")
        {
            Content = JsonContent.Create(new { flow, mobile = "09120000001", subject = "forged" }),
        };
        forged.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valid);
        using var rejected = await client.SendAsync(forged);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(1, operations.Calls);

        var challenge = Guid.NewGuid();
        async Task<HttpStatusCode> Post(string path, object payload)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", valid);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.OK, await Post("/internal/identity/otp/resend",
            new OtpIssuerResendRequest(flow, challenge, 1)));
        Assert.Equal(HttpStatusCode.OK, await Post("/internal/identity/otp/verify",
            new OtpIssuerVerifyRequest(flow, challenge, 1, "123456")));
        Assert.Equal(3, operations.Calls);
        resolver.Binding = null;
        Assert.Equal(HttpStatusCode.Forbidden, await Post("/internal/identity/otp/verify",
            new OtpIssuerVerifyRequest(flow, challenge, 1, "123456")));
        Assert.Equal(3, operations.Calls);
    }

    [Fact]
    public void SharedApplicationAudienceIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new OtpIssuerBridgeOptions(Issuer, "same", "same",
            Service, Subject, "test-realm", new[] { "web" }));
    }

    private sealed class Resolver : IOtpIssuerFlowResolver
    {
        public int Calls { get; private set; }
        public OtpBinding? Binding { get; set; }
        public Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Binding);
        }
    }

    private sealed class Operations : IOtpIssuerOperations
    {
        public int Calls { get; private set; }
        public Task<OtpDeliveryReceipt> IssueAsync(OtpBinding binding, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new OtpDeliveryReceipt(OtpDeliveryStatus.NotAdmitted));
        }
        public Task<OtpDeliveryReceipt> ResendAsync(Guid id, long revision, OtpBinding binding, CancellationToken ct)
            => IssueAsync(binding, ct);
        public Task<OtpStoreResult> VerifyAsync(Guid id, long revision, OtpBinding binding, string? code, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(OtpStoreResult.Rejected);
        }
    }
}
