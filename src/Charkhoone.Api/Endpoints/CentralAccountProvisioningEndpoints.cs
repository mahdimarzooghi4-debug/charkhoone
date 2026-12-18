using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.IdentityMessaging;

namespace Charkhoone.Api.Endpoints;

public static partial class CentralAccountProvisioningEndpoints
{
    public static RouteGroupBuilder MapCentralAccountProvisioningEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin/users/provisioning").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPut("/{id:guid}", CreateAsync);
        route.MapGet("", ListAsync);
        route.MapGet("/{id:guid}", ReadAsync);
        route.MapPost("/{id:guid}/activate", ActivateAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Request(string? Category, Guid? PartnerId, string? Username, string? Email, string? FirstName, string? LastName, string? Mobile);

    private static bool Enabled(IConfiguration config) => config.GetValue<bool>("CentralAccountProvisioning:Enabled");

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static object Projection(CentralAccountProvisioningEntry row, bool confirmed = false, bool activationAvailable = false,
        string? accountState = null, Guid? internalUserId = null, bool bindingAvailable = false) => new
    {
        row.Id, row.Category, partnerId = row.BankId ?? row.OrganizationId ?? row.BrokerageId,
        row.State, subject = row.State == "created" ? row.Subject : null,
        mobileRegistered = true, mobileVerified = confirmed, passwordConfirmed = confirmed,
        activationState = row.ActivationState, activationAvailable = activationAvailable,
        activationAuthorized = false, accountState, internalUserId, bindingAvailable
    };

    private static async Task<IResult> ListAsync(int? page, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfCentralAccountProvisioning registry, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        var number = page ?? 1;
        if (number < 1 || number > 10000) return Results.BadRequest();
        const int size = 25;
        var rows = await registry.ListForActorAsync(actor, number, size, ct);
        http.Response.Headers["Cache-Control"] = "no-store";
        return Results.Ok(new { items = rows.Take(size), page = number, hasMore = rows.Count > size });
    }

    private static async Task<IResult> ReadAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfCentralAccountProvisioning registry, IConfiguration config, HttpContext http,
        KeycloakAdminUsersClient provider, EfInternalStaffRegistry identity, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        var row = await registry.ReadAsync(id, ct);
        if (row is null || row.ActorId != actor) return Results.NotFound();
        var confirmed = false;
        if (row.State == "created" && row.Subject is { } subject &&
            config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled") &&
            http.RequestServices.GetService<PostgresVerifiedMobileRegistry>() is { } mobileRegistry &&
            http.RequestServices.GetService<OtpIssuerBridgeOptions>() is { } issuer)
        {
            confirmed = await mobileRegistry.HasConfirmedStaffPasswordAsync(issuer.Realm, row.ExpectedMobile, subject.ToString("D"), ct);
        }
        string? accountState = null;
        Guid? internalUserId = null;
        var bindingAvailable = false;
        // The historical activation receipt is not a current account-state read.
        // Never expose an appointment target from a pending or disabled account.
        if (row.ActivationState == "activated" && row.Subject is { } activated &&
            await registry.IsActivatedSubjectAsync(activated, ct))
        {
            var state = await provider.ReadAccountStateAsync(activated.ToString("D"), ct);
            accountState = state.ToString().ToLowerInvariant();
            if (state == KeycloakAccountState.Enabled && config.GetValue<bool>("InternalStaffRegistry:IdentityBindingEnabled"))
            {
                var mapped = await identity.FindIdentityAsync(activated.ToString("D"), ct);
                if (mapped != Guid.Empty) internalUserId = mapped;
                else bindingAvailable = true;
            }
        }
        http.Response.Headers["Cache-Control"] = "no-store";
        return Results.Ok(Projection(row, confirmed, confirmed && row.ActivationState == "not_started" && ActivationEnabled(config),
            accountState, internalUserId, bindingAvailable));
    }

    private static bool ActivationEnabled(IConfiguration config) =>
        Enabled(config) && config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled") &&
        config.GetValue<bool>("CentralAccountProvisioning:ActivationEnabled");

