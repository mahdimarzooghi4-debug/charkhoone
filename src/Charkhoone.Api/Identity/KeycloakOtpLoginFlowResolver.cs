using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;

namespace Charkhoone.Api.Identity;

// Dedicated, explicitly configured read-only caller for the reverse issuer channel.
// No runtime registration. No browser token, shared app service, redirect, or fallback.
public sealed class KeycloakOtpLoginFlowResolver : IOtpIssuerFlowResolver, IDisposable
{
    private readonly KeycloakOtpEvidenceClient evidenceClient;
    private readonly string realm;
    private readonly string customerRoleId;
    private readonly string? customerOfflineAccessRoleId;
    private readonly HashSet<string> allowedRoleIds;
    private readonly PostgresVerifiedMobileRegistry registry;
    private readonly ILogger<KeycloakOtpLoginFlowResolver>? logger;

    public KeycloakOtpLoginFlowResolver(OtpIssuerBridgeOptions settings, string evidenceClientId,
        string evidenceClientSecret, string customerRoleId, IEnumerable<string> allowedRoleIds,
        PostgresVerifiedMobileRegistry registry, ILogger<KeycloakOtpLoginFlowResolver>? logger = null,
        string? customerOfflineAccessRoleId = null)
    {
        if (string.IsNullOrWhiteSpace(evidenceClientId) ||
            evidenceClientId == settings.ServiceClientId || settings.IsAllowedClient(evidenceClientId) ||
            string.IsNullOrWhiteSpace(evidenceClientSecret) || string.IsNullOrWhiteSpace(customerRoleId))
            throw new ArgumentException("Missing isolated evidence caller or admission configuration.");
        this.allowedRoleIds = new HashSet<string>(allowedRoleIds, StringComparer.Ordinal);
        if (!this.allowedRoleIds.Contains(customerRoleId) || this.allowedRoleIds.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Explicit customer role allowlist required.");
        if (customerOfflineAccessRoleId is not null &&
            (!Guid.TryParseExact(customerOfflineAccessRoleId, "D", out var offlineRole) || offlineRole == Guid.Empty ||
             customerOfflineAccessRoleId != offlineRole.ToString("D") || customerOfflineAccessRoleId == customerRoleId ||
             !this.allowedRoleIds.Contains(customerOfflineAccessRoleId)))
            throw new ArgumentException("Exact customer offline-access role must be explicitly allowed.");
        this.customerOfflineAccessRoleId = customerOfflineAccessRoleId;
        this.evidenceClient = new KeycloakOtpEvidenceClient(settings, evidenceClientId, evidenceClientSecret, logger);
        this.logger = logger;
        this.customerRoleId = customerRoleId;
        this.registry = registry;
        realm = settings.Realm;
    }

    // Only bounded static reason codes. Never include request values, identifiers
    // or exception messages. Public responses and rejection status are unchanged.
    private OtpBinding? Denied(string reason)
    {
        logger?.LogWarning("OTP login admission denied: {Reason}", reason);
        return null;
    }

    public async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct)
    {
        // Only the issuer can attest a live, explicitly selected recovery session.
        var recovery = flow.Purpose == nameof(OtpPurpose.PasswordRecovery);
        if (flow.Realm != realm || (!recovery && flow.Purpose != nameof(OtpPurpose.Login)) ||
            string.IsNullOrWhiteSpace(flow.ClientId) || string.IsNullOrWhiteSpace(flow.SessionId) ||
            flow.SessionId.Length > 2048)
            return Denied("invalid-flow");
        try
        {
            var evidence = await evidenceClient.ReadAsync<SessionEvidence>(flow, "resolve", ct);
            if (evidence is null) return Denied("reverse-evidence-unavailable");
            if (evidence.Realm != flow.Realm || evidence.ClientId != flow.ClientId ||
                evidence.SessionId != flow.SessionId || evidence.Purpose != flow.Purpose ||
                string.IsNullOrWhiteSpace(evidence.Subject) ||
                (recovery && evidence.IdentifiedMobile is null))
                return Denied("session-claim-mismatch");
            if (evidence.CustomerRoleId != customerRoleId) return Denied("customer-role-id-mismatch");
            if (evidence.RoleIds is null || evidence.RoleIds.Any(role => !allowedRoleIds.Contains(role)))
                return Denied("effective-role-policy");
            // A roleless account is accepted only for phone login when it was
            // created by the verified registration protocol. The optional exact
            // reviewed offline_access role is not an application/customer role.
            var ordinaryRoleless = evidence.RoleIds.Length == 0 ||
                (customerOfflineAccessRoleId is not null && evidence.RoleIds.Length == 1 &&
                 evidence.RoleIds[0] == customerOfflineAccessRoleId);
            if (!evidence.RoleIds.Contains(customerRoleId, StringComparer.Ordinal) &&
                !(ordinaryRoleless && evidence.IdentifiedMobile is not null &&
                  await registry.IsProvisionedSubjectAsync(flow.Realm, evidence.Subject, ct))) return Denied("roleless-provisioning-not-proven");
            var mobile = await registry.FindBoundMobileAsync(flow.Realm, evidence.Subject, ct);
            // Standalone phone login must not silently switch to a different number
            // if the subject binding changes after identification. Legacy identified
            // login has no original phone note and retains its existing semantics.
            if (mobile is null ||
                (evidence.IdentifiedMobile is not null &&
                    !string.Equals(mobile, evidence.IdentifiedMobile, StringComparison.Ordinal)) ||
                await registry.FindBoundSubjectAsync(flow.Realm, mobile, ct) != evidence.Subject)
                return Denied("bound-subject-or-mobile-mismatch");
            return new OtpBinding(flow.Realm, flow.ClientId, flow.SessionId,
                recovery ? OtpPurpose.PasswordRecovery : OtpPurpose.Login,
                evidence.Subject, mobile);
        }
        catch (HttpRequestException) { return Denied("transport-failure"); }
        catch (JsonException) { return Denied("invalid-evidence-json"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Denied("evidence-timeout"); }
    }

    public void Dispose() => evidenceClient.Dispose();

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record SessionEvidence(string Realm, string ClientId, string SessionId, string Purpose,
        string Subject, string CustomerRoleId, string[] RoleIds, string? IdentifiedMobile = null);
}
