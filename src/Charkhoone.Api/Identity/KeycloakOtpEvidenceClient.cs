using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Charkhoone.Api.Identity;

// Dedicated reverse channel. Never forwards browser credentials or follows redirects.
internal sealed class KeycloakOtpEvidenceClient : IDisposable
{
    private readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 32 * 1024,
    };
    private readonly Uri tokenUri;
    private readonly Uri evidenceUri;
    private readonly string clientId;
    private readonly string clientSecret;
    private readonly ILogger? logger;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public KeycloakOtpEvidenceClient(OtpIssuerBridgeOptions settings, string clientId, string clientSecret, ILogger? logger = null)
    {
        this.logger = logger;
        if (string.IsNullOrWhiteSpace(clientId) || clientId == settings.ServiceClientId ||
            settings.IsAllowedClient(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new ArgumentException("Missing isolated evidence caller.");
        this.clientId = clientId;
        this.clientSecret = clientSecret;
        tokenUri = new Uri(settings.Authority + "/protocol/openid-connect/token");
        evidenceUri = new Uri(settings.Authority + "/charkhoone-otp-evidence/");
    }

    public async Task<T?> ReadAsync<T>(object flow, string resource, CancellationToken ct) where T : class
    {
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
            if (!tokenResponse.IsSuccessStatusCode)
            {
                logger?.LogWarning("OTP reverse channel token request denied: HTTP {Status}", (int)tokenResponse.StatusCode);
                return null;
            }
            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(Json, ct);
            if (token is null || string.IsNullOrWhiteSpace(token.AccessToken) ||
                !string.Equals(token.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase)) return null;
            using var evidenceRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(evidenceUri, resource))
            {
                Content = JsonContent.Create(flow, options: Json),
            };
            evidenceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            using var response = await http.SendAsync(evidenceRequest, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger?.LogWarning("OTP reverse evidence denied: HTTP {Status}", (int)response.StatusCode);
                return null;
            }
            return await response.Content.ReadFromJsonAsync<T>(Json, ct);
        }
        catch (HttpRequestException) { logger?.LogWarning("OTP reverse channel transport failure"); return null; }
        catch (JsonException) { logger?.LogWarning("OTP reverse channel JSON rejected"); return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { logger?.LogWarning("OTP reverse channel timed out"); return null; }
    }

    public void Dispose() => http.Dispose();
    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("token_type")] string? TokenType);
}
