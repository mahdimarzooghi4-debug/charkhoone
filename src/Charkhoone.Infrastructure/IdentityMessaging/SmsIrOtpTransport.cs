using System.Net.Http.Json;
using System.Text.Json;
using Charkhoone.Application.IdentityMessaging;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.IdentityMessaging;

public sealed class UnavailableOtpSmsTransport : IOtpSmsTransport
{
    public Task<OtpSmsResult> SendAsync(string mobile, string code, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new OtpSmsResult(OtpSmsStatus.Unavailable));
    }
}

// Fixed destination, no forwarding, no provider retry, no logging of credentials or challenge payloads.
// This transport is not exposed as an HTTP endpoint.
public sealed class SmsIrOtpTransport : IOtpSmsTransport, IDisposable
{
    private static readonly Uri Destination = new("https://api.sms.ir/v1/send/verify");
    private readonly HttpClient _client;
    private readonly string _apiKey;
    private readonly int _templateId;

    public SmsIrOtpTransport(HttpClient client, string apiKey, int templateId)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        if (apiKey.Any(c => c <= 32 || c >= 127) || templateId <= 0)
            throw new ArgumentException("Invalid SMS transport configuration.");
        _client = client;
        _apiKey = apiKey;
        _templateId = templateId;
    }

    public static IOtpSmsTransport FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!string.Equals(configuration["IdentityMessaging:Mode"], "SmsIr", StringComparison.Ordinal))
            return new UnavailableOtpSmsTransport();

        var key = configuration["IdentityMessaging:SmsIr:ApiKey"];
        if (string.IsNullOrWhiteSpace(key) || key.Any(c => c <= 32 || c >= 127) ||
            !int.TryParse(configuration["IdentityMessaging:SmsIr:TemplateId"], out var templateId) ||
            templateId <= 0)
            return new UnavailableOtpSmsTransport();

        // Separate client, no HTTP redirect (custom API-key header must never leave the approved origin).
        // Timeout and response size are transport limits, not OTP lifetime/attempt policies.
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(10),
            MaxResponseContentBufferSize = 16 * 1024,
        };
        return new SmsIrOtpTransport(client, key, templateId);
    }

    public async Task<OtpSmsResult> SendAsync(string mobile, string code, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Canonical Iranian mobile format supplied by the future challenge coordinator.
        // No guessed normalization, recipient substitution or provider URL configuration.
        if (mobile is null || mobile.Length != 11 || !mobile.StartsWith("09", StringComparison.Ordinal) ||
            !mobile.All(char.IsAsciiDigit) || string.IsNullOrEmpty(code) || code.Length > 64 ||
            !code.All(char.IsAsciiDigit))
            return new OtpSmsResult(OtpSmsStatus.InvalidInput);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Destination)
            {
                Content = JsonContent.Create(new
                {
                    mobile,
                    templateId = _templateId,
                    parameters = new[] { new { name = "CODE", value = code } },
                }),
            };
            request.Headers.Add("X-API-KEY", _apiKey);
            using var response = await _client.SendAsync(request, cancellationToken);
            // No automatic resend on an ambiguous outcome: the provider may already have accepted it.
            if (!response.IsSuccessStatusCode)
                return new OtpSmsResult(OtpSmsStatus.Unconfirmed);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.Number ||
                !status.TryGetInt32(out var statusCode) || statusCode != 1 ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("messageId", out var id) || id.ValueKind != JsonValueKind.Number ||
                !id.TryGetInt64(out var messageId) || messageId <= 0)
                return new OtpSmsResult(OtpSmsStatus.Unconfirmed);

            return new OtpSmsResult(OtpSmsStatus.Accepted, messageId);
        }
        catch (HttpRequestException) { return new OtpSmsResult(OtpSmsStatus.Unconfirmed); }
        catch (JsonException) { return new OtpSmsResult(OtpSmsStatus.Unconfirmed); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return new OtpSmsResult(OtpSmsStatus.Unconfirmed); }
    }

    public void Dispose() => _client.Dispose();
}
