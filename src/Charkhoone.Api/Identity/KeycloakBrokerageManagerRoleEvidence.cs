using System.Text.Json.Serialization;

namespace Charkhoone.Api.Identity;

public interface IBrokerageManagerRoleEvidence
{
    Task<KeycloakBrokerageManagerRoleState> ReadAsync(string subject, CancellationToken ct);
}

// Uses only the isolated existing evidence-service credentials and one narrow role
// read. No realm-management permissions, credential access, role writes or login grants.
internal sealed class KeycloakBrokerageManagerRoleEvidence : IBrokerageManagerRoleEvidence, IDisposable
{
    private readonly KeycloakOtpEvidenceClient client;
    private readonly string realm;

    public KeycloakBrokerageManagerRoleEvidence(OtpIssuerBridgeOptions settings, string clientId, string secret)
    {
        realm = settings.Realm;
        client = new(settings, clientId, secret);
    }

    public async Task<KeycloakBrokerageManagerRoleState> ReadAsync(string subject, CancellationToken ct)
    {
        if (!Guid.TryParseExact(subject, "D", out var id) || id == Guid.Empty || subject != id.ToString("D"))
            return KeycloakBrokerageManagerRoleState.Unavailable;
        var evidence = await client.ReadAsync<RoleEvidence>(new { realm, subject }, "brokerage-manager-role", ct);
        if (evidence is null || evidence.Realm != realm || evidence.Subject != subject)
            return KeycloakBrokerageManagerRoleState.Unavailable;
        return evidence.RoleState switch
        {
            "assigned" => KeycloakBrokerageManagerRoleState.Assigned,
            "not_assigned" => KeycloakBrokerageManagerRoleState.NotAssigned,
            _ => KeycloakBrokerageManagerRoleState.Unavailable
        };
    }

    public void Dispose() => client.Dispose();

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record RoleEvidence(string Realm, string Subject, string RoleState);
}
