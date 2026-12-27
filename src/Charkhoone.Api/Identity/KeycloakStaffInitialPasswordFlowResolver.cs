using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StaffInitialPasswordEvidence(string Realm, string ClientId, string SessionId,
    string Purpose, string Subject, string Mobile, bool Disabled, string[] RoleIds);

public interface IStaffInitialPasswordFlowResolver : IOtpIssuerFlowResolver
{
    Task<OtpBinding?> ResolvePasswordWriteAsync(OtpIssuerFlow flow, CancellationToken ct);
    Task<OtpBinding?> ResolvePasswordConfirmationAsync(OtpIssuerFlow flow, CancellationToken ct);
    Task<bool> CheckActivationAsync(CentralAccountProvisioningEntry entry, CancellationToken ct);
}

// This admission logic has no credential or activation side effects.
public sealed class StaffInitialPasswordAdmission
{
    private readonly OtpIssuerBridgeOptions settings;
    private readonly HashSet<string> clients;
    private readonly HashSet<string> roles;

    public StaffInitialPasswordAdmission(OtpIssuerBridgeOptions settings, IEnumerable<string> clients,
        IEnumerable<string> allowedRoleIds, string customerRoleId)
    {
        this.settings = settings;
        this.clients = new(clients, StringComparer.Ordinal);
        roles = new(allowedRoleIds, StringComparer.Ordinal);
        if (this.clients.Count == 0 || this.clients.Any(c => string.IsNullOrWhiteSpace(c) || !settings.IsAllowedClient(c)) ||
            roles.Any(string.IsNullOrWhiteSpace) || roles.Contains(customerRoleId))
            throw new ArgumentException("Explicit staff initial-password client and role policy required.");
    }

    internal static string? ExpectedPartnerCategory(string? clientId) => clientId switch
    {
        "charkhoone-bank-web" => "bank-manager",
        "charkhoone-organization-web" => "organization-manager",
        "charkhoone-brokerage-web" => "brokerage-manager",
        _ => null
    };

    public bool AcceptsActivationRoles(string[]? roleIds) => roleIds is not null && roleIds.All(roles.Contains);
    public bool Accepts(OtpIssuerFlow flow) => flow.Realm == settings.Realm &&
        flow.Purpose == nameof(OtpPurpose.InitialPassword) && clients.Contains(flow.ClientId) &&
        !string.IsNullOrWhiteSpace(flow.SessionId) && flow.SessionId.Length <= 2048;

    public async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, StaffInitialPasswordEvidence? evidence,
        EfCentralAccountProvisioning provisioning, PostgresVerifiedMobileRegistry registry, CancellationToken ct,
        bool reservedWrite = false)
    {
        if (!Accepts(flow) || evidence is null || evidence.Realm != flow.Realm ||
            evidence.ClientId != flow.ClientId || evidence.SessionId != flow.SessionId || evidence.Purpose != flow.Purpose ||
            !evidence.Disabled || evidence.RoleIds is null || evidence.RoleIds.Any(role => !roles.Contains(role)) ||
            !Guid.TryParseExact(evidence.Subject, "D", out var subject) || subject == Guid.Empty ||
            evidence.Subject != subject.ToString("D") ||
            evidence.Mobile is null || evidence.Mobile.Length != 11 ||
            !evidence.Mobile.StartsWith("09", StringComparison.Ordinal) || !evidence.Mobile.All(char.IsAsciiDigit))
            return null;
        var requestId = await provisioning.FindInitialPasswordRequestAsync(subject, evidence.Mobile, ct);
        if (requestId is null) return null;
        // Exact production partner clients accept only their own prepared category.
        // Existing explicitly allowlisted non-partner fixture/internal clients remain
        // governed by the existing issuer and provisioning contract.
        var entry=await provisioning.FindForSubjectAsync(subject,ct);
        if(entry is null||entry.Id!=requestId||entry.State!="created")return null;
        var category=ExpectedPartnerCategory(flow.ClientId);
        if(EfCentralAccountProvisioning.IsScopedStaff(entry.Category))
        {
            var matches=entry.Category switch
            {
                "bank-staff"=>category=="bank-manager"&&entry.BankId is not null&&entry.OrganizationId is null&&entry.BrokerageId is null,
                "organization-staff"=>category=="organization-manager"&&entry.OrganizationId is not null&&entry.BankId is null&&entry.BrokerageId is null,
                "brokerage-staff"=>category=="brokerage-manager"&&entry.BrokerageId is not null&&entry.BankId is null&&entry.OrganizationId is null,
                _=>false
            };
            if(!matches)return null;
        }
        else if(category is not null&&entry.Category!=category)return null;
        if (!reservedWrite && !await registry.IsInitialPasswordIdentityAvailableAsync(flow.Realm, evidence.Mobile, evidence.Subject, flow.ClientId, flow.SessionId, ct))
            return null;
        return new OtpBinding(flow.Realm, flow.ClientId, flow.SessionId, OtpPurpose.InitialPassword,
            evidence.Subject, evidence.Mobile);
    }
}

