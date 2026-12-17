using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;

namespace Charkhoone.Api.Identity;

// Dedicated, explicitly configured read-only caller for the reverse issuer channel.
// No runtime registration. No browser token, shared app service, redirect, or fallback.
public sealed class KeycloakOtpLoginFlowResolver : IOtpIssuerFlowResolver, IDisposable
{
    private readonly HttpClient http;
    private readonly Uri tokenUri;
    private readonly Uri evidenceUri;
    private readonly string clientId;
    private readonly string clientSecret;
    private readonly string realm;
    private readonly string customerRoleId;
    private readonly HashSet<string> allowedRoleIds;
    private readonly PostgresVerifiedMobileRegistry registry;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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
        this.clientId = evidenceClientId;
        this.clientSecret = evidenceClientSecret;
        this.customerRoleId = customerRoleId;
        this.registry = registry;
        realm = settings.Realm;
        tokenUri = new Uri(settings.Authority + "/protocol/openid-connect/token");
        evidenceUri = new Uri(settings.Authority + "/charkhoone-otp-evidence/resolve");
        http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 32 * 1024,
        };
    }

    public async Task<OtpBinding?> ResolveAsync(OtpIssuerFlow flow, CancellationToken ct)
    {
        // No recovery/registration/password-change or privileged-account OTP policy invented.
        if (flow.Realm != realm || flow.Purpose != nameof(OtpPurpose.Login) ||
            string.IsNullOrWhiteSpace(flow.ClientId) || string.IsNullOrWhiteSpace(flow.SessionId) ||
            flow.SessionId.Length > 2048)
            return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, tokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                }),
            };
            using var tokenResponse = await http.SendAsync(request, ct);
            if (!tokenResponse.IsSuccessStatusCode) return null;
            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(Json, ct);
            if (token is null || string.IsNullOrWhiteSpace(token.AccessToken) ||
                !string.Equals(token.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
                return null;

            using var evidenceRequest = new HttpRequestMessage(HttpMethod.Post, evidenceUri)
            {
                Content = JsonContent.Create(flow, options: Json),
            };
            evidenceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            using var response = await http.SendAsync(evidenceRequest, ct);
            if (!response.IsSuccessStatusCode) return null;
            var evidence = await response.Content.ReadFromJsonAsync<SessionEvidence>(Json, ct);
            if (evidence is null || evidence.Realm != flow.Realm || evidence.ClientId != flow.ClientId ||
                evidence.SessionId != flow.SessionId || evidence.Purpose != flow.Purpose ||
                string.IsNullOrWhiteSpace(evidence.Subject) || evidence.CustomerRoleId != customerRoleId ||
                evidence.RoleIds is null || !evidence.RoleIds.Contains(customerRoleId, StringComparer.Ordinal) ||
                evidence.RoleIds.Any(role => !allowedRoleIds.Contains(role)))
                return null;
            var mobile = await registry.FindBoundMobileAsync(flow.Realm, evidence.Subject, ct);
            // Standalone phone login must not silently switch to a different number
            // if the subject binding changes after identification. Legacy identified
            // login has no original phone note and retains its existing semantics.
            if (mobile is null ||
                (evidence.IdentifiedMobile is not null &&
                    !string.Equals(mobile, evidence.IdentifiedMobile, StringComparison.Ordinal)) ||
                await registry.FindBoundSubjectAsync(flow.Realm, mobile, ct) != evidence.Subject)
                return null;
            return new OtpBinding(flow.Realm, flow.ClientId, flow.SessionId, OtpPurpose.Login,
                evidence.Subject, mobile);
        }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    public void Dispose() => http.Dispose();

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("token_type")] string? TokenType);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record SessionEvidence(string Realm, string ClientId, string SessionId, string Purpose,
        string Subject, string CustomerRoleId, string[] RoleIds, string? IdentifiedMobile = null);
}
