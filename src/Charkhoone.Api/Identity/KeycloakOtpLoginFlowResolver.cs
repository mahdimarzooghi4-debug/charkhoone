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
    private readonly HashSet<string> allowedRoleIds;
    private readonly PostgresVerifiedMobileRegistry registry;

    public KeycloakOtpLoginFlowResolver(OtpIssuerBridgeOptions settings, string evidenceClientId,
        string evidenceClientSecret, string customerRoleId, IEnumerable<string> allowedRoleIds,
        PostgresVerifiedMobileRegistry registry)
    {
        if (string.IsNullOrWhiteSpace(evidenceClientId) ||
            evidenceClientId == settings.ServiceClientId || settings.IsAllowedClient(evidenceClientId) ||
            string.IsNullOrWhiteSpace(evidenceClientSecret) || string.IsNullOrWhiteSpace(customerRoleId))
            throw new ArgumentException("Missing isolated evidence caller or admission configuration.");
        this.allowedRoleIds = new HashSet<string>(allowedRoleIds, StringComparer.Ordinal);
        if (!this.allowedRoleIds.Contains(customerRoleId) || this.allowedRoleIds.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Explicit customer role allowlist required.");
        this.evidenceClient = new KeycloakOtpEvidenceClient(settings, evidenceClientId, evidenceClientSecret);
        this.customerRoleId = customerRoleId;
        this.registry = registry;
        realm = settings.Realm;
    }

    public async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct)
    {
        // Only the issuer can attest a live, explicitly selected recovery session.
        var recovery = flow.Purpose == nameof(OtpPurpose.PasswordRecovery);
        if (flow.Realm != realm || (!recovery && flow.Purpose != nameof(OtpPurpose.Login)) ||
            string.IsNullOrWhiteSpace(flow.ClientId) || string.IsNullOrWhiteSpace(flow.SessionId) ||
            flow.SessionId.Length > 2048)
            return null;
        try
        {
            var evidence = await evidenceClient.ReadAsync<SessionEvidence>(flow, "resolve", ct);
            if (evidence is null || evidence.Realm != flow.Realm || evidence.ClientId != flow.ClientId ||
                evidence.SessionId != flow.SessionId || evidence.Purpose != flow.Purpose ||
                string.IsNullOrWhiteSpace(evidence.Subject) || evidence.CustomerRoleId != customerRoleId ||
                (recovery && evidence.IdentifiedMobile is null) || evidence.RoleIds is null ||
                evidence.RoleIds.Any(role => !allowedRoleIds.Contains(role)))
                return null;
            // A roleless account is accepted only for phone login when it was
            // created by the verified registration protocol. No role is granted.
            if (!evidence.RoleIds.Contains(customerRoleId, StringComparer.Ordinal) &&
                !(evidence.RoleIds.Length == 0 && evidence.IdentifiedMobile is not null &&
                  await registry.IsProvisionedSubjectAsync(flow.Realm, evidence.Subject, ct))) return null;
            var mobile = await registry.FindBoundMobileAsync(flow.Realm, evidence.Subject, ct);
            // Standalone phone login must not silently switch to a different number
            // if the subject binding changes after identification. Legacy identified
            // login has no original phone note and retains its existing semantics.
            if (mobile is null ||
                (evidence.IdentifiedMobile is not null &&
                    !string.Equals(mobile, evidence.IdentifiedMobile, StringComparison.Ordinal)) ||
                await registry.FindBoundSubjectAsync(flow.Realm, mobile, ct) != evidence.Subject)
                return null;
            return new OtpBinding(flow.Realm, flow.ClientId, flow.SessionId,
                recovery ? OtpPurpose.PasswordRecovery : OtpPurpose.Login,
                evidence.Subject, mobile);
        }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    public void Dispose() => evidenceClient.Dispose();

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record SessionEvidence(string Realm, string ClientId, string SessionId, string Purpose,
        string Subject, string CustomerRoleId, string[] RoleIds, string? IdentifiedMobile = null);
}
