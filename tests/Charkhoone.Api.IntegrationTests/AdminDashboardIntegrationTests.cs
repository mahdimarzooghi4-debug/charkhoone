using System.Net.Http.Json;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Payments;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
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

    [Fact]
    public async Task ManualEvidence_IsPendingRepeatSafe_AndDoesNotMutateFinancialRecords()
    {
        const string admin = "dashboard-admin-evidence";
        var now = DateTimeOffset.Parse("2026-12-18T01:00:00Z");
        await using var isolated = new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        var bank = Guid.NewGuid();
        var application = Guid.NewGuid();
        await using (var scope = isolated.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var customer = new UserRow {Id = Guid.NewGuid(), OidcSubject = "evidence-test-customer", CreatedAtUtc = now};
            db.Users.Add(customer);
            db.CreditApplications.Add(new CreditApplicationRow {Id = application, ApplicantUserId = customer.Id,
                Status = CreditApplicationStatus.IdentityPending, CreatedAtUtc = now, UpdatedAtUtc = now});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({bank},'manual-evidence-bank','Fixture bank')""");
        }
        using var enabled = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PilotOperations:Enabled", "true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0", admin);
            builder.UseSetting("PilotOperations:AllowedSubjects:1", "pilot-evidence-only");
            builder.UseSetting("ManualPaymentEvidence:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(new FixedClock(now));
                services.AddTransient<IClaimsTransformation, DashboardRoles>();
            });
        });
        using var client = enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", admin);
        using var other = enabled.CreateClient();
        other.DefaultRequestHeaders.Add("X-Test-Subject", "pilot-evidence-only");
        const string path = "/api/v1/pilot/manual-payments";
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(path)).StatusCode);

        var id = Guid.NewGuid();
        var receipt = Convert.ToBase64String("%PDF-1.4\n%%EOF"u8);
        var payload = new { id, paymentType = "tenant", targetKind = "case", targetId = application,
            issuerBankId = bank, bankReference = "TRACE-01", amountRial = "9000000000000000.25",
            paidAtLocal = "2026-12-18T03:30", method = "transfer", reason = "receipt for reconciliation", receiptBase64 = receipt };
        async Task<HttpResponseMessage> Submit(object body)
        {
            var json = JsonSerializer.Serialize(body);
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            content.Headers.ContentLength = System.Text.Encoding.UTF8.GetByteCount(json);
            return await client.PostAsync(path, content);
        }
        using (var invalid = await Submit(new { payload.id, payload.paymentType, payload.targetKind, payload.targetId,
            payload.issuerBankId, payload.bankReference, payload.amountRial, payload.paidAtLocal, payload.method, payload.reason,
            payload.receiptBase64, status = "Succeeded" }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var first = await Submit(payload))
        {
            Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
            using var json = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
            Assert.Equal("PendingReconciliation", json.RootElement.GetProperty("status").GetString());
        }
        using (var replay = await Submit(payload))
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using (var duplicate = await Submit(new { id = Guid.NewGuid(), payload.paymentType, payload.targetKind,
            payload.targetId, payload.issuerBankId, payload.bankReference, payload.amountRial, payload.paidAtLocal,
            payload.method, payload.reason, payload.receiptBase64 }))
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var list = await ReadAsync(client, path);
        var row = Assert.Single(list.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(id, row.GetProperty("id").GetGuid());
        Assert.Equal("PendingReconciliation", row.GetProperty("status").GetString());
        Assert.Equal(9000000000000000.25m, decimal.Parse(row.GetProperty("amountRial").GetString()!,
            System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(row.TryGetProperty("receipt", out _));
        using var storedReceipt = await ReadAsync(client, path + "/" + id + "/receipt");
        Assert.Equal(receipt, storedReceipt.RootElement.GetProperty("contentBase64").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(path + "/" + id + "/receipt")).StatusCode);

        using var dashboard = await ReadAsync(client, "/api/v1/pilot/dashboard");
        Assert.Equal(1, dashboard.RootElement.GetProperty("manualToday").GetInt32());
        Assert.Equal(0, dashboard.RootElement.GetProperty("todayTransactions").GetInt32());
        await using var finalScope = isolated.Factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        Assert.Equal(0, await finalDb.PaymentInstructions.CountAsync());
        Assert.Equal(0, await finalDb.ExternalTransactions.CountAsync());
        Assert.Equal(0, await finalDb.JournalEntries.CountAsync());
        Assert.Equal(1, await finalDb.AuditEvents.CountAsync(x => x.AggregateType == "ManualPaymentEvidence" && x.AggregateId == id));
    }

    [Fact]
    public async Task AdminSettlementQueue_ReadsIndependentPersistedLegs_AndRequiresBothPolicies()
    {
        const string admin = "dashboard-admin-settlement";
        const string pilotOnly = "settlement-pilot-only";
        var now = DateTimeOffset.Parse("2026-12-18T01:00:00Z");
        await using var isolated = new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        var normalId = Guid.NewGuid();
        var cancelledId = Guid.NewGuid();
        await using (var scope = isolated.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var tenant = Guid.NewGuid();
            var owner = Guid.NewGuid();
            var normalContract = Guid.NewGuid();
            var cancelledContract = Guid.NewGuid();
            db.Users.AddRange(new UserRow {Id=tenant, OidcSubject="settlement-test-tenant", CreatedAtUtc=now},
                new UserRow {Id=owner, OidcSubject="settlement-test-owner", CreatedAtUtc=now});
            db.LeaseContracts.AddRange(
                new LeaseContractRow {Id=normalContract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),
                    Status=Charkhoone.Domain.Contracts.LeaseContractStatus.SettlementPending,CreatedAtUtc=now,UpdatedAtUtc=now},
                new LeaseContractRow {Id=cancelledContract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),
                    Status=Charkhoone.Domain.Contracts.LeaseContractStatus.Cancelled,CreatedAtUtc=now,UpdatedAtUtc=now});
            db.NormalSettlements.Add(new NormalSettlementRow {Id=normalId,ContractId=normalContract,TenantUserId=tenant,
                BankId="fixture-bank",FundReference="fixture-fund",BankPrincipalAmountRial=9000000000000000.25m,
                BankPrincipalStatus=NormalSettlementTransferStatus.Unknown,TenantResidualAmountRial=0m,
                TenantResidualStatus=NormalSettlementTransferStatus.NotRequired,CreatedAtUtc=now,UpdatedAtUtc=now});
            db.CancellationSettlements.Add(new CancellationSettlementRow {Id=cancelledId,ContractId=cancelledContract,
                OwnerUserId=owner,AmountRial=250m,Status=CancellationSettlementStatus.Completed,
                CreatedAtUtc=now,UpdatedAtUtc=now,CompletedAtUtc=now});
            await db.SaveChangesAsync();
        }
        using var enabled = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PilotOperations:Enabled","true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0",admin);
            builder.UseSetting("PilotOperations:AllowedSubjects:1",pilotOnly);
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,DashboardRoles>());
        });
        using var client = enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",admin);
        const string path = "/api/v1/pilot/settlements";
        using var denied = enabled.CreateClient();
        denied.DefaultRequestHeaders.Add("X-Test-Subject",pilotOnly);
        Assert.Equal(HttpStatusCode.Forbidden,(await denied.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(path+"?kind=unsupported")).StatusCode);
        using var normal = await ReadAsync(client,path+"?kind=normal");
        var first = Assert.Single(normal.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(normalId,first.GetProperty("id").GetGuid());
        Assert.Equal("Unknown",first.GetProperty("bankStatus").GetString());
        Assert.Equal("9000000000000000.25",first.GetProperty("bankAmountRial").GetString());
        Assert.Equal("NotRequired",first.GetProperty("tenantStatus").GetString());
        Assert.False(normal.RootElement.GetProperty("hasMore").GetBoolean());
        using var cancellation = await ReadAsync(client,path+"?kind=cancellation");
        var second = Assert.Single(cancellation.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(cancelledId,second.GetProperty("id").GetGuid());
        Assert.Equal("Completed",second.GetProperty("ownerStatus").GetString());
        Assert.Equal(JsonValueKind.Null,second.GetProperty("bankStatus").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden,(await denied.GetAsync(path+"/export?kind=normal")).StatusCode);
        using(var export=await ReadAsync(client,path+"/export?kind=cancellation")){
            var row=Assert.Single(export.RootElement.GetProperty("rows").EnumerateArray());
            Assert.StartsWith("••••",row[0].GetString()!);Assert.Equal("",row[1].GetString());Assert.Equal("",row[2].GetString());Assert.Equal("250",row[4].GetString());
        }
        using(var export=await ReadAsync(client,path+"/export?kind=normal")){
            var row=Assert.Single(export.RootElement.GetProperty("rows").EnumerateArray());
            Assert.Equal("9000000000000000.25",row[1].GetString());Assert.Equal("Unknown",row[2].GetString());
        }
        await using var check = isolated.Factory.Services.CreateAsyncScope();
        var finalDb = check.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        Assert.Equal(0,await finalDb.ExternalTransactions.CountAsync());
        Assert.Equal(0,await finalDb.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task Settings_ChecksRealReadiness_CalculatesAndReadsPlans_WithoutMutations()
    {
        const string admin = "dashboard-admin-settings";
        const string pilotOnly = "dashboard-settings-pilot-only";
        await using var isolated = new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        using var enabled = isolated.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PilotOperations:Enabled", "true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0", admin);
            builder.UseSetting("PilotOperations:AllowedSubjects:1", pilotOnly);
            builder.UseSetting("RabbitMq:Enabled", "false");
            builder.ConfigureServices(services => services.AddTransient<IClaimsTransformation, DashboardRoles>());
        });
        const string root = "/api/v1/pilot/settings/";
        using var anonymous = enabled.CreateClient();
        using var denied = enabled.CreateClient();
        denied.DefaultRequestHeaders.Add("X-Test-Subject", pilotOnly);
        using var client = enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", admin);
        foreach (var route in new[] {"health", "calculator?cashDepositRial=1&monthlyRentRial=1", "financial-products"})
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(root + route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(root + route)).StatusCode);
        }
        using (var health = await ReadAsync(client, root + "health"))
        {
            Assert.Equal("Healthy",health.RootElement.GetProperty("postgres").GetString());
            Assert.Equal("Disabled",health.RootElement.GetProperty("rabbitmq").GetString());
            Assert.True(health.RootElement.TryGetProperty("checkedAtUtc",out _));
            Assert.False(health.RootElement.TryGetProperty("entries",out _));
        }
        using (var result = await ReadAsync(client, root+"calculator?cashDepositRial=4000000000&monthlyRentRial=80000000"))
        {
            Assert.Equal("6666666666",result.RootElement.GetProperty("fullDepositRial").GetString());
            Assert.Equal("0.03",result.RootElement.GetProperty("conversionRatio").GetString());
        }
        foreach (var amount in new[] {"-1","1.5","1000000000000001","oops"})
            Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(root+"calculator?cashDepositRial="+amount+"&monthlyRentRial=1")).StatusCode);
        using (var empty = await ReadAsync(client,root+"financial-products"))
            Assert.Empty(empty.RootElement.GetProperty("items").EnumerateArray());
        await using var scope = isolated.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=Guid.NewGuid(),PlanId=Guid.NewGuid(),Version="v1",
            BankId="fixture-provider",Title="Actual plan",InterestTerms="not exposed",Scope=BankLoanPlanScope.Public,
            Status=BankLoanPlanStatus.Draft,TermMonths=12,CreatedAtUtc=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync();
        using (var plans = await ReadAsync(client,root+"financial-products"))
        {
            var plan = Assert.Single(plans.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("Actual plan",plan.GetProperty("title").GetString());
            Assert.Equal("Draft",plan.GetProperty("status").GetString());
            Assert.False(plan.TryGetProperty("bankId",out _));
            Assert.False(plan.TryGetProperty("interestTerms",out _));
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(root+"financial-products?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,(await client.PostAsync(root+"health",null)).StatusCode);
        Assert.Equal(0, await db.ExternalTransactions.CountAsync());
        Assert.Equal(0, await db.AuditEvents.CountAsync());
    }


    [Fact]
    public async Task AdminCatalog_UsesPersistedDrafts_RejectsStaleEditsAndUnmappedLenders()
    {
        const string admin="dashboard-admin-catalog";
        await using var isolated=new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        var bank=Guid.NewGuid();
        var unlinked=Guid.NewGuid();
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            db.Users.Add(new UserRow {Id=Guid.NewGuid(),OidcSubject=admin,CreatedAtUtc=DateTimeOffset.UtcNow});
            db.BankLoanPlanVersions.Add(new BankLoanPlanVersionRow {Id=Guid.NewGuid(),PlanId=Guid.NewGuid(),Version="existing",
                BankId="known-lender",Title="Existing",InterestTerms="Existing terms",Scope=BankLoanPlanScope.Public,
                Status=BankLoanPlanStatus.Published,TermMonths=12,CreatedAtUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
                ({bank},'known-lender','Known lender'),({unlinked},'central-directory:unlinked','Unlinked lender')
                """);
        }
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("PilotOperations:Enabled","true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0",admin);
            builder.UseSetting("AdminCatalog:Enabled","true");
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,DashboardRoles>());
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",admin);
        using var anonymous=enabled.CreateClient();
        const string root="/api/v1/pilot/settings/";
        var id=Guid.NewGuid();
        var member=new {id,revision=0,name="Actual catalog plan",uses=2,capRial="9007199254740993",feeRial="150000"};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PostAsJsonAsync(root+"membership-plans/save",member)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"membership-plans/save",member)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(root+"membership-plans/save",member)).StatusCode);
        var status=new {id,revision=1,status="Published"};
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"membership-plans/status",status)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(root+"membership-plans/save",new {id,revision=2,name="Changed",uses=1,capRial="1",feeRial="0"})).StatusCode);
        using(var listed=await ReadAsync(client,root+"membership-plans"))
        {
            var plan=Assert.Single(listed.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("Published",plan.GetProperty("status").GetString());
            Assert.Equal("9007199254740993",plan.GetProperty("capRial").GetString());
        }
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(root+"membership-plans/status",new {id,revision=2,status="Deleted"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"membership-plans/status",new {id,revision=2,status="Suspended"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"membership-plans/status",new {id,revision=3,status="Published"})).StatusCode);
        var draftId=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"membership-plans/save",new {id=draftId,revision=0,name="Unused draft",uses=1,capRial="1",feeRial="0"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"membership-plans/status",new {id=draftId,revision=1,status="Deleted"})).StatusCode);
        using(var listed=await ReadAsync(client,root+"membership-plans"))
            Assert.Equal(id,Assert.Single(listed.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        var fid=Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(root+"financial-products/draft",new {id=fid,bankDirectoryId=unlinked,title="Unlinked",interestTerms="Terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"financial-products/draft",new {id=fid,bankDirectoryId=bank,title="New",interestTerms="Old terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PutAsJsonAsync(root+"financial-products/draft/"+fid,new {title="New",interestTerms="Updated terms",expectedTitle="New",expectedTerms="Old terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(root+"financial-products/publish",new {id=fid,approvalReference="REF",expectedTitle="New",expectedTerms="Old terms"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"financial-products/publish",new {id=fid,approvalReference="REF",expectedTitle="New",expectedTerms="Updated terms"})).StatusCode);
        await using var final=isolated.Factory.Services.CreateAsyncScope();
        var finalDb=final.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        Assert.Equal(BankLoanPlanStatus.Published,(await finalDb.BankLoanPlanVersions.SingleAsync(x=>x.Id==fid)).Status);
        Assert.Equal(0,await finalDb.ExternalTransactions.CountAsync());
        Assert.Equal(0,await finalDb.JournalEntries.CountAsync());
    }


    [Fact]
    public async Task RuntimeSettings_PersistAndEnforceIntake_WebsiteDraftRequiresPublish()
    {
        const string admin="dashboard-admin-runtime";
        await using var isolated=new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            db.Users.Add(new UserRow {Id=Guid.NewGuid(),OidcSubject=admin,CreatedAtUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
        }
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("PilotOperations:Enabled","true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0",admin);
            builder.UseSetting("PlatformSettings:Enabled","true");
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,DashboardRoles>());
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",admin);
        using var anonymous=enabled.CreateClient();
        const string root="/api/v1/pilot/settings/";
        var calculator=new {revision=1,value=new {minDepositRial=100m,maxDepositRial=1000m,minRentRial=10m,maxRentRial=100m,conversionRatio=0.05m}};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PutAsJsonAsync(root+"calculator-policy",calculator)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PutAsJsonAsync(root+"calculator-policy",calculator)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync(root+"calculator-policy",calculator)).StatusCode);
        using(var calculation=await ReadAsync(client,root+"calculator?cashDepositRial=100&monthlyRentRial=10"))
            Assert.Equal("300",calculation.RootElement.GetProperty("fullDepositRial").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(root+"calculator?cashDepositRial=99&monthlyRentRial=10")).StatusCode);
        using(var response=await anonymous.GetAsync("/api/v1/public/calculator-policy"))
        {
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore == true);
            using var policy=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(2,policy.RootElement.GetProperty("revision").GetInt32());
            Assert.Equal(0.05m,policy.RootElement.GetProperty("value").GetProperty("conversionRatio").GetDecimal());
        }
        using(var calculation=await ReadAsync(anonymous,"/api/v1/public/calculator?cashDepositRial=100&monthlyRentRial=10"))
            Assert.Equal("300",calculation.RootElement.GetProperty("fullDepositRial").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await anonymous.GetAsync("/api/v1/public/calculator?cashDepositRial=99&monthlyRentRial=10")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await anonymous.GetAsync("/api/v1/public/calculator?cashDepositRial=100&monthlyRentRial=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await anonymous.GetAsync("/api/v1/public/calculator?cashDepositRial=100.5&monthlyRentRial=10")).StatusCode);
        const string estimate="/api/v1/public/calculator/financing?cashDepositRial=100&monthlyRentRial=10&creditSubGrade=C3&annualInterestPercent=23";
        using(var response=await anonymous.GetAsync(estimate))
        {
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore == true);
            using var result=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());var x=result.RootElement;
            Assert.True(x.GetProperty("estimateOnly").GetBoolean());
            Assert.Equal("300",x.GetProperty("fullDepositRial").GetString());Assert.Equal("120",x.GetProperty("estimatedLoanRial").GetString());
            Assert.Equal("180",x.GetProperty("tenantContributionRial").GetString());Assert.Equal("2",x.GetProperty("monthlyInterestRial").GetString());
            Assert.Equal("15",x.GetProperty("ownerNetRial").GetString());Assert.Equal("0.05",x.GetProperty("conversionRatio").GetString());
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await anonymous.GetAsync(estimate.Replace("C3","ZZ"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await anonymous.GetAsync(estimate.Replace("Percent=23","Percent=101"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await anonymous.GetAsync(estimate.Replace("Rial=100&","Rial=99&"))).StatusCode);
        using(var disabledFactory=isolated.Factory.WithWebHostBuilder(builder=>builder.UseSetting("PlatformSettings:Enabled","false")))
        using(var disabled=disabledFactory.CreateClient())
            Assert.Equal(HttpStatusCode.NotFound,(await disabled.GetAsync("/api/v1/public/calculator-policy")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(root+"revenue")).StatusCode);
        using(var revenue=await ReadAsync(client,root+"revenue"))
            Assert.False(revenue.RootElement.GetProperty("classifiedAccountsExist").GetBoolean());
        var general=new {revision=1,value=new {name="New platform",supportEmail="support@example.org",supportPhone="+982112345678",
            acceptNewCases=false,acceptNewRegistration=true,maintenance=false,maintenanceMessage=""}};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PutAsJsonAsync(root+"general",general)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PutAsJsonAsync(root+"general",general)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync(root+"general",general)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await client.PostAsync("/api/v1/credit-applications",null)).StatusCode);
        var website=new {revision=1,value=new {heroTitle="Updated hero",heroBody="Updated body",audienceTitle="Audience",
            processTitle="Process",benefitsTitle="Benefits",ctaTitle="CTA",address="Address"}};
        Assert.Equal(HttpStatusCode.NoContent,(await client.PutAsJsonAsync(root+"website",website)).StatusCode);
        using(var old=await ReadAsync(anonymous,"/api/v1/public/platform"))
        {
            Assert.Equal("New platform",old.RootElement.GetProperty("name").GetString());
            Assert.NotEqual("Updated hero",old.RootElement.GetProperty("website").GetProperty("heroTitle").GetString());
        }
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(root+"website/publish",new {draftRevision=1,liveRevision=1})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(root+"website/publish",new {draftRevision=2,liveRevision=1})).StatusCode);
        using var published=await ReadAsync(anonymous,"/api/v1/public/platform");
        Assert.Equal("Updated hero",published.RootElement.GetProperty("website").GetProperty("heroTitle").GetString());
        await using var final=isolated.Factory.Services.CreateAsyncScope();
        var finalDb=final.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
        Assert.Equal(0,await finalDb.CreditApplications.CountAsync());
        Assert.Equal(0,await finalDb.ExternalTransactions.CountAsync());
    }

    [Fact]
    public async Task RevenueReport_IncludesFourExplicitRevenueSources_ExcludesPrincipal_AndPreservesReversals()
    {
        const string admin="dashboard-admin-revenue";
        await using var isolated=new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("PilotOperations:Enabled","true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0",admin);
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,DashboardRoles>());
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",admin);
        const string path="/api/v1/pilot/settings/revenue";
        var codes=new[]{"platform-revenue-membership","platform-revenue-owner-fee","platform-revenue-bank-fee","platform-revenue-brokerage-share","test-frozen-principal","test-cash"};
        var now=DateTimeOffset.UtcNow;
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var accounts=codes.Select(code=>new LedgerAccountRow {Id=Guid.NewGuid(),Code=code,Name=code,CreatedAtUtc=now}).ToArray();
            db.LedgerAccounts.AddRange(accounts);
            await db.SaveChangesAsync();
            var journal=new JournalEntryRow {Id=Guid.NewGuid(),ReferenceId=Guid.NewGuid(),ReferenceType="Test",IdempotencyKey="test-revenue:"+Guid.NewGuid(),Description="Test balanced receipt",OccurredAtUtc=now,PostedAtUtc=now};
            db.JournalEntries.Add(journal);
            decimal[] credits=[100m,200m,300m,400m,10000m];
            for(var i=0;i<credits.Length;i++)
                db.JournalLines.Add(new JournalLineRow {Id=Guid.NewGuid(),JournalEntryId=journal.Id,LedgerAccountId=accounts[i].Id,CreditRial=credits[i]});
            db.JournalLines.Add(new JournalLineRow {Id=Guid.NewGuid(),JournalEntryId=journal.Id,LedgerAccountId=accounts[5].Id,DebitRial=credits.Sum()});
            await db.SaveChangesAsync();
            var correction=new JournalEntryRow {Id=Guid.NewGuid(),ReferenceId=journal.ReferenceId,ReferenceType="Test",IdempotencyKey="test-correction:"+Guid.NewGuid(),Description="Test adjustment",OccurredAtUtc=now,PostedAtUtc=now};
            db.JournalEntries.Add(correction);
            db.JournalLines.AddRange(
                new JournalLineRow {Id=Guid.NewGuid(),JournalEntryId=correction.Id,LedgerAccountId=accounts[2].Id,DebitRial=50m},
                new JournalLineRow {Id=Guid.NewGuid(),JournalEntryId=correction.Id,LedgerAccountId=accounts[5].Id,CreditRial=50m});
            await db.SaveChangesAsync();
        }
        using var report=await ReadAsync(client,path);
        var root=report.RootElement;
        Assert.True(root.GetProperty("allSourcesConfigured").GetBoolean());
        Assert.Equal("100",root.GetProperty("membershipRial").GetString());
        Assert.Equal("200",root.GetProperty("ownerFeeRial").GetString());
        Assert.Equal("250",root.GetProperty("bankFeeRial").GetString());
        Assert.Equal("400",root.GetProperty("brokerageShareRial").GetString());
        Assert.Equal("950",root.GetProperty("totalRial").GetString());
        Assert.Equal(5,root.GetProperty("items").GetArrayLength());
        Assert.Equal(4,root.GetProperty("sources").GetArrayLength());
        using var filtered=await ReadAsync(client,path+"?source=platform-revenue-bank-fee");
        Assert.Equal(2,filtered.RootElement.GetProperty("items").GetArrayLength());
        Assert.All(filtered.RootElement.GetProperty("items").EnumerateArray(),item=>Assert.Equal("platform-revenue-bank-fee",item.GetProperty("code").GetString()));
        Assert.Equal("950",filtered.RootElement.GetProperty("totalRial").GetString());
        Assert.Contains(filtered.RootElement.GetProperty("items").EnumerateArray(),item=>item.GetProperty("amountRial").GetString()=="-50");
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(path+"?source=test-frozen-principal")).StatusCode);
        using(var export=await ReadAsync(client,path+"/export?source=platform-revenue-bank-fee")){
            var rows=export.RootElement.GetProperty("rows").EnumerateArray().ToArray();Assert.Equal(2,rows.Length);
            Assert.All(rows,row=>Assert.Equal("platform-revenue-bank-fee",row[0].GetString()));
            Assert.Contains(rows,row=>row[3].GetString()=="-50");
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(path+"/export?source=test-frozen-principal")).StatusCode);
    }

    [Fact]
    public async Task PartnerRevenueAgreements_SeparateRatesByPartnerAndContract()
    {
        const string admin="dashboard-admin-agreements";
        await using var isolated=new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        var bank=Guid.NewGuid();
        var broker=Guid.NewGuid();
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            db.Users.Add(new UserRow {Id=Guid.NewGuid(),OidcSubject=admin,CreatedAtUtc=DateTimeOffset.UtcNow});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({bank},'test-agreement-bank','Test bank')""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO brokerage_partners ("Id","Name") VALUES ({broker},'Test brokerage')""");
        }
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("PilotOperations:Enabled","true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0",admin);
            builder.UseSetting("AdminCatalog:Enabled","true");
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,DashboardRoles>());
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",admin);
        using var anonymous=enabled.CreateClient();
        var bankPath=$"/api/v1/pilot/settings/revenue-agreements/banks/{bank}";
        var brokerPath=$"/api/v1/pilot/settings/revenue-agreements/brokerages/{broker}";
        object Agreement(string reference,string rate)=>new {id=Guid.NewGuid(),contractReference=reference,ratePercent=rate,startsOn="2026-12-18",endsOn="2027-12-18"};
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PostAsJsonAsync(bankPath,Agreement("A","2"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(bankPath,Agreement("A","2"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(bankPath,Agreement("B","3"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(brokerPath,Agreement("A","2.5"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(bankPath,Agreement("A","4"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(brokerPath,Agreement("C","101"))).StatusCode);
        using var bankData=await ReadAsync(client,bankPath);
        using var brokerData=await ReadAsync(client,brokerPath);
        var bankItems=bankData.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2,bankItems.Length);
        Assert.Equal("2.0000",bankItems.Single(x=>x.GetProperty("contractReference").GetString()=="A").GetProperty("ratePercent").GetString());
        var brokerageItem=Assert.Single(brokerData.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("2.5000",brokerageItem.GetProperty("ratePercent").GetString());
        var bankA=bankItems.Single(x=>x.GetProperty("contractReference").GetString()=="A").GetProperty("id").GetGuid();
        var bankB=bankItems.Single(x=>x.GetProperty("contractReference").GetString()=="B").GetProperty("id").GetGuid();
        var brokerageAgreement=brokerageItem.GetProperty("id").GetGuid();
        var now=DateTimeOffset.Parse("2026-12-19T10:00:00Z");
        var day=new DateOnly(2026,12,19);
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var posting=scope.ServiceProvider.GetRequiredService<EfPartnerRevenuePostingService>();
            ExternalTransactionRow Receipt(Guid agreement,string operation,decimal amount,string reference)
            {
                var id=Guid.NewGuid();
                return new ExternalTransactionRow {Id=id,AggregateId=agreement,AggregateType=EfPartnerRevenuePostingService.EvidenceAggregate,
                    OperationType=operation,Provider="test-only",ExternalReference=reference,AmountRial=amount,Currency="IRR",
                    Status=ExternalTransactionStatus.Succeeded,IdempotencyKey=$"test-receipt-{id:D}",CreatedAtUtc=now,UpdatedAtUtc=now};
            }
            var first=Receipt(bankA,EfPartnerRevenuePostingService.BankReceiptOperation,200,"fee-A");
            var second=Receipt(bankB,EfPartnerRevenuePostingService.BankReceiptOperation,300,"fee-B");
            var third=Receipt(brokerageAgreement,EfPartnerRevenuePostingService.BrokerageReceiptOperation,250,"fee-C");
            var replay=Receipt(bankA,EfPartnerRevenuePostingService.BankReceiptOperation,200,"fee-A");
            var principal=Receipt(bankA,"bank_principal_funding",10000,"principal");
            db.ExternalTransactions.AddRange(first,second,third,replay,principal);
            await db.SaveChangesAsync();
            var evidence=new PartnerRevenueEvidence(first.Id,bankA,bank,day,10000m);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostAsync(evidence with {AgreementId=bankB},now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostAsync(evidence with {PartnerId=broker},now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostAsync(evidence with {EligibleAmountRial=5000m},now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostAsync(evidence with {EligiblePaymentDate=day.AddYears(-1)},now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostAsync(evidence with {ExternalTransactionId=principal.Id},now)).Outcome);
            var posted=await posting.PostAsync(evidence,now);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,posted.Outcome);
            var repeated=await posting.PostAsync(evidence,now);
            Assert.Equal(PartnerRevenuePostingOutcome.Existing,repeated.Outcome);
            Assert.Equal(posted.JournalId,repeated.JournalId);
            Assert.Equal(PartnerRevenuePostingOutcome.Conflict,(await posting.PostAsync(evidence with {ExternalTransactionId=replay.Id},now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,(await posting.PostAsync(new(second.Id,bankB,bank,day,10000m),now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,(await posting.PostAsync(new(third.Id,brokerageAgreement,broker,day,10000m),now)).Outcome);
            Assert.Equal(3,await db.JournalEntries.CountAsync());
            Assert.Equal(6,await db.JournalLines.CountAsync());
        }
        using var report=await ReadAsync(client,"/api/v1/pilot/settings/revenue");
        Assert.Equal(500m,decimal.Parse(report.RootElement.GetProperty("bankFeeRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(250m,decimal.Parse(report.RootElement.GetProperty("brokerageShareRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(750m,decimal.Parse(report.RootElement.GetProperty("totalRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(report.RootElement.GetProperty("items").EnumerateArray(),item=>item.GetProperty("detail").GetString()=="B");
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var reversal=scope.ServiceProvider.GetRequiredService<EfRevenueReversalService>();
            var originals=await (from j in db.JournalEntries.AsNoTracking()
                join line in db.JournalLines.AsNoTracking() on j.Id equals line.JournalEntryId
                join account in db.LedgerAccounts.AsNoTracking() on line.LedgerAccountId equals account.Id
                where j.ReferenceType=="PartnerRevenueReceipt" && line.CreditRial>0 &&
                    (account.Code=="platform-revenue-bank-fee"||account.Code=="platform-revenue-brokerage-share")
                select new {j.Id,line.CreditRial}).ToListAsync();
            Assert.Equal(3,originals.Count);
            foreach(var entry in originals)
            {
                var id=Guid.NewGuid();
                db.ExternalTransactions.Add(new ExternalTransactionRow {Id=id,AggregateId=entry.Id,
                    AggregateType=EfRevenueReversalService.RefundAggregate,OperationType=EfRevenueReversalService.RefundOperation,
                    Provider="test-only",ExternalReference=$"refund-{id:D}",AmountRial=entry.CreditRial,Currency="IRR",
                    Status=ExternalTransactionStatus.Succeeded,IdempotencyKey=$"partner-refund-{id:D}",CreatedAtUtc=now,UpdatedAtUtc=now});
                await db.SaveChangesAsync();
                Assert.Equal(PartnerRevenuePostingOutcome.Posted,(await reversal.ReverseAsync(entry.Id,id,now)).Outcome);
            }
            Assert.Equal(6,await db.JournalEntries.CountAsync());
        }
        using var net=await ReadAsync(client,"/api/v1/pilot/settings/revenue");
        Assert.Equal(0m,decimal.Parse(net.RootElement.GetProperty("totalRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));


    }

    [Fact]
    public async Task CustomerRevenue_SnapshotsMembershipAndVerifiesOwnerFee()
    {
        const string admin="dashboard-admin-customer-revenue";
        await using var isolated=new IsolatedQueueDatabase(
            Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES") ??
            "Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres");
        await isolated.Factory.MigrateAsync();
        var now=DateTimeOffset.Parse("2026-12-19T10:00:00Z");
        var tenant=Guid.NewGuid();var owner=Guid.NewGuid();var plan=Guid.NewGuid();var contract=Guid.NewGuid();var purchaseId=Guid.NewGuid();
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var posting=scope.ServiceProvider.GetRequiredService<EfCustomerRevenuePostingService>();
            var membershipRead=scope.ServiceProvider.GetRequiredService<EfMembershipReadService>();
            db.Users.AddRange(new UserRow {Id=tenant,OidcSubject="test-membership-tenant",CreatedAtUtc=now},
                new UserRow {Id=owner,OidcSubject="test-revenue-owner",CreatedAtUtc=now});
            db.LeaseContracts.Add(new LeaseContractRow {Id=contract,TenantUserId=tenant,OwnerUserId=owner,PropertyId=Guid.NewGuid(),
                Status=Charkhoone.Domain.Contracts.LeaseContractStatus.Active,CreatedAtUtc=now,UpdatedAtUtc=now});
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO membership_plan_catalog ("Id","Revision","Name","Uses","CapRial","FeeRial","Status")
                VALUES ({plan},2,'Test membership',2,100000,1000,'Published')
                """);
            Assert.Null(await posting.CapturePurchaseAsync(purchaseId,tenant,plan,1,now));
            var captured=await posting.CapturePurchaseAsync(purchaseId,tenant,plan,2,now);
            Assert.NotNull(captured);
            Assert.Equal(1000m,captured!.FeeRial);
            Assert.Single(await membershipRead.PublishedAsync(1,default));
            Assert.Equal("AwaitingPayment",Assert.Single(await membershipRead.PurchasesAsync(tenant,1,default)).Status);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE membership_plan_catalog SET "Status"='Suspended',"Revision"=3 WHERE "Id"={plan}
                """);
            Assert.Null(await posting.CapturePurchaseAsync(Guid.NewGuid(),tenant,plan,3,now));
            Assert.Empty(await membershipRead.PublishedAsync(1,default));
            Assert.Null(await posting.CapturePurchaseAsync(purchaseId,owner,plan,2,now));
            Assert.Equal(1000m,(await posting.CapturePurchaseAsync(purchaseId,tenant,plan,2,now))!.FeeRial);

            ExternalTransactionRow Receipt(Guid aggregateId,string aggregate,string operation,decimal amount,string externalReference,
                ExternalTransactionStatus status=ExternalTransactionStatus.Succeeded)
            {
                var id=Guid.NewGuid();
                return new ExternalTransactionRow {Id=id,AggregateId=aggregateId,AggregateType=aggregate,OperationType=operation,
                    Provider="test-only",ExternalReference=externalReference,AmountRial=amount,Currency="IRR",Status=status,
                    IdempotencyKey=$"customer-revenue-test-{id:D}",CreatedAtUtc=now,UpdatedAtUtc=now};
            }
            var membership=Receipt(purchaseId,EfCustomerRevenuePostingService.MembershipAggregate,EfCustomerRevenuePostingService.MembershipReceiptOperation,1000,"member-1");
            var second=Receipt(purchaseId,EfCustomerRevenuePostingService.MembershipAggregate,EfCustomerRevenuePostingService.MembershipReceiptOperation,1000,"member-2");
            var pending=Receipt(purchaseId,EfCustomerRevenuePostingService.MembershipAggregate,EfCustomerRevenuePostingService.MembershipReceiptOperation,1000,"pending",ExternalTransactionStatus.Pending);
            var wrongFee=Receipt(purchaseId,EfCustomerRevenuePostingService.MembershipAggregate,EfCustomerRevenuePostingService.MembershipReceiptOperation,999,"wrong-fee");
            var ownerReceipt=Receipt(contract,EfCustomerRevenuePostingService.OwnerAggregate,EfCustomerRevenuePostingService.OwnerReceiptOperation,50,"owner-1");
            var principal=Receipt(contract,EfCustomerRevenuePostingService.OwnerAggregate,"bank_principal_funding",50,"principal");
            db.ExternalTransactions.AddRange(membership,second,pending,wrongFee,ownerReceipt,principal);
            await db.SaveChangesAsync();

            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostMembershipAsync(pending.Id,purchaseId,tenant,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostMembershipAsync(wrongFee.Id,purchaseId,tenant,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostMembershipAsync(membership.Id,purchaseId,owner,now)).Outcome);
            var posted=await posting.PostMembershipAsync(membership.Id,purchaseId,tenant,now);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,posted.Outcome);
            Assert.Equal("Active",Assert.Single(await membershipRead.PurchasesAsync(tenant,1,default)).Status);
            Assert.Empty(await membershipRead.PurchasesAsync(owner,1,default));
            Assert.Equal(PartnerRevenuePostingOutcome.Existing,(await posting.PostMembershipAsync(membership.Id,purchaseId,tenant,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.Conflict,(await posting.PostMembershipAsync(second.Id,purchaseId,tenant,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostOwnerAsync(ownerReceipt.Id,contract,tenant,10000m,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostOwnerAsync(principal.Id,contract,owner,10000m,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await posting.PostOwnerAsync(ownerReceipt.Id,contract,owner,20000m,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,(await posting.PostOwnerAsync(ownerReceipt.Id,contract,owner,10001m,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.Existing,(await posting.PostOwnerAsync(ownerReceipt.Id,contract,owner,10001m,now)).Outcome);
            Assert.Equal(2,await db.JournalEntries.CountAsync());
            Assert.Equal(4,await db.JournalLines.CountAsync());
        }
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("PilotOperations:Enabled","true");
            builder.UseSetting("AdminCatalog:Enabled","true");
            builder.UseSetting("PilotOperations:AllowedSubjects:0",admin);
            builder.ConfigureServices(services=>services.AddTransient<IClaimsTransformation,DashboardRoles>());
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",admin);
        const string purchasesPath="/api/v1/mobile/membership/purchases";
        using(var anonymous=enabled.CreateClient())
            Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync(purchasesPath)).StatusCode);
        using var tenantClient=enabled.CreateClient();
        tenantClient.DefaultRequestHeaders.Add("X-Test-Subject","test-membership-tenant");
        using var ownerClient=enabled.CreateClient();
        ownerClient.DefaultRequestHeaders.Add("X-Test-Subject","test-revenue-owner");
        using(var active=await ReadAsync(tenantClient,purchasesPath))
            Assert.Equal("Active",Assert.Single(active.RootElement.GetProperty("items").EnumerateArray()).GetProperty("status").GetString());
        using(var other=await ReadAsync(ownerClient,purchasesPath+"?tenantId="+tenant))
            Assert.Empty(other.RootElement.GetProperty("items").EnumerateArray());
        using(var plans=await ReadAsync(tenantClient,"/api/v1/mobile/membership/plans"))
            Assert.Empty(plans.RootElement.GetProperty("items").EnumerateArray());
        using var report=await ReadAsync(client,"/api/v1/pilot/settings/revenue");
        Assert.Equal(1000m,decimal.Parse(report.RootElement.GetProperty("membershipRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(50m,decimal.Parse(report.RootElement.GetProperty("ownerFeeRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(1050m,decimal.Parse(report.RootElement.GetProperty("totalRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        await using(var scope=isolated.Factory.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<CharkhooneDbContext>();
            var reversal=scope.ServiceProvider.GetRequiredService<EfRevenueReversalService>();
            var original=await db.JournalEntries.AsNoTracking().SingleAsync(j=>j.ReferenceType=="MembershipRevenueReceipt");
            var ownerJournal=await db.JournalEntries.AsNoTracking().SingleAsync(j=>j.ReferenceType=="OwnerRevenueReceipt");
            ExternalTransactionRow Refund(Guid journal,decimal amount,string reference,ExternalTransactionStatus status=ExternalTransactionStatus.Succeeded)
            {
                var id=Guid.NewGuid();
                return new ExternalTransactionRow {Id=id,AggregateId=journal,AggregateType=EfRevenueReversalService.RefundAggregate,
                    OperationType=EfRevenueReversalService.RefundOperation,Provider="test-only",ExternalReference=reference,AmountRial=amount,
                    Currency="IRR",Status=status,IdempotencyKey=$"revenue-refund-test-{id:D}",CreatedAtUtc=now,UpdatedAtUtc=now};
            }
            var unconfirmed=Refund(original.Id,1000,"waiting",ExternalTransactionStatus.Pending);
            var partial=Refund(original.Id,999,"partial");
            var confirmed=Refund(original.Id,1000,"confirmed");
            var repeat=Refund(original.Id,1000,"different-confirmation");
            var ownerRefund=Refund(ownerJournal.Id,50,"owner-refund");
            db.ExternalTransactions.AddRange(unconfirmed,partial,confirmed,repeat,ownerRefund);
            await db.SaveChangesAsync();
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await reversal.ReverseAsync(original.Id,unconfirmed.Id,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await reversal.ReverseAsync(original.Id,partial.Id,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.InvalidEvidence,(await reversal.ReverseAsync(ownerJournal.Id,confirmed.Id,now)).Outcome);
            var reversed=await reversal.ReverseAsync(original.Id,confirmed.Id,now);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,reversed.Outcome);
            var replayed=await reversal.ReverseAsync(original.Id,confirmed.Id,now);
            Assert.Equal(PartnerRevenuePostingOutcome.Existing,replayed.Outcome);
            Assert.Equal(reversed.JournalId,replayed.JournalId);
            Assert.Equal(PartnerRevenuePostingOutcome.Conflict,(await reversal.ReverseAsync(original.Id,repeat.Id,now)).Outcome);
            Assert.Equal(PartnerRevenuePostingOutcome.Posted,(await reversal.ReverseAsync(ownerJournal.Id,ownerRefund.Id,now)).Outcome);
            Assert.Equal(4,await db.JournalEntries.CountAsync());
            Assert.Equal(8,await db.JournalLines.CountAsync());
            Assert.Equal(original.Id,(await db.JournalEntries.AsNoTracking().SingleAsync(x=>x.Id==reversed.JournalId)).ReversalOfJournalEntryId);
            Assert.Equal(original.Description,(await db.JournalEntries.AsNoTracking().SingleAsync(x=>x.Id==original.Id)).Description);
        }
        using(var refunded=await ReadAsync(tenantClient,purchasesPath))
            Assert.Equal("Refunded",Assert.Single(refunded.RootElement.GetProperty("items").EnumerateArray()).GetProperty("status").GetString());
        using var net=await ReadAsync(client,"/api/v1/pilot/settings/revenue");
        Assert.Equal(0m,decimal.Parse(net.RootElement.GetProperty("totalRial").GetString()!,System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(net.RootElement.GetProperty("items").EnumerateArray(),item=>
            item.GetProperty("referenceType").GetString()=="RevenueReceiptReversal"&&item.GetProperty("detail").GetString()=="Test membership"&&
            item.GetProperty("reversalOfJournalEntryId").ValueKind==JsonValueKind.String);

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
