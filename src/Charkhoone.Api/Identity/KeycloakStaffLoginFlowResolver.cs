using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Identity;

// Explicitly configured internal staff only. The existing customer resolver
// remains separate. No password recovery or privileged login is admitted.
public sealed class KeycloakStaffLoginFlowResolver : IOtpIssuerFlowResolver, IDisposable
{
    private readonly OtpIssuerBridgeOptions settings;
    private readonly HashSet<string> clients;
    private readonly HashSet<string> roles;
    private readonly KeycloakOtpEvidenceClient evidence;
    private readonly IServiceScopeFactory scopes;
    private readonly PostgresVerifiedMobileRegistry registry;

    public KeycloakStaffLoginFlowResolver(OtpIssuerBridgeOptions settings, string evidenceClient, string evidenceSecret,
        IEnumerable<string> clients, IEnumerable<string> allowedRoles, string customerRoleId,
        IServiceScopeFactory scopes, PostgresVerifiedMobileRegistry registry)
    {
        this.settings = settings;
        this.clients = new(clients, StringComparer.Ordinal);
        roles = new(allowedRoles, StringComparer.Ordinal);
        if (this.clients.Count == 0 || this.clients.Any(c => !settings.IsAllowedClient(c)) ||
            roles.Contains(customerRoleId) || roles.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Explicit staff login policy required.");
        evidence = new(settings, evidenceClient, evidenceSecret);
        this.scopes = scopes;
        this.registry = registry;
    }

    public async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct)
    {
        if (flow.Realm != settings.Realm || flow.Purpose != nameof(OtpPurpose.Login) ||
            !clients.Contains(flow.ClientId) || string.IsNullOrWhiteSpace(flow.SessionId) || flow.SessionId.Length > 2048)
            return null;
        var proof = await evidence.ReadAsync<StaffLoginEvidence>(flow, "staff-login", ct);
        if (proof is null || proof.Realm != flow.Realm || proof.ClientId != flow.ClientId ||
            proof.SessionId != flow.SessionId || proof.Purpose != flow.Purpose ||
            proof.RoleIds is null || proof.RoleIds.Any(r => !roles.Contains(r)) ||
            !Guid.TryParseExact(proof.Subject, "D", out var subject) || subject == Guid.Empty ||
            proof.Subject != subject.ToString("D") || proof.Mobile is null ||
            proof.Mobile.Length != 11 || !proof.Mobile.StartsWith("09", StringComparison.Ordinal) ||
            !proof.Mobile.All(char.IsAsciiDigit)) return null;
        await using var scope = scopes.CreateAsyncScope();
        var provisioning = scope.ServiceProvider.GetRequiredService<EfCentralAccountProvisioning>();
        if (await provisioning.FindActivatedInternalStaffMobileAsync(subject, ct) != proof.Mobile ||
            await provisioning.FindActivatedInternalStaffSubjectAsync(proof.Mobile, ct) != subject ||
            !await registry.HasConfirmedStaffPasswordAsync(flow.Realm, proof.Mobile, proof.Subject, ct)) return null;
        return new OtpBinding(flow.Realm, flow.ClientId, flow.SessionId, OtpPurpose.Login, proof.Subject, proof.Mobile);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record StaffLoginEvidence(string Realm, string ClientId, string SessionId, string Purpose,
        string Subject, string Mobile, string[] RoleIds);

    public void Dispose() => evidence.Dispose();
}