public sealed class KeycloakStaffInitialPasswordFlowResolver : IStaffInitialPasswordFlowResolver, IDisposable
{
    private readonly KeycloakOtpEvidenceClient evidence;
    private readonly OtpIssuerBridgeOptions settings;
    private readonly StaffInitialPasswordAdmission admission;
    private readonly IServiceScopeFactory scopes;
    private readonly PostgresVerifiedMobileRegistry registry;

    public KeycloakStaffInitialPasswordFlowResolver(OtpIssuerBridgeOptions settings, string evidenceClientId,
        string evidenceClientSecret, StaffInitialPasswordAdmission admission, IServiceScopeFactory scopes,
        PostgresVerifiedMobileRegistry registry)
    {
        this.settings = settings;
        evidence = new(settings, evidenceClientId, evidenceClientSecret);
        this.admission = admission;
        this.scopes = scopes;
        this.registry = registry;
    }

    public Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct) => ResolveAsync(flow, "staff-initial-password", false, ct);

    public Task<OtpBinding?> ResolvePasswordWriteAsync(OtpIssuerFlow flow, CancellationToken ct) =>
        ResolveAsync(flow, "staff-initial-password-write", true, ct);

    public Task<OtpBinding?> ResolvePasswordConfirmationAsync(OtpIssuerFlow flow, CancellationToken ct) =>
        ResolveAsync(flow, "staff-initial-password-confirm", true, ct);

    private async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, string operation, bool reservedWrite, CancellationToken ct)
    {
        if (!admission.Accepts(flow)) return null;
        var proof = await evidence.ReadAsync<StaffInitialPasswordEvidence>(flow, operation, ct);
        if (proof is null) return null;
        await using var scope = scopes.CreateAsyncScope();
        return await admission.ResolveAsync(flow, proof,
            scope.ServiceProvider.GetRequiredService<EfCentralAccountProvisioning>(), registry, ct, reservedWrite);
    }

    public async Task<bool> CheckActivationAsync(CentralAccountProvisioningEntry entry, CancellationToken ct)
    {
        if (entry.State != "created" || entry.Subject is not { } subject) return false;
        var proof = await evidence.ReadAsync<ActivationEvidence>(new { realm = settings.Realm, subject = subject.ToString("D") },
            "staff-activation", ct);
        return proof is not null && proof.Realm == settings.Realm && proof.Subject == subject.ToString("D") &&
            proof.Disabled && !string.IsNullOrWhiteSpace(proof.Username) &&
            EfCentralAccountProvisioning.HashUsername(proof.Username) == entry.UsernameHash &&
            admission.AcceptsActivationRoles(proof.RoleIds);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record ActivationEvidence(string Realm, string Subject, string Username, bool Disabled, string[] RoleIds);

    public void Dispose() => evidence.Dispose();
}