    private static async Task<IResult> ActivateAsync(Guid id, HttpContext http, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralAccountProvisioning registry, KeycloakAdminUsersClient provider,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!ActivationEnabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || http.Request.ContentLength is > 0 ||
            http.Request.Headers.ContainsKey("Transfer-Encoding")) return Results.BadRequest();
        http.Response.Headers["Cache-Control"] = "no-store";
        var row = await registry.ReadAsync(id, ct);
        if (row is null || row.ActorId != actor) return Results.NotFound();
        if (row.State != "created" || row.Subject is not { } subject ||
            string.Equals(principal.FindFirstValue("sub"), subject.ToString("D"), StringComparison.OrdinalIgnoreCase))
            return Results.Conflict();
        if (row.ActivationState == "activated") return Results.Ok(Projection(row, true));
        if (row.ActivationState != "not_started") return Results.Conflict(Projection(row));
        var mobile = http.RequestServices.GetService<PostgresVerifiedMobileRegistry>();
        var issuer = http.RequestServices.GetService<OtpIssuerBridgeOptions>();
        var evidence = http.RequestServices.GetService<IStaffInitialPasswordFlowResolver>();
        if (mobile is null || issuer is null || evidence is null ||
            !Uri.TryCreate(config["KeycloakAdmin:BaseUrl"], UriKind.Absolute, out var adminBase) ||
            !Uri.TryCreate(issuer.Authority, UriKind.Absolute, out var authority) ||
            (adminBase.Scheme == Uri.UriSchemeHttps && adminBase.GetLeftPart(UriPartial.Authority) != authority.GetLeftPart(UriPartial.Authority)) ||
            !string.Equals(config["KeycloakAdmin:Realm"]?.Trim(), issuer.Realm, StringComparison.Ordinal) ||
            !string.Equals(config["Authentication:Authority"]?.Trim().TrimEnd('/'), issuer.Authority, StringComparison.Ordinal))
            return Results.StatusCode(503);
        if (!await mobile.HasConfirmedStaffPasswordAsync(issuer.Realm, row.ExpectedMobile, subject.ToString("D"), ct))
            return Results.Conflict(Projection(row));
        if (!await evidence.CheckActivationAsync(row, ct)) return Results.Conflict(Projection(row, true));
        if (!await registry.AdmitActivationAsync(id, subject, actor, time.GetUtcNow(), ct))
            return Results.Conflict();
        var confirmed = false;
        try
        {
            // Re-check the issuer after durable admission; only this scoped action
            // may bypass the generic reservation denial for the exact username.
            if (await evidence.CheckActivationAsync(row, ct))
            {
                var result = await provider.SetEnabledAsync(subject.ToString("D"), true, ct,
                    (name, _) => Task.FromResult(EfCentralAccountProvisioning.HashUsername(name) != row.UsernameHash), requireDisabled: true);
                confirmed = result == KeycloakUserMutationResult.Succeeded &&
                    await provider.ReadAccountStateAsync(subject.ToString("D"), ct) == KeycloakAccountState.Enabled;
            }
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        catch (OperationCanceledException) { }
        await registry.CompleteActivationAsync(id, actor, confirmed, time.GetUtcNow(), CancellationToken.None);
        var completed = await registry.ReadAsync(id, CancellationToken.None)
            ?? throw new InvalidOperationException("Activation record missing.");
        return confirmed ? Results.Ok(Projection(completed, true)) :
            Results.Json(Projection(completed, true), statusCode: 503);
    }

    private static async Task<IResult> CreateAsync(Guid id, HttpRequest http, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralAccountProvisioning registry, KeycloakAdminUsersClient provider,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || !http.HasJsonContentType()) return Results.BadRequest();
        Request? input;
        try { input = await http.ReadFromJsonAsync<Request>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input is null || input.Category is not ("internal-staff" or "bank-manager" or "organization-manager" or "brokerage-manager"))
            return Results.BadRequest();
        var category = input.Category;
        if (category == "internal-staff" ? input.PartnerId is not null : input.PartnerId is null || input.PartnerId == Guid.Empty)
            return Results.BadRequest();
        var requiredFlag = category switch
        {
            "bank-manager" => "CentralPartnerDirectory:BanksEnabled",
            "organization-manager" => "CentralPartnerDirectory:OrganizationsEnabled",
            "brokerage-manager" => "CentralBrokerageRegistry:Enabled",
            _ => "InternalStaffRegistry:NominationsEnabled"
        };
        if (!config.GetValue<bool>(requiredFlag)) return Results.NotFound();
        var username = input.Username?.Trim();
        var mobile = CanonicalMobile(input.Mobile);
        var email = Clean(input.Email);
        var first = Clean(input.FirstName);
        var last = Clean(input.LastName);
        if (mobile is null || username is null || !ValidUsername().IsMatch(username) ||
            (email is not null && (email.Length > 254 || !new EmailAddressAttribute().IsValid(email))) ||
            first?.Length > 100 || last?.Length > 100 || first?.Any(char.IsControl) == true || last?.Any(char.IsControl) == true)
            return Results.BadRequest();

        var payload = new CreateKeycloakUserRequest(username, email, first, last);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));
        var admission = await registry.AdmitAsync(id, category, input.PartnerId, actor, hash, username, mobile, time.GetUtcNow(), ct);
        if (admission.Outcome == "missing") return Results.NotFound();
        if (admission.Entry is null) return Results.Conflict();
        if (admission.Outcome == "existing")
            return admission.Entry.State == "created" ? Results.Ok(Projection(admission.Entry)) :
                Results.Conflict(Projection(admission.Entry)); // No automatic resend or adoption.
        var state = "unknown";
        Guid? providerSubject = null;
        try
        {
            (state, providerSubject) = await provider.CreatePendingScopedAsync(payload, ct);
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        catch (OperationCanceledException) { }
        await registry.CompleteAsync(id, actor, state, providerSubject, time.GetUtcNow(), CancellationToken.None);
        var completed = await registry.ReadAsync(id, CancellationToken.None)
            ?? throw new InvalidOperationException("Provisioning record missing.");
        return state == "created" ? Results.Json(Projection(completed), statusCode: 201) :
            state == "conflict" ? Results.Conflict(Projection(completed)) : Results.Json(Projection(completed), statusCode: 503);
    }

    private static string? CanonicalMobile(string? value)
    {
        if (value is null || value.Length > 64) return null;
        var normalized = new string(value.Trim().Select(ch => ch switch
        {
            >= '\u06f0' and <= '\u06f9' => (char)('0' + ch - '\u06f0'),
            >= '\u0660' and <= '\u0669' => (char)('0' + ch - '\u0660'),
            _ => ch
        }).ToArray());
        return normalized.Length == 11 && normalized.StartsWith("09", StringComparison.Ordinal) &&
            normalized.All(char.IsAsciiDigit) ? normalized : null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    [GeneratedRegex("^[A-Za-z0-9._@+\\-]{3,120}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidUsername();
}
