using Charkhoone.Api.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BrokerageRoleEvidenceTests
{
    [Fact]
    public async Task OptInUsesExactlyScopedEvidenceAndNeverFallsBackToAdminApi()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityOtp:BrokerageRoleEvidenceEnabled"] = "true"
        }).Build();
        var subject = Guid.NewGuid().ToString("D");
        var evidence = new Evidence(subject);
        var client = new KeycloakAdminUsersClient(new DeniedHttpFactory(), cfg, new Env(), evidence);
        Assert.Equal(KeycloakBrokerageManagerRoleState.Assigned,
            await client.ReadBrokerageManagerRoleStateAsync(subject, default));
        Assert.Equal(1, evidence.Calls);
        Assert.Equal(KeycloakBrokerageManagerRoleState.Unavailable,
            await client.ReadBrokerageManagerRoleStateAsync("malformed", default));
        Assert.Equal(1, evidence.Calls);
        evidence.State = KeycloakBrokerageManagerRoleState.Unavailable;
        Assert.Equal(KeycloakBrokerageManagerRoleState.Unavailable,
            await client.ReadBrokerageManagerRoleStateAsync(subject, default));
        var noEvidence = new KeycloakAdminUsersClient(new DeniedHttpFactory(), cfg, new Env());
        Assert.Equal(KeycloakBrokerageManagerRoleState.Unavailable,
            await noEvidence.ReadBrokerageManagerRoleStateAsync(subject, default));
    }

    private sealed class Evidence(string expected) : IBrokerageManagerRoleEvidence
    {
        public int Calls { get; private set; }
        public KeycloakBrokerageManagerRoleState State { get; set; } = KeycloakBrokerageManagerRoleState.Assigned;
        public Task<KeycloakBrokerageManagerRoleState> ReadAsync(string subject, CancellationToken ct)
        {
            Assert.Equal(expected, subject);
            Calls++;
            return Task.FromResult(State);
        }
    }

    private sealed class DeniedHttpFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("Admin REST fallback forbidden");
    }

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Brokerage role evidence";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
