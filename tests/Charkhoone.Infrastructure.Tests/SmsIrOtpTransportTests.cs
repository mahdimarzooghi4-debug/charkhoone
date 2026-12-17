using System.Net;
using System.Text.Json;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Infrastructure.Tests;

public sealed class SmsIrOtpTransportTests
{
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("SmsIr", null, "814274")]
    [InlineData("SmsIr", "synthetic-test-key", "0")]
    [InlineData("DevelopmentMock", "synthetic-test-key", "814274")]
    public async Task UnconfiguredOrUnsupportedMode_CannotSend(string? mode, string? key, string? template)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityMessaging:Mode"] = mode,
            ["IdentityMessaging:SmsIr:ApiKey"] = key,
            ["IdentityMessaging:SmsIr:TemplateId"] = template,
        }).Build();
        var services = new ServiceCollection();
        services.AddInfrastructure(config);
        using var provider = services.BuildServiceProvider();
        var transport = provider.GetRequiredService<IOtpSmsTransport>();
        Assert.IsType<UnavailableOtpSmsTransport>(transport);
        Assert.Equal(OtpSmsStatus.Unavailable, (await transport.SendAsync("09120000000", "012345")).Status);
    }

    [Fact]
    public async Task ExactProviderRequest_AndPositiveAcknowledgement()
    {
        var handler = new CaptureHandler(HttpStatusCode.OK, """{"status":1,"data":{"messageId":123}}""");
        using var transport = new SmsIrOtpTransport(new HttpClient(handler), "synthetic-test-key", 814274);
        var result = await transport.SendAsync("09120000000", "012345");
        Assert.Equal(OtpSmsStatus.Accepted, result.Status);
        Assert.Equal(123L, result.ProviderMessageId);
        Assert.Equal(1, handler.Calls);
        Assert.Equal("https://api.sms.ir/v1/send/verify", handler.Url);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("synthetic-test-key", handler.Key);
        using var json = JsonDocument.Parse(handler.Body!);
        Assert.Equal("09120000000", json.RootElement.GetProperty("mobile").GetString());
        Assert.Equal(814274, json.RootElement.GetProperty("templateId").GetInt32());
        var p = Assert.Single(json.RootElement.GetProperty("parameters").EnumerateArray());
        Assert.Equal("CODE", p.GetProperty("name").GetString());
        Assert.Equal("012345", p.GetProperty("value").GetString());
    }

    [Theory]
    [InlineData(200, """{"status":0,"data":{"messageId":123}}""")]
    [InlineData(200, """{"status":1,"data":null}""")]
    [InlineData(200, """{"status":1,"data":{"messageId":0}}""")]
    [InlineData(200, """{"status":"1","data":{"messageId":123}}""")]
    [InlineData(200, "not json")]
    [InlineData(302, """{"status":1,"data":{"messageId":123}}""")]
    [InlineData(429, "{}")]
    [InlineData(500, "{}")]
    public async Task AmbiguousOrFailedResponse_IsNotAccepted_AndNeverRetried(int status, string body)
    {
        var handler = new CaptureHandler((HttpStatusCode)status, body);
        using var transport = new SmsIrOtpTransport(new HttpClient(handler), "synthetic-test-key", 814274);
        var result = await transport.SendAsync("09120000000", "123456");
        Assert.Equal(OtpSmsStatus.Unconfirmed, result.Status);
        Assert.Null(result.ProviderMessageId);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("+989120000000", "123456")]
    [InlineData("09120000000", "")]
    [InlineData("09120000000", "12x456")]
    public async Task InvalidInput_NeverReachesProvider(string mobile, string code)
    {
        var handler = new CaptureHandler(HttpStatusCode.OK, "{}");
        using var transport = new SmsIrOtpTransport(new HttpClient(handler), "synthetic-test-key", 814274);
        Assert.Equal(OtpSmsStatus.InvalidInput, (await transport.SendAsync(mobile, code)).Status);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task TransportFailure_IsUnconfirmed_WithoutRetry()
    {
        var handler = new CaptureHandler(HttpStatusCode.OK, "{}", fail: true);
        using var transport = new SmsIrOtpTransport(new HttpClient(handler), "synthetic-test-key", 814274);
        Assert.Equal(OtpSmsStatus.Unconfirmed, (await transport.SendAsync("09120000000", "123456")).Status);
        Assert.Equal(1, handler.Calls);
    }

    private sealed class CaptureHandler(HttpStatusCode status, string body, bool fail = false) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public string? Url { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? Key { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (fail) throw new HttpRequestException("Synthetic failure");
            Url = request.RequestUri?.AbsoluteUri;
            Method = request.Method;
            Key = Assert.Single(request.Headers.GetValues("X-API-KEY"));
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
