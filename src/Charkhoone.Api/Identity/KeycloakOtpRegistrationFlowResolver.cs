using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;

namespace Charkhoone.Api.Identity;

public sealed record RegistrationFlowEvidence(OtpBinding Binding, string? CreatedSubject);

public interface IOtpRegistrationFlowResolver : IOtpIssuerFlowResolver
{
    Task<RegistrationFlowEvidence?> ResolveRegistrationAsync(OtpIssuerFlow flow, CancellationToken ct);
}

// Compose with the existing login resolver only in an explicitly configured issuer host.
public sealed class KeycloakOtpRegistrationFlowResolver : IOtpRegistrationFlowResolver, IDisposable
{
    private readonly KeycloakOtpEvidenceClient evidenceClient;
    private readonly IOtpIssuerFlowResolver login;
    private readonly OtpIssuerBridgeOptions settings;
    private readonly IStaffInitialPasswordFlowResolver? staff;
    private readonly KeycloakStaffLoginFlowResolver? staffLogin;

    public KeycloakOtpRegistrationFlowResolver(OtpIssuerBridgeOptions settings, string evidenceClientId,
        string evidenceClientSecret, IOtpIssuerFlowResolver login, IStaffInitialPasswordFlowResolver? staff = null,
        KeycloakStaffLoginFlowResolver? staffLogin = null)
    {
        this.settings = settings;
        this.login = login;
        this.staff = staff;
        this.staffLogin = staffLogin;
        evidenceClient = new KeycloakOtpEvidenceClient(settings, evidenceClientId, evidenceClientSecret);
    }

    public async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct) =>
        flow.Purpose == nameof(OtpPurpose.Registration)
            ? (await ResolveRegistrationAsync(flow, ct)) is { CreatedSubject: null } evidence ? evidence.Binding : null
            : flow.Purpose == nameof(OtpPurpose.InitialPassword)
                ? staff is null ? null : await staff.ResolveAsync(flow, ct)
                : (await login.ResolveAsync(flow, ct)) ??
                    (staffLogin is null ? null : await staffLogin.ResolveAsync(flow, ct));

    public async Task<RegistrationFlowEvidence?> ResolveRegistrationAsync(OtpIssuerFlow flow, CancellationToken ct)
    {
        if (flow.Realm != settings.Realm || flow.Purpose != nameof(OtpPurpose.Registration) ||
            string.IsNullOrWhiteSpace(flow.ClientId) || !settings.IsAllowedClient(flow.ClientId) ||
            string.IsNullOrWhiteSpace(flow.SessionId) || flow.SessionId.Length > 2048) return null;
        var evidence = await evidenceClient.ReadAsync<SessionEvidence>(flow, "registration", ct);
        if (evidence is null || evidence.Realm != flow.Realm || evidence.ClientId != flow.ClientId ||
            evidence.SessionId != flow.SessionId || evidence.Purpose != flow.Purpose ||
            evidence.Mobile is null || evidence.Mobile.Length != 11 ||
            !evidence.Mobile.StartsWith("09", StringComparison.Ordinal) || !evidence.Mobile.All(char.IsAsciiDigit) ||
            (evidence.CreatedSubject is not null &&
             (!Guid.TryParseExact(evidence.CreatedSubject, "D", out var id) || id == Guid.Empty)))
            return null;
        return new(new OtpBinding(flow.Realm, flow.ClientId, flow.SessionId, OtpPurpose.Registration,
            null, evidence.Mobile), evidence.CreatedSubject);
    }

    public void Dispose() => evidenceClient.Dispose();

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record SessionEvidence(string Realm, string ClientId, string SessionId, string Purpose,
        string? Mobile, string? CreatedSubject);
}
