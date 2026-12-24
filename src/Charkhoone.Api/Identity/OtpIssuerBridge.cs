using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace Charkhoone.Api.Identity;

// Candidate only. This module is deliberately NOT called by Program.cs.
// A separately configured confidential Keycloak service account is required.
public sealed class OtpIssuerBridgeOptions
{
    private readonly HashSet<string> clients;

    public OtpIssuerBridgeOptions(string authority, string audience, string applicationAudience,
        string serviceClientId, string serviceSubject, string realm, IEnumerable<string> allowedClients)
    {
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            string.IsNullOrWhiteSpace(audience) || string.IsNullOrWhiteSpace(applicationAudience) ||
            string.Equals(audience, applicationAudience, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(serviceClientId) || string.IsNullOrWhiteSpace(serviceSubject) ||
            string.IsNullOrWhiteSpace(realm))
            throw new ArgumentException("Invalid isolated OTP issuer configuration.");
        Authority = authority.TrimEnd('/');
        Audience = audience;
        ServiceClientId = serviceClientId;
        ServiceSubject = serviceSubject;
        Realm = realm;
        clients = new HashSet<string>(allowedClients, StringComparer.Ordinal);
        if (clients.Count == 0 || clients.Any(string.IsNullOrWhiteSpace) || clients.Contains(serviceClientId))
            throw new ArgumentException("Invalid issuer flow client allowlist.");
    }
    public string Authority { get; }
    public string Audience { get; }
    public string ServiceClientId { get; }
    public string ServiceSubject { get; }
    public string Realm { get; }
    public bool IsAllowedClient(string clientId) => clients.Contains(clientId);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OtpIssuerFlow(string Realm, string ClientId, string SessionId, string Purpose);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OtpIssuerIssueRequest(OtpIssuerFlow Flow);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OtpIssuerResendRequest(OtpIssuerFlow Flow, Guid ChallengeId, long ExpectedRevision);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OtpIssuerVerifyRequest(OtpIssuerFlow Flow, Guid ChallengeId, long ExpectedRevision, string? Code);

// Implement using trusted issuer-side session/account evidence, not request-supplied phone,
// subject, role, or an unverified Keycloak user attribute. Null means deny. Re-resolve
// on every operation; the resolver must also enforce the actual privilege/step-up policy.
// No implementation or fallback is registered by this candidate.
public interface IOtpIssuerFlowResolver
{
    Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct);
}

public interface IOtpIssuerOperations
{
    Task<OtpDeliveryReceipt> IssueAsync(OtpBinding binding, CancellationToken ct);
    Task<OtpDeliveryReceipt> ResendAsync(Guid id, long revision, OtpBinding binding, CancellationToken ct);
    Task<OtpStoreResult> VerifyAsync(Guid id, long revision, OtpBinding binding, string? code, CancellationToken ct);
}

public sealed class OtpIssuerOperations(OtpDeliveryCoordinator coordinator) : IOtpIssuerOperations
{
    public Task<OtpDeliveryReceipt> IssueAsync(OtpBinding binding, CancellationToken ct) =>
        coordinator.IssueAsync(binding, ct);
    public Task<OtpDeliveryReceipt> ResendAsync(Guid id, long revision, OtpBinding binding, CancellationToken ct) =>
        coordinator.ResendAsync(id, revision, binding, ct);
    public Task<OtpStoreResult> VerifyAsync(Guid id, long revision, OtpBinding binding, string? code, CancellationToken ct) =>
        coordinator.VerifyAsync(id, revision, binding, code, ct);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OtpMobileLookupRequest(string Realm, string ClientId, string Mobile);

public static class OtpIssuerBridge
{
    public const string Scheme = "CharkhooneOtpIssuer";
    public const string Policy = "CharkhooneOtpIssuerOnly";

