using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Api.Endpoints;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Brokerages;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;

public sealed class BrokerageProfitEmployeeCapabilitiesTests
{
    [Fact]
    public async Task GrantsAreIndependentExactRevocableAndEnforcedByDatabaseGuard()
    {
        var connection = Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated = new IsolatedQueueDatabase(connection);
        await isolated.Factory.MigrateAsync();
        await using var db = new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        var now = DateTimeOffset.UtcNow.AddMinutes(-5);
        var admin = Guid.NewGuid(); var manager = Guid.NewGuid(); var managerSubject = Guid.NewGuid();
        var employeeSubject = Guid.NewGuid(); var own = Guid.NewGuid(); var foreign = Guid.NewGuid();
        const string managerMobile = "09120000000", employeeMobile = "09120000001";
        db.Users.AddRange(new UserRow { Id = admin, OidcSubject = admin.ToString("D"), CreatedAtUtc = now },
            new UserRow { Id = manager, OidcSubject = managerSubject.ToString("D"), CreatedAtUtc = now });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({own},'Own broker',true),({foreign},'Other broker',true);
            INSERT INTO brokerage_staff ("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc") VALUES ({own},{manager},'manager',true,{now});
            """);
        var provisioning = new EfCentralAccountProvisioning(db);
        string Hash() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var managerRequest = Guid.NewGuid();
        Assert.Equal("admitted", (await provisioning.AdmitAsync(managerRequest, "brokerage-manager", own, admin, Hash(), $"manager-{managerRequest:N}", managerMobile, now, default)).Outcome);
        await provisioning.CompleteAsync(managerRequest, admin, "created", managerSubject, now, default);
        Assert.True(await provisioning.AdmitActivationAsync(managerRequest, managerSubject, admin, now, default));
        await provisioning.CompleteActivationAsync(managerRequest, admin, true, now, default);
        var managerActor = new StaffDelegationActor(manager, managerSubject.ToString("D"), managerMobile);
        var employeeRequest = Guid.NewGuid();
        Assert.Equal("admitted", (await provisioning.AdmitAsync(employeeRequest, "brokerage-staff", own, manager, Hash(), $"employee-{employeeRequest:N}", employeeMobile, now, default, "کارمند آزمون", managerActor, managerMobile)).Outcome);
        await provisioning.CompleteAsync(employeeRequest, manager, "created", employeeSubject, now, default);
        Assert.True(await provisioning.AdmitBrokerageStaffActivationAsync(own, employeeRequest, employeeSubject, managerActor, managerMobile, now, default));
        await provisioning.CompleteActivationAsync(employeeRequest, manager, true, now, default);
        Assert.True(await provisioning.PrepareBrokerageStaffMembershipAsync(own, employeeRequest, employeeSubject, managerActor, managerMobile, now, default));
        var directory = new EfBrokerageStaffDirectory(db);
        var employee = Assert.Single((await directory.ListAsync(own, manager, default))!, row => row.UserId != manager).UserId;
        Assert.Equal(BrokerageStaffOutcome.Updated, (await directory.UpdateAsync(own, manager, employee, "viewer", true, now, default, managerActor)).Outcome);

        using var host = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BrokeragePortal:Enabled", "true");
            builder.UseSetting("BrokerageStaff:Enabled", "true");
            builder.UseSetting("BrokerageStaff:EmployeePortalEnabled", "true");
            builder.UseSetting("IdentityOtp:BrokerageEmployeePhoneClaimsEnabled", "true");
            builder.UseSetting("BrokerageMonthlyProfit:Enabled", "true");
            // Agreement delegation is deliberately disabled and cannot drive financial grants.
            builder.UseSetting("BrokerageStaff:EmployeeAgreementReadEnabled", "false");
            builder.UseSetting("BrokeragePortal:AgreementReadEnabled", "false");
            builder.ConfigureServices(services => services.AddSingleton<IClaimsTransformation>(new Roles(managerSubject, employeeSubject)));
        });
        using var disabledHost = host.WithWebHostBuilder(builder => builder.UseSetting("BrokerageMonthlyProfit:Enabled", "false"));
        static HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> h, Guid subject, string mobile, string verified = "true")
        {
            var c = h.CreateClient();
            c.DefaultRequestHeaders.Add("X-Test-Subject", subject.ToString("D"));
            c.DefaultRequestHeaders.Add("X-Test-Phone", mobile);
            c.DefaultRequestHeaders.Add("X-Test-Phone-Verified", verified);
            return c;
        }
        using var managerClient = Client(host, managerSubject, managerMobile);
        using var employeeClient = Client(host, employeeSubject, employeeMobile);
        using var wrongPhone = Client(host, employeeSubject, managerMobile);
        using var unverifiedPhone = Client(host, employeeSubject, employeeMobile, "false");
        using var wrongManager = Client(host, managerSubject, employeeMobile);
        using var disabledEmployee = Client(disabledHost, employeeSubject, employeeMobile);
        string List(Guid b) => $"/api/v1/brokerages/{b:D}/staff/employee-profit-grants";
        string Access(Guid b, Guid e, string c) => $"/api/v1/brokerages/{b:D}/staff/{e:D}/profit-access/{c}";
        string Own(Guid b) => $"/api/v1/brokerages/{b:D}/employee-profit-capabilities";
        async Task Flags(bool resources, bool report, bool request)
        {
            using var response = await employeeClient.GetAsync(Own(own));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); Assert.True(response.Headers.CacheControl!.NoStore);
            using var data = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(own, data.RootElement.GetProperty("brokerageId").GetGuid());
            Assert.Equal(resources, data.RootElement.GetProperty("resourcesRead").GetBoolean());
            Assert.Equal(report, data.RootElement.GetProperty("profitsReport").GetBoolean());
            Assert.Equal(request, data.RootElement.GetProperty("profitsRequest").GetBoolean());
        }
        await Flags(false, false, false);
        Assert.Equal(HttpStatusCode.NotFound, (await disabledEmployee.GetAsync(Own(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await employeeClient.GetAsync(Own(foreign))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await wrongPhone.GetAsync(Own(own))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unverifiedPhone.GetAsync(Own(own))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employeeClient.GetAsync(List(own))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employeeClient.PutAsync(Access(own, employee, "resources.read"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await wrongManager.PutAsync(Access(own, employee, "resources.read"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await managerClient.PutAsync(Access(foreign, employee, "resources.read"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await managerClient.PutAsync(Access(own, manager, "resources.read"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await managerClient.PutAsync(Access(own, employee, "payments.execute"), null)).StatusCode);
        using(var listed = await managerClient.GetAsync(List(own)))
        {
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode); Assert.True(listed.Headers.CacheControl!.NoStore);
            Assert.Contains(employee.ToString("D"), await listed.Content.ReadAsStringAsync());
        }

        // Test actual endpoint helper's current transaction and single-role/phone
        // predicates, independently of any direct report insertion fixture.
        async Task<Guid?> Resolve(string capability, string phone, bool txRequired)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var ownDb = scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var identity = scope.ServiceProvider.GetRequiredService<IUserIdentityLookup>();
            var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] {
                new Claim("sub", employeeSubject.ToString("D")), new Claim("charkhoone_roles", "brokerage-staff"),
                new Claim("phone_number", phone), new Claim("phone_number_verified", "true")}, "test"));
            if (!txRequired)
                return await BrokerageProfitEmployeeCapabilities.ResolveAsync(configuration, ownDb, own, principal, identity, capability, default);
            await using var tx = await ownDb.Database.BeginTransactionAsync();
            var result = await BrokerageProfitEmployeeCapabilities.ResolveAsync(configuration, ownDb, own, principal, identity, capability, default);
            await tx.CommitAsync();
            return result;
        }
        async Task<int> Report(Guid reportId, int month, Guid actor) => await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_monthly_profit_reports ("Id","BrokerageId","PersianYear","PersianMonth","ProfitRial","ReportedRatePercent",
                "BankInRial","SettlementInRial","RecordedReturnRial","ResourceEvidenceCount","ResourceFingerprint","PeriodEndUtc","ReportedBy","ReportedAtUtc")
            VALUES ({reportId},{own},1405,{month},1000,1.0,100000,0,0,1,{new string('a',64)},{now.AddDays(-40)},{actor},{now})
            """);
        async Task<int> Request(Guid id, Guid reportId, Guid actor) => await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_monthly_profit_payment_requests ("Id","BrokerageId","ReportId","RequestedBy","RequestedAtUtc")
            VALUES ({id},{own},{reportId},{actor},{now.AddSeconds(1)})
            """);

        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PutAsync(Access(own, employee, "resources.read"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PutAsync(Access(own, employee, "resources.read"), null)).StatusCode);
        await Flags(true, false, false);
        Assert.Equal(employee, await Resolve("resources.read", employeeMobile, true));
        Assert.Null(await Resolve("resources.read", employeeMobile, false));
        Assert.Null(await Resolve("resources.read", managerMobile, true));
        Assert.Null(await Resolve("profits.report", employeeMobile, true));
        Assert.Null(await Resolve("payments.execute", employeeMobile, true));
        var report = Guid.NewGuid();
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => Report(report, 1, employee))).SqlState);

        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PutAsync(Access(own, employee, "profits.report"), null)).StatusCode);
        await Flags(true, true, false);
        // Synthetic SQL fixture proves the trigger's actor relation only; this
        // is not an API report, provider result, receipt or journal entry.
        Assert.Equal(1, await Report(report, 1, employee));
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => Request(Guid.NewGuid(), report, employee))).SqlState);
        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PutAsync(Access(own, employee, "profits.request"), null)).StatusCode);
        await Flags(true, true, true);
        var request = Guid.NewGuid(); Assert.Equal(1, await Request(request, report, employee));
        Assert.Equal(0, await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM approved_payment_execution_claims WHERE "InstructionId"={request}""").SingleAsync());
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_monthly_profit_reports SET "ProfitRial"=2000 WHERE "Id"={report}"""))).SqlState);

        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PostAsync(Access(own, employee, "profits.report")+"/revoke", null)).StatusCode);
        await Flags(true, false, true);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => Report(Guid.NewGuid(), 2, employee))).SqlState);
        Assert.Equal(BrokerageStaffOutcome.Updated, (await directory.UpdateAsync(own, manager, employee, "operations", true, now.AddSeconds(2), default, managerActor)).Outcome);
        await Flags(false, false, false);
        var secondReport = Guid.NewGuid(); Assert.Equal(1, await Report(secondReport, 2, manager));
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => Request(Guid.NewGuid(), secondReport, employee))).SqlState);
        Assert.Equal(HttpStatusCode.NoContent, (await managerClient.PutAsync(Access(own, employee, "profits.request"), null)).StatusCode);
        await Flags(false, false, true);
        Assert.Equal(1, await Request(Guid.NewGuid(), secondReport, employee));

        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM brokerage_employee_profit_grants WHERE "BrokerageId"={own}"""))).SqlState);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_employee_profit_grants SET "Capability"='profits.report' WHERE "BrokerageId"={own} AND "RevokedAtUtc" IS NULL AND "Capability"='profits.request'"""))).SqlState);
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_staff SET "IsActive"=false WHERE "BrokerageId"={own} AND "UserId"={manager}""");
        await Flags(false, false, false);
        Assert.Equal(HttpStatusCode.NotFound, (await managerClient.PutAsync(Access(own, employee, "profits.request"), null)).StatusCode);
        Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => Report(Guid.NewGuid(), 3, employee))).SqlState);
    }

    private sealed class Roles(Guid manager, Guid employee) : IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p)
        {
            var subject = p.FindFirstValue("sub");
            if (p.Identity is ClaimsIdentity identity && !p.HasClaim(x => x.Type == "charkhoone_roles"))
            {
                if (subject == manager.ToString("D")) identity.AddClaim(new Claim("charkhoone_roles", "brokerage-staff-manager"));
                else if (subject == employee.ToString("D")) identity.AddClaim(new Claim("charkhoone_roles", "brokerage-staff"));
            }
            return Task.FromResult(p);
        }
    }
}
