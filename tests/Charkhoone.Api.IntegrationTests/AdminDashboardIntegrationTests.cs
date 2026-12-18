using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class AdminDashboardIntegrationTests
{
    [Fact]
    public async Task Dashboard_RequiresBothPolicies_AndReturnsEmptyThenPersistedCounts()
    {
        const string admin = "dashboard-admin";
        const string pilotOnly = "dashboard-pilot-only";
        var now = DateTimeOffset.Parse("2026-12-18T01:00:00Z");
        await using var isolated = new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        using var enabled = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PilotOperations:Enabled", "true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0", admin);
            builder.UseSetting("PilotOperations:AllowedSubjects:1", pilotOnly);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(new FixedClock(now));
                services.AddTransient<IClaimsTransformation, DashboardRoles>();
            });
        });

        const string path = "/api/v1/pilot/dashboard";
        using (var anonymous = enabled.CreateClient())
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        foreach (var subject in new[] { pilotOnly, "dashboard-admin-not-allowlisted" })
        {
            using var denied = enabled.CreateClient();
            denied.DefaultRequestHeaders.Add("X-Test-Subject", subject);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(path)).StatusCode);
        }

        using var client = enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", admin);
        using (var empty = await ReadAsync(client, path))
        {
            var root = empty.RootElement;
            foreach (var field in new[] { "openCases", "todayTransactions", "openReconciliation",
                "pendingPartnerReturns", "completedToday", "expiringContracts" })
                Assert.Equal(0, root.GetProperty(field).GetInt32());
            Assert.Equal(0m, decimal.Parse(root.GetProperty("pendingPartnerRial").GetString()!,
                System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(JsonValueKind.Null, root.GetProperty("registeredCustomers").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("unconfirmedOtpSends").ValueKind);
            Assert.Empty(root.GetProperty("activities").EnumerateArray());
        }

        var auditId = Guid.NewGuid();
        await using (var scope = isolated.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var user = new UserRow { Id = Guid.NewGuid(), OidcSubject = "dashboard-test-user", CreatedAtUtc = now };
            db.Users.Add(user);
            db.CreditApplications.AddRange(
                new CreditApplicationRow { Id = Guid.NewGuid(), ApplicantUserId = user.Id,
                    Status = CreditApplicationStatus.IdentityPending, CreatedAtUtc = now, UpdatedAtUtc = now },
                new CreditApplicationRow { Id = Guid.NewGuid(), ApplicantUserId = user.Id,
                    Status = CreditApplicationStatus.Rejected, CreatedAtUtc = now, UpdatedAtUtc = now });
            // Tehran day began at 20:30 UTC on previous UTC date.
            db.ExternalTransactions.AddRange(
                Payment(now.AddHours(-2), ExternalTransactionStatus.Pending),
                Payment(now.AddHours(-3), ExternalTransactionStatus.Succeeded),
                Payment(now.AddHours(-6), ExternalTransactionStatus.Succeeded));
            db.AuditEvents.Add(new AuditEventRow { Id = auditId, AggregateId = user.Id,
                AggregateType = "User", ActorId = "test", Action = "Created", Reason = "not exposed",
                OccurredAtUtc = now });
            await db.SaveChangesAsync();
        }
        using var populated = await ReadAsync(client, path);
        var actual = populated.RootElement;
        Assert.Equal(1, actual.GetProperty("openCases").GetInt32());
        Assert.Equal(2, actual.GetProperty("todayTransactions").GetInt32());
        Assert.Equal(1, actual.GetProperty("pendingPartnerReturns").GetInt32());
        Assert.Equal(100.25m, decimal.Parse(actual.GetProperty("pendingPartnerRial").GetString()!,
            System.Globalization.CultureInfo.InvariantCulture));
        var activity = Assert.Single(actual.GetProperty("activities").EnumerateArray());
        Assert.Equal(auditId, activity.GetProperty("id").GetGuid());
        Assert.False(activity.TryGetProperty("reason", out _));
        Assert.False(activity.TryGetProperty("actorId", out _));
    }

    private static ExternalTransactionRow Payment(DateTimeOffset date, ExternalTransactionStatus status)
    {
        var id = Guid.NewGuid();
        return new ExternalTransactionRow { Id = id, AggregateId = Guid.NewGuid(),
            AggregateType = "NormalSettlement", OperationType = "normal_settlement_bank_principal_return",
            Provider = "test", Status = status, AmountRial = 100.25m, Currency = "IRR",
            IdempotencyKey = $"dashboard-{id:D}", CreatedAtUtc = date, UpdatedAtUtc = date };
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class DashboardRoles : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity is ClaimsIdentity identity &&
                principal.FindFirstValue("sub")?.StartsWith("dashboard-admin", StringComparison.Ordinal) == true &&
                !principal.HasClaim(c => c.Type == "realm_access"))
                identity.AddClaim(new Claim("realm_access", """{"roles":["platform-admin"]}"""));
            return Task.FromResult(principal);
        }
    }
}