    public static IServiceCollection AddOtpIssuerBridgeCandidate(this IServiceCollection services,
        OtpIssuerBridgeOptions settings)
    {
        services.AddSingleton(settings);
        services.AddAuthentication().AddJwtBearer(Scheme, options =>
        {
            options.Authority = settings.Authority;
            options.Audience = settings.Audience;
            options.RequireHttpsMetadata = true;
            options.MapInboundClaims = false;
            options.SaveToken = false;
            options.IncludeErrorDetails = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = settings.Authority,
                IssuerValidator = (issuer, _, _) => string.Equals(issuer, settings.Authority, StringComparison.Ordinal)
                    ? issuer : throw new SecurityTokenInvalidIssuerException("Unexpected issuer."),
                ValidateAudience = true,
                ValidAudience = settings.Audience,
                AudienceValidator = (audiences, _, _) => audiences is not null &&
                    audiences.SequenceEqual(new[] { settings.Audience }, StringComparer.Ordinal),
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidateIssuerSigningKey = true,
                ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
                ClockSkew = TimeSpan.Zero,
            };
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    if (!IsExactServiceIdentity(context.Principal, settings))
                        context.Fail("Unexpected issuer service identity.");
                    return Task.CompletedTask;
                },
            };
        });
        // Defense in depth for the existing application bearer scheme. Even if a
        // future Keycloak misconfiguration adds the application audience to a service
        // token, never let that token become an application user. Only applied when
        // the candidate is explicitly registered; preserve prior validation callback.
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var previous = options.Events.OnTokenValidated;
            options.Events.OnTokenValidated = async context =>
            {
                var principal = context.Principal;
                if (principal is not null &&
                    (principal.FindAll("sub").Any(c => c.Value == settings.ServiceSubject) ||
                     principal.FindAll("azp").Any(c => c.Value == settings.ServiceClientId) ||
                     principal.FindAll("aud").Any(c => c.Value == settings.Audience)))
                {
                    context.HttpContext.Items[CustomerBootstrapAuthDiagnostics.BridgeCredentialRejected] = true;
                    context.Fail("Issuer bridge identity is not an application user.");
                    return;
                }
                await previous(context);
            };
        });
        services.AddAuthorizationBuilder().AddPolicy(Policy, policy =>
        {
            policy.AddAuthenticationSchemes(Scheme);
            policy.RequireAuthenticatedUser();
            policy.RequireAssertion(c => IsExactServiceIdentity(c.User, settings));
        });
        return services;
    }

    private static bool IsExactServiceIdentity(ClaimsPrincipal? principal, OtpIssuerBridgeOptions settings) =>
        principal?.Identity?.IsAuthenticated == true &&
        ExactClaim(principal, "sub", settings.ServiceSubject) &&
        ExactClaim(principal, "azp", settings.ServiceClientId) &&
        ExactClaim(principal, "typ", "Bearer");

    private static bool ExactClaim(ClaimsPrincipal principal, string name, string expected) =>
        principal.FindAll(name).Select(c => c.Value).SequenceEqual(new[] { expected }, StringComparer.Ordinal);

    // Not mapped in the application. Before mapping: configure the dedicated service account,
    // a trusted resolver, least-privilege storage, secret rotation, and internal ingress isolation.
    public static IEndpointRouteBuilder MapOtpIssuerBridgeCandidate(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/internal/identity/otp").RequireAuthorization(Policy);
        group.MapPost("/issue", async (OtpIssuerIssueRequest request,
            [FromServices] OtpIssuerBridgeOptions settings, [FromServices] IOtpIssuerFlowResolver resolver,
            [FromServices] IOtpIssuerOperations operations, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers["Cache-Control"] = "no-store";
            var binding = await ResolveAsync(request.Flow, settings, resolver, ct);
            if (binding is null) return Results.StatusCode(403);
            return Receipt(await operations.IssueAsync(binding, ct));
        });
        group.MapPost("/resend", async (OtpIssuerResendRequest request,
            [FromServices] OtpIssuerBridgeOptions settings, [FromServices] IOtpIssuerFlowResolver resolver,
            [FromServices] IOtpIssuerOperations operations, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers["Cache-Control"] = "no-store";
            if (request.ChallengeId == Guid.Empty || request.ExpectedRevision < 0) return Results.BadRequest();
            var binding = await ResolveAsync(request.Flow, settings, resolver, ct);
            if (binding is null) return Results.StatusCode(403);
            return Receipt(await operations.ResendAsync(request.ChallengeId, request.ExpectedRevision, binding, ct));
        });
        group.MapPost("/verify", async (OtpIssuerVerifyRequest request,
            [FromServices] OtpIssuerBridgeOptions settings, [FromServices] IOtpIssuerFlowResolver resolver,
            [FromServices] IOtpIssuerOperations operations, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers["Cache-Control"] = "no-store";
            if (request.ChallengeId == Guid.Empty || request.ExpectedRevision < 0) return Results.BadRequest();
            var binding = await ResolveAsync(request.Flow, settings, resolver, ct);
            if (binding is null) return Results.StatusCode(403);
            // Invalid/absent code is still an attempt in the existing kernel.
            var result = await operations.VerifyAsync(request.ChallengeId,
                request.ExpectedRevision, binding, request.Code, ct);
            return Results.Ok(new { result = result.ToString() });
        });
        return endpoints;
    }

    // Separate candidate registration, service-authenticated only. This lookup
    // provides identification, never authentication or permission to send a code.
    public static IEndpointRouteBuilder MapOtpMobileLookupCandidate(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/internal/identity/otp/identify", async (OtpMobileLookupRequest request,
            [FromServices] OtpIssuerBridgeOptions settings, [FromServices] PostgresVerifiedMobileRegistry registry,
            HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers["Cache-Control"] = "no-store";
            if (request.Realm != settings.Realm || string.IsNullOrWhiteSpace(request.ClientId) ||
                !settings.IsAllowedClient(request.ClientId) || request.Mobile is null ||
                request.Mobile.Length != 11 || !request.Mobile.StartsWith("09", StringComparison.Ordinal) ||
                !request.Mobile.All(char.IsAsciiDigit))
                return Results.StatusCode(403);
            var subject = await registry.FindBoundSubjectAsync(request.Realm, request.Mobile, ct);
            if (subject is not null &&
                await registry.FindBoundMobileAsync(request.Realm, subject, ct) != request.Mobile)
                subject = null;
            return Results.Ok(new { subject });
        }).RequireAuthorization(Policy);
        return endpoints;
    }

    // Stable internal wire vocabulary shared with the Java provider, not enum ordinals.
    private static IResult Receipt(OtpDeliveryReceipt receipt) => Results.Ok(new
    {
        status = receipt.Status.ToString(),
        challengeId = receipt.ChallengeId,
        revision = receipt.Revision,
    });

    private static async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow? flow, OtpIssuerBridgeOptions settings,
        IOtpIssuerFlowResolver resolver, CancellationToken ct)
    {
        if (flow is null || flow.Realm != settings.Realm || string.IsNullOrWhiteSpace(flow.ClientId) ||
            !settings.IsAllowedClient(flow.ClientId) || string.IsNullOrWhiteSpace(flow.SessionId) ||
            !Enum.TryParse<OtpPurpose>(flow.Purpose, false, out var purpose) ||
            !Enum.IsDefined(purpose) || purpose.ToString() != flow.Purpose)
            return null;
        var binding = await resolver.ResolveAsync(flow, ct);
        if (binding is null || binding.Realm != flow.Realm || binding.ClientId != flow.ClientId ||
            binding.AuthenticationSessionId != flow.SessionId || binding.Purpose != purpose ||
            (purpose == OtpPurpose.Registration ? binding.Subject is not null : string.IsNullOrWhiteSpace(binding.Subject)) ||
            binding.Mobile is null || binding.Mobile.Length != 11 ||
            !binding.Mobile.StartsWith("09", StringComparison.Ordinal) || !binding.Mobile.All(char.IsAsciiDigit))
            return null;
        return binding;
    }
}
