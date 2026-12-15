using System.Security.Claims;
using System.Text.Encodings.Web;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Charkhoone.Api.IntegrationTests;

public sealed class CharkhooneApiFactory : WebApplicationFactory<Program>
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);

    public const string TestAuthenticationScheme = "IntegrationTest";

    public string ConnectionString { get; init; } =
        Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
        ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Postgres", ConnectionString);
        builder.UseSetting("ExternalAdapters:Payment:Mode", "DevelopmentMock");
        builder.UseSetting("ExternalAdapters:Payment:DevelopmentMock:Result", "Indeterminate");

        builder.ConfigureServices(services =>
        {
            services
                .AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthenticationScheme;
                    options.DefaultChallengeScheme = TestAuthenticationScheme;
                    options.DefaultScheme = TestAuthenticationScheme;
                })
                .AddScheme<AuthenticationSchemeOptions, IntegrationTestAuthenticationHandler>(
                    TestAuthenticationScheme,
                    _ => { });
        });
    }

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await MigrationLock.WaitAsync(cancellationToken);
        try
        {
            _ = Server;
            await using var scope = Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            await dbContext.Database.MigrateAsync(cancellationToken);
        }
        finally
        {
            MigrationLock.Release();
        }
    }

    public HttpClient CreateAuthenticatedClient(string oidcSubject)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", oidcSubject);
        return client;
    }
}

internal sealed class IntegrationTestAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-Subject", out var subjectValues))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var subject = subjectValues.ToString().Trim();
        if (string.IsNullOrWhiteSpace(subject))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new("sub", subject) };
        // Test-only identity-provider phone claims; these HTTP headers never exist
        // as an authentication source in the Production JWT bearer handler.
        if (Request.Headers.TryGetValue("X-Test-Phone", out var phone))
            claims.Add(new Claim("phone_number", phone.ToString()));
        if (Request.Headers.TryGetValue("X-Test-Phone-Verified", out var phoneVerified))
            claims.Add(new Claim("phone_number_verified", phoneVerified.ToString()));
        var identity = new ClaimsIdentity(
            claims,
            CharkhooneApiFactory.TestAuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(
            principal,
            CharkhooneApiFactory.TestAuthenticationScheme);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
