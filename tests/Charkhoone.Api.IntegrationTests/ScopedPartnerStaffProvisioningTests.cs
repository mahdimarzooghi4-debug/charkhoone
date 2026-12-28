using System.Net.Http.Json;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Charkhoone.Api.Identity;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;
using Npgsql;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Charkhoone.Api.IntegrationTests;
public sealed class ScopedPartnerStaffProvisioningTests
{
    [Fact]
    public async Task ExactActivatedManagerAndPositiveStaffScopeAreRequired()
    {
        var connection=Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ??"Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated=new IsolatedQueueDatabase(connection);
        await isolated.Factory.MigrateAsync();
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        var now=DateTimeOffset.UtcNow;
        var admin=Guid.NewGuid();var manager=Guid.NewGuid();var managerSubject=Guid.NewGuid();
        var same=Guid.NewGuid();var other=Guid.NewGuid();
        db.Users.AddRange(new UserRow{Id=admin,OidcSubject=$"admin-{admin:D}",CreatedAtUtc=now},
            new UserRow{Id=manager,OidcSubject=managerSubject.ToString("D"),CreatedAtUtc=now});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
          INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES
            ({same},{same.ToString("D")},'Fixture bank'),({other},{other.ToString("D")},'Other bank');
          INSERT INTO central_organization_directory ("Id","Name") VALUES ({same},'Same GUID organization');
          """);
        var provisioning=new EfCentralAccountProvisioning(db);var staff=new EfPartnerStaffNominations(db);
        var directors=new EfPartnerManagerNominations(db);var grants=new EfPartnerStaffDelegations(db);
        var approval=Guid.NewGuid();
        string Hash()=>Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        Task<(string Outcome,CentralAccountProvisioningEntry? Entry)> Admit(Guid id,string cat,Guid scope,Guid creator,string mobile,string? name=null,StaffDelegationActor? delegated=null,string? managerMobile=null)=>
            provisioning.AdmitAsync(id,cat,scope,creator,Hash(),$"fixture-{id:N}",mobile,now,default,name,delegated,managerMobile);
        // Fixtures simulate independently verified issuer/password completion.
        async Task Activate(Guid id,Guid issuerSubject,Guid creator){
            await provisioning.CompleteAsync(id,creator,"created",issuerSubject,now,default);
            Assert.True(await provisioning.AdmitActivationAsync(id,issuerSubject,admin,now,default,adminScopedStaff:true));
            await provisioning.CompleteActivationAsync(id,admin,true,now,default);
        }
        var managerRequest=Guid.NewGuid();
        Assert.Equal("admitted",(await Admit(managerRequest,"bank-manager",same,admin,"09120000000")).Outcome);
        await Activate(managerRequest,managerSubject,admin);
        Assert.Equal(NominationOutcome.Created,(await directors.NominateAsync(CentralPartnerKind.Bank,same,approval,manager,admin,now,default)).Outcome);
        var delegated=new StaffDelegationActor(manager,managerSubject.ToString("D"),"09120000000");
        Assert.Equal("missing",(await Admit(Guid.NewGuid(),"bank-staff",same,manager,"09120000001","مریم احمدی",delegated,delegated.VerifiedMobile)).Outcome);
        Assert.Equal(NominationOutcome.Created,await grants.AuthorizeAsync(CentralPartnerKind.Bank,same,approval,new(true,true,true),admin,now,default));
        Assert.False((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default))!.CanPrepareAccounts);
        Assert.True((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true))!.CanPrepareAccounts);
        foreach(var (cat,scope,mobile) in new[]{("bank-staff",same,"09120000009"),("bank-staff",other,"09120000000"),("organization-staff",same,"09120000000")})
            Assert.Equal("missing",(await Admit(Guid.NewGuid(),cat,scope,manager,"09120000001","مریم احمدی",delegated,mobile)).Outcome);
        var request=Guid.NewGuid();var subject=Guid.NewGuid();var target=Guid.NewGuid();
        Assert.Equal("admitted",(await Admit(request,"bank-staff",same,manager,"09120000001","مریم احمدی",delegated,delegated.VerifiedMobile)).Outcome);
        Assert.Empty((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true))!.Candidates!);
        Assert.Equal(StaffNominationOutcome.Conflict,(await staff.NominateAsync(CentralPartnerKind.Bank,same,Guid.NewGuid(),Guid.Empty,manager,now,default,delegated,request,true)).Outcome);
        await provisioning.CompleteAsync(request,manager,"created",subject,now,default);
        Assert.Null(await provisioning.ListScopedPartnerStaffAsync(CentralPartnerKind.Organization,same,delegated,delegated.VerifiedMobile!,1,25,default));
        Assert.Null(await provisioning.ListScopedPartnerStaffAsync(CentralPartnerKind.Bank,other,delegated,delegated.VerifiedMobile!,1,25,default));
        var pending=Assert.Single((await provisioning.ListScopedPartnerStaffAsync(CentralPartnerKind.Bank,same,delegated,delegated.VerifiedMobile!,1,25,default))!);
        Assert.Equal(request,pending.Id);Assert.False(pending.AccountBound);
        Assert.False(await provisioning.BindScopedPartnerStaffIdentityAsync(CentralPartnerKind.Bank,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
        Assert.False(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Organization,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
        Assert.False(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Bank,same,request,subject,delegated,"09120000009",now,default));
        // Fixture simulates verified OTP/issuer result; the scope-pinned manager is the durable activation actor.
        Assert.True(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Bank,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
        Assert.False(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Bank,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
        await provisioning.CompleteActivationAsync(request,manager,true,now,default);
        Assert.Null(await provisioning.FindActivatedPartnerManagerMobileAsync(subject,"bank-manager",default));
        Assert.Empty((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true))!.Candidates!);
        Assert.True(await provisioning.BindScopedPartnerStaffIdentityAsync(CentralPartnerKind.Bank,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
        Assert.True(await provisioning.BindScopedPartnerStaffIdentityAsync(CentralPartnerKind.Bank,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
        target=await new EfInternalStaffRegistry(db).FindIdentityAsync(subject.ToString("D"),default);
        Assert.NotEqual(Guid.Empty,target);
        Assert.True(Assert.Single((await provisioning.ListScopedPartnerStaffAsync(CentralPartnerKind.Bank,same,delegated,delegated.VerifiedMobile!,1,25,default))!).AccountBound);
        var ready=Assert.Single((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true))!.Candidates!);
        Assert.Equal(request,ready.Id);Assert.Equal("مریم احمدی",ready.DisplayName);Assert.Equal("0001",ready.MobileSuffix);
        Assert.Equal(StaffNominationOutcome.Conflict,(await staff.NominateAsync(CentralPartnerKind.Organization,same,Guid.NewGuid(),target,admin,now,default)).Outcome);
        Assert.Equal(StaffNominationOutcome.Conflict,(await staff.NominateAsync(CentralPartnerKind.Bank,other,Guid.NewGuid(),target,admin,now,default)).Outcome);
        Assert.Equal(NominationOutcome.Conflict,(await directors.NominateAsync(CentralPartnerKind.Bank,same,Guid.NewGuid(),target,admin,now,default)).Outcome);
        var nomination=Guid.NewGuid();
        Assert.Equal(StaffNominationOutcome.Created,(await staff.NominateAsync(CentralPartnerKind.Bank,same,nomination,Guid.Empty,manager,now,default,delegated,request,true)).Outcome);
        var list=await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true);
        Assert.Empty(list!.Candidates!);Assert.Equal("مریم احمدی",Assert.Single(list.Items).DisplayName);
        await VerifyEmployeeLanding(isolated,CentralPartnerKind.Bank,same,other,subject,"09120000001",managerSubject,"09120000000",nomination,$"fixture-{request:N}",async ()=>{
            Assert.Equal(StaffNominationOutcome.Existing,(await staff.CancelAsync(CentralPartnerKind.Bank,same,nomination,manager,now,default,delegated)).Outcome);
        });
        Assert.Null(await provisioning.FindActivatedScopedPartnerEmployeeMobileAsync(CentralPartnerKind.Bank,subject,default));
        Assert.Equal(NominationOutcome.Existing,await grants.RevokeAsync(CentralPartnerKind.Bank,same,approval,admin,now,default));
        Assert.Equal("missing",(await Admit(Guid.NewGuid(),"bank-staff",same,manager,"09120000002","علی احمدی",delegated,delegated.VerifiedMobile)).Outcome);
        Assert.Null(await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true));
        Assert.Null(await provisioning.ListScopedPartnerStaffAsync(CentralPartnerKind.Bank,same,delegated,delegated.VerifiedMobile!,1,25,default));
        Assert.False(await provisioning.BindScopedPartnerStaffIdentityAsync(CentralPartnerKind.Bank,same,request,subject,delegated,delegated.VerifiedMobile!,now,default));
    }
    [Fact]
    public async Task BrokerageManagerPreparesOnlyOwnScopedEmployeeWithoutGrantingPanelAuthority()
    {
        var connection=Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ??"Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated=new IsolatedQueueDatabase(connection);
        await isolated.Factory.MigrateAsync();
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        var now=DateTimeOffset.UtcNow;var admin=Guid.NewGuid();var manager=Guid.NewGuid();var subject=Guid.NewGuid();var own=Guid.NewGuid();var other=Guid.NewGuid();
        db.Users.AddRange(new UserRow{Id=admin,OidcSubject=admin.ToString("D"),CreatedAtUtc=now},new UserRow{Id=manager,OidcSubject=subject.ToString("D"),CreatedAtUtc=now});await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_partners ("Id","Name","IsActive") VALUES ({own},'Own broker',true),({other},'Other broker',true);
            INSERT INTO brokerage_staff ("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc") VALUES ({own},{manager},'manager',true,{now});
            """);
        var provisioning=new EfCentralAccountProvisioning(db);var managerRequest=Guid.NewGuid();
        string Hash()=>Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        Assert.Equal("admitted",(await provisioning.AdmitAsync(managerRequest,"brokerage-manager",own,admin,Hash(),"fixture-manager","09120000000",now,default)).Outcome);
        await provisioning.CompleteAsync(managerRequest,admin,"created",subject,now,default);
        Assert.True(await provisioning.AdmitActivationAsync(managerRequest,subject,admin,now,default));
        await provisioning.CompleteActivationAsync(managerRequest,admin,true,now,default);
        var actor=new StaffDelegationActor(manager,subject.ToString("D"),"09120000000");
        Task<(string Outcome,CentralAccountProvisioningEntry? Entry)> Admit(Guid id,Guid partner,string phone)=>provisioning.AdmitAsync(id,"brokerage-staff",partner,manager,Hash(),$"fixture-{id:N}","09120000001",now,default,"مریم احمدی",actor,phone);
        Assert.Equal("missing",(await Admit(Guid.NewGuid(),other,"09120000000")).Outcome);
        Assert.Equal("missing",(await Admit(Guid.NewGuid(),own,"09120000009")).Outcome);
        var request=Guid.NewGuid();var result=await Admit(request,own,"09120000000");
        Assert.Equal("admitted",result.Outcome);Assert.Equal(own,result.Entry!.BrokerageId);Assert.Equal("brokerage-staff",result.Entry.Category);Assert.Equal("مریم احمدی",result.Entry.StaffDisplayName);
        var employeeSubject=Guid.NewGuid();await provisioning.CompleteAsync(request,manager,"created",employeeSubject,now,default);
        Assert.Null(await provisioning.FindActivatedPartnerManagerMobileAsync(employeeSubject,"brokerage-manager",default));
        Assert.Null(await provisioning.ListBrokerageStaffAsync(other,actor,"09120000000",1,25,default));
        Assert.Null(await provisioning.ListBrokerageStaffAsync(own,actor,"09120000009",1,25,default));
        var pending=Assert.Single((await provisioning.ListBrokerageStaffAsync(own,actor,"09120000000",1,25,default))!);
        Assert.Equal(request,pending.Id);Assert.Equal("مریم احمدی",pending.StaffDisplayName);Assert.Equal("0001",pending.MobileSuffix);
        Assert.Equal("not_started",pending.ActivationState);Assert.False(pending.MembershipPrepared);
        Assert.False(await provisioning.PrepareBrokerageStaffMembershipAsync(own,request,employeeSubject,actor,"09120000000",now,default));
        Assert.False(await provisioning.AdmitBrokerageStaffActivationAsync(other,request,employeeSubject,actor,"09120000000",now,default));
        Assert.False(await provisioning.AdmitBrokerageStaffActivationAsync(own,request,Guid.NewGuid(),actor,"09120000000",now,default));
        // Fixtures simulate the endpoint's separate verified mobile/password and issuer enable evidence.
        Assert.True(await provisioning.AdmitBrokerageStaffActivationAsync(own,request,employeeSubject,actor,"09120000000",now,default));
        Assert.False(await provisioning.AdmitBrokerageStaffActivationAsync(own,request,employeeSubject,actor,"09120000000",now,default));
        await provisioning.CompleteActivationAsync(request,manager,true,now,default);
        Assert.True(await provisioning.PrepareBrokerageStaffMembershipAsync(own,request,employeeSubject,actor,"09120000000",now,default));
        Assert.True(await provisioning.PrepareBrokerageStaffMembershipAsync(own,request,employeeSubject,actor,"09120000000",now,default));
        Assert.True(Assert.Single((await provisioning.ListBrokerageStaffAsync(own,actor,"09120000000",1,25,default))!).MembershipPrepared);
        var directory=new Charkhoone.Infrastructure.Brokerages.EfBrokerageStaffDirectory(db);
        var employee=Assert.Single((await directory.ListAsync(own,manager,default))!,x=>x.UserId!=manager);
        Assert.Equal("مریم احمدی",employee.Name);Assert.Null(employee.Role);Assert.False(employee.IsActive);
        Assert.Equal(Charkhoone.Infrastructure.Brokerages.BrokerageStaffOutcome.Invalid,(await directory.UpdateAsync(own,manager,employee.UserId,"manager",true,now,default)).Outcome);
        Assert.Equal(Charkhoone.Infrastructure.Brokerages.BrokerageStaffOutcome.NotFound,(await directory.UpdateAsync(own,manager,employee.UserId,"viewer",true,now,default)).Outcome);
        Assert.Equal(Charkhoone.Infrastructure.Brokerages.BrokerageStaffOutcome.Updated,(await directory.UpdateAsync(own,manager,employee.UserId,"viewer",true,now,default,actor)).Outcome);
        Assert.Equal("09120000001",await provisioning.FindActivatedBrokerageEmployeeMobileAsync(employeeSubject,default));
        // Real isolated OTP store and a disposable fake provider Admin API. No
        // live issuer or secrets; exact unknown-write reconciliation is exercised.
        await using var otpSource=NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using(var otpSetup=await otpSource.OpenConnectionAsync()){
            var sql=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"otp-challenge-store-candidate.sql"));
            await using(var command=new NpgsqlCommand(sql,otpSetup))await command.ExecuteNonQueryAsync();
            await using(var command=new NpgsqlCommand("INSERT INTO identity_otp.admission_policy VALUES (true, 100)",otpSetup))await command.ExecuteNonQueryAsync();
        }
        using var kernel=new OtpChallengeKernel("fixture-role",RandomNumberGenerator.GetBytes(32));
        var otpStore=new PostgresOtpChallengeStore(otpSource,kernel);var otpRegistry=new PostgresVerifiedMobileRegistry(otpSource);
        var binding=new OtpBinding("fixture","charkhoone-brokerage-web","fixture-employee-role",OtpPurpose.InitialPassword,employeeSubject.ToString("D"),"09120000001");
        var proof=(await otpStore.IssueAsync(binding,new OtpChallengePolicy(6,TimeSpan.FromMinutes(2),5)))!;
        Assert.Equal(OtpStoreResult.SendRecorded,await otpStore.RecordSendAsync(proof.Challenge.Id,binding,0,new(OtpSmsStatus.Accepted,1)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted,await otpStore.VerifyAsync(proof.Challenge.Id,binding,1,proof.Code));
        Assert.True(await otpRegistry.ReserveStaffInitialPasswordAsync(proof.Challenge.Id,binding));
        Assert.True(await otpRegistry.ClaimStaffPasswordWriteAsync(proof.Challenge.Id,binding));
        Assert.True(await otpRegistry.ConfirmStaffPasswordAsync(proof.Challenge.Id,binding));
        var issuer=new OtpIssuerBridgeOptions("https://identity.invalid/realms/fixture","fixture-bridge-audience","charkhoone-api","fixture-service",Guid.NewGuid().ToString("D"),"fixture",["charkhoone-brokerage-web"]);
        var providerFixture=new BrokerageEmployeeRoleFixture(employeeSubject,$"fixture-{request:N}"){ConfirmAssignment=false};
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("BrokeragePortal:Enabled","true");
            builder.UseSetting("BrokerageStaff:Enabled","true");
            builder.UseSetting("BrokerageStaff:EmployeePortalEnabled","true");
            builder.UseSetting("BrokerageStaff:EmployeeAgreementReadEnabled","true");
            builder.UseSetting("BrokeragePortal:AgreementReadEnabled","true");

            builder.UseSetting("IdentityOtp:BrokerageEmployeePhoneClaimsEnabled","true");
            builder.UseSetting("IdentityOtp:StaffInitialPasswordEnabled","true");
            builder.UseSetting("IdentityOtp:Enabled","false");
            builder.UseSetting("CentralAccountProvisioning:Enabled","true");
            builder.UseSetting("CentralAccountProvisioning:PartnerStaffEnabled","true");
            builder.UseSetting("CentralAccountProvisioning:BrokerageStaffPreparationEnabled","true");
            builder.UseSetting("CentralAccountProvisioning:ActivationEnabled","true");
            builder.UseSetting("Authentication:Authority","https://identity.invalid/realms/fixture");
            builder.UseSetting("KeycloakAdmin:BaseUrl","https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm","fixture");
            builder.UseSetting("KeycloakAdmin:ClientId","fixture-admin");
            builder.UseSetting("KeycloakAdmin:ClientSecret","fixture-not-a-real-credential");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientId","fixture-employee-role-issuer");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientSecret","fixture-isolated-role-credential");
            builder.UseSetting("KeycloakAdmin:BrokerageEmployeeRoleIssuanceEnabled","true");
            builder.UseSetting("IdentityOtp:BrokerageEmployeeRoleClientUuid",providerFixture.ClientId.ToString("D"));
            builder.UseSetting("IdentityOtp:BrokerageEmployeeRoleUuid",providerFixture.RoleId.ToString("D"));
            builder.UseSetting("IdentityOtp:StaffInitialPasswordAllowedRoleIds",providerFixture.BaselineId.ToString("D"));
            builder.ConfigureServices(services=>{
                services.AddSingleton<IClaimsTransformation>(new EmployeeClaims(employeeSubject,"09120000001",subject,"09120000000"));
                services.AddSingleton(issuer);services.AddSingleton(otpRegistry);
                services.AddHttpClient(KeycloakAdminUsersClient.EmployeeRoleHttpClientName).ConfigurePrimaryHttpMessageHandler(()=>providerFixture);
            });
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",employeeSubject.ToString("D"));
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync("/api/v1/brokerages/employee-own")).StatusCode);
        var overview=await client.GetAsync($"/api/v1/brokerages/{own:D}/employee-overview");
        Assert.Equal(HttpStatusCode.OK,overview.StatusCode);Assert.True(overview.Headers.CacheControl!.NoStore);
        var payload=await overview.Content.ReadAsStringAsync();
        Assert.Contains("viewer",payload);Assert.DoesNotContain("09120000001",payload);Assert.DoesNotContain("Other broker",payload);
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"/api/v1/brokerages/{other:D}/employee-overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync($"/api/v1/brokerages/{own:D}/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync($"/api/v1/brokerages/{own:D}/overview")).StatusCode);
        using var managerClient=enabled.CreateClient();
        managerClient.DefaultRequestHeaders.Add("X-Test-Subject",subject.ToString("D"));
        string RoleIssue(Guid b)=>$"/api/v1/brokerages/{b:D}/staff/{employee.UserId:D}/issuer-role";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(RoleIssue(own),null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await managerClient.PostAsync(RoleIssue(other),null)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await managerClient.PostAsync(RoleIssue(own),null)).StatusCode);
        Assert.Equal(1,providerFixture.Writes);
        Assert.Equal("unknown",await db.Database.SqlQuery<string>($"""SELECT "State" AS "Value" FROM brokerage_employee_role_issuances WHERE "ProvisioningId"={request}""").SingleAsync());
        Assert.Equal(HttpStatusCode.Conflict,(await managerClient.PostAsync(RoleIssue(own),null)).StatusCode);
        Assert.Equal(1,providerFixture.Writes);
        providerFixture.Assigned=true; // fixture-only independent confirmation of the original unknown write
        Assert.Equal(HttpStatusCode.NoContent,(await managerClient.PostAsync(RoleIssue(own),null)).StatusCode);
        Assert.Equal(1,providerFixture.Writes);
        Assert.Equal("assigned",await db.Database.SqlQuery<string>($"""SELECT "State" AS "Value" FROM brokerage_employee_role_issuances WHERE "ProvisioningId"={request}""").SingleAsync());
        string Agreement(Guid b)=>$"/api/v1/brokerages/{b:D}/employee-agreements";
        string Grant(Guid b,Guid u)=>$"/api/v1/brokerages/{b:D}/staff/{u:D}/agreement-access";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(Agreement(own))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PutAsync(Grant(own,employee.UserId),null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await managerClient.PutAsync(Grant(other,employee.UserId),null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await managerClient.PutAsync(Grant(own,employee.UserId),null)).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_agreement_read_grants ("BrokerageId","UserId","Subject","MembershipUpdatedAtUtc","AuthorizedBy","AuthorizedAtUtc")
            VALUES ({own},{manager},{subject.ToString("D")},{now},{admin},{now});
            INSERT INTO partner_revenue_agreements ("Id","BrokerageId","ContractReference","RatePercent","StartsOn","RecordedBy","RecordedAtUtc") VALUES
                ({Guid.NewGuid()},{own},'OWN AGREEMENT',12.3,{new DateOnly(2026,1,1)},{admin},{now}),
                ({Guid.NewGuid()},{other},'FOREIGN SECRET',9.9,{new DateOnly(2026,1,1)},{admin},{now});
            """);
        var rosterGrant=await managerClient.GetAsync($"/api/v1/brokerages/{own:D}/staff/employee-agreement-grants");
        Assert.Equal(HttpStatusCode.OK,rosterGrant.StatusCode);Assert.Contains(employee.UserId.ToString("D"),await rosterGrant.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent,(await managerClient.PutAsync(Grant(own,employee.UserId),null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await managerClient.PutAsync(Grant(own,employee.UserId),null)).StatusCode);
        var agreement=await client.GetAsync(Agreement(own));
        Assert.Equal(HttpStatusCode.OK,agreement.StatusCode);Assert.True(agreement.Headers.CacheControl!.NoStore);
        var agreementPayload=await agreement.Content.ReadAsStringAsync();
        Assert.Contains("OWN AGREEMENT",agreementPayload);Assert.DoesNotContain("FOREIGN SECRET",agreementPayload);
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(Agreement(other))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync(Agreement(own)+"?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await managerClient.PostAsync(Grant(own,employee.UserId)+"/revoke",null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(Agreement(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await managerClient.PutAsync(Grant(own,employee.UserId),null)).StatusCode);
        Assert.Equal(Charkhoone.Infrastructure.Brokerages.BrokerageStaffOutcome.Updated,(await directory.UpdateAsync(own,manager,employee.UserId,"operations",true,now.AddSeconds(1),default,actor)).Outcome);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(Agreement(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await managerClient.PutAsync(Grant(own,employee.UserId),null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(Agreement(own))).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE brokerage_agreement_read_grants SET "RevokedAtUtc"={now.AddSeconds(2)},"RevokedBy"={admin}
            WHERE "BrokerageId"={own} AND "UserId"={manager}
            """);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(Agreement(own))).StatusCode);
        Assert.Equal(Charkhoone.Infrastructure.Brokerages.BrokerageStaffOutcome.Updated,(await directory.UpdateAsync(own,manager,employee.UserId,null,false,now.AddSeconds(2),default,actor)).Outcome);
        Assert.Null(await provisioning.FindActivatedBrokerageEmployeeMobileAsync(employeeSubject,default));
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"/api/v1/brokerages/{own:D}/employee-overview")).StatusCode);
        Assert.Equal(2,await db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM brokerage_staff WHERE "BrokerageId"={own}""").SingleAsync());
        await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE brokerage_staff SET "IsActive"=false WHERE "BrokerageId"={own} AND "UserId"={manager}""");
        Assert.Equal("missing",(await Admit(Guid.NewGuid(),own,"09120000000")).Outcome);
        Assert.Null(await provisioning.ListBrokerageStaffAsync(own,actor,"09120000000",1,25,default));
        Assert.False(await provisioning.PrepareBrokerageStaffMembershipAsync(own,request,employeeSubject,actor,"09120000000",now,default));
    }


    [Fact]
    public async Task OrganizationManagerActivatesAndBindsOnlyOwnScopedEmployeeWithoutCentralNomination()
    {
        var connection=Environment.GetEnvironmentVariable("CHARKHOONE_INTEGRATION_POSTGRES")
            ??"Host=localhost;Port=5432;Database=charkhoone_integration;Username=postgres;Password=postgres";
        await using var isolated=new IsolatedQueueDatabase(connection);await isolated.Factory.MigrateAsync();
        await using var db=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options);
        var now=DateTimeOffset.UtcNow;var admin=Guid.NewGuid();var manager=Guid.NewGuid();var subject=Guid.NewGuid();var own=Guid.NewGuid();var other=Guid.NewGuid();
        db.Users.AddRange(new UserRow{Id=admin,OidcSubject=admin.ToString("D"),CreatedAtUtc=now},new UserRow{Id=manager,OidcSubject=subject.ToString("D"),CreatedAtUtc=now});await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO central_organization_directory ("Id","Name") VALUES ({own},'Own organization'),({other},'Other organization');
            INSERT INTO central_bank_directory ("Id","BankId","Name") VALUES ({own},{own.ToString("D")},'Same GUID bank');
            """);
        var provisioning=new EfCentralAccountProvisioning(db);var managerRequest=Guid.NewGuid();var appointment=Guid.NewGuid();
        string Hash()=>Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        Assert.Equal("admitted",(await provisioning.AdmitAsync(managerRequest,"organization-manager",own,admin,Hash(),"fixture-manager","09110000000",now,default)).Outcome);
        await provisioning.CompleteAsync(managerRequest,admin,"created",subject,now,default);
        Assert.True(await provisioning.AdmitActivationAsync(managerRequest,subject,admin,now,default));
        await provisioning.CompleteActivationAsync(managerRequest,admin,true,now,default);
        Assert.Equal(NominationOutcome.Created,(await new EfPartnerManagerNominations(db).NominateAsync(CentralPartnerKind.Organization,own,appointment,manager,admin,now,default)).Outcome);
        var grants=new EfPartnerStaffDelegations(db);
        Assert.Equal(NominationOutcome.Created,await grants.AuthorizeAsync(CentralPartnerKind.Organization,own,appointment,new(true,true,true),admin,now,default));
        var actor=new StaffDelegationActor(manager,subject.ToString("D"),"09110000000");
        var request=Guid.NewGuid();var employeeSubject=Guid.NewGuid();
        Assert.Equal("admitted",(await provisioning.AdmitAsync(request,"organization-staff",own,manager,Hash(),"fixture-employee","09110000001",now,default,"کارمند سازمان",actor,actor.VerifiedMobile)).Outcome);
        await provisioning.CompleteAsync(request,manager,"created",employeeSubject,now,default);
        Assert.False(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Bank,own,request,employeeSubject,actor,actor.VerifiedMobile!,now,default));
        Assert.False(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Organization,other,request,employeeSubject,actor,actor.VerifiedMobile!,now,default));
        Assert.True(await provisioning.AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind.Organization,own,request,employeeSubject,actor,actor.VerifiedMobile!,now,default));
        await provisioning.CompleteActivationAsync(request,manager,true,now,default);
        Assert.True(await provisioning.BindScopedPartnerStaffIdentityAsync(CentralPartnerKind.Organization,own,request,employeeSubject,actor,actor.VerifiedMobile!,now,default));
        var staff=new EfPartnerStaffNominations(db);
        var ready=Assert.Single((await staff.WorkspaceAsync(CentralPartnerKind.Organization,own,1,25,actor,default,true))!.Candidates!);
        Assert.Equal(request,ready.Id);
        var nomination=Guid.NewGuid();
        Assert.Equal(StaffNominationOutcome.Created,(await staff.NominateAsync(CentralPartnerKind.Organization,own,nomination,Guid.Empty,manager,now,default,actor,request,true)).Outcome);
        await VerifyEmployeeLanding(isolated,CentralPartnerKind.Organization,own,other,employeeSubject,"09110000001",subject,"09110000000",nomination,"fixture-employee",async ()=>{
            Assert.Equal(StaffNominationOutcome.Existing,(await staff.CancelAsync(CentralPartnerKind.Organization,own,nomination,manager,now,default,actor)).Outcome);
        });
        Assert.Null(await provisioning.FindActivatedScopedPartnerEmployeeMobileAsync(CentralPartnerKind.Organization,employeeSubject,default));
        Assert.Null(await provisioning.FindActivatedPartnerManagerMobileAsync(employeeSubject,"organization-manager",default));
        Assert.Equal(NominationOutcome.Existing,await grants.RevokeAsync(CentralPartnerKind.Organization,own,appointment,admin,now,default));
        Assert.False(await provisioning.BindScopedPartnerStaffIdentityAsync(CentralPartnerKind.Organization,own,request,employeeSubject,actor,actor.VerifiedMobile!,now,default));
    }
    private static async Task VerifyEmployeeLanding(IsolatedQueueDatabase isolated,CentralPartnerKind kind,Guid own,Guid other,Guid subject,string mobile,Guid managerSubject,string managerMobile,Guid nomination,string username,Func<Task> revoke)
    {
        var route=kind==CentralPartnerKind.Bank?"banks":"organizations";
        var role=kind==CentralPartnerKind.Bank?"bank-staff-employee":"organization-staff-employee";
        var managerRole=kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff";
        var portalClient=kind==CentralPartnerKind.Bank?"charkhoone-bank-web":"charkhoone-organization-web";
        await using var otpSource=NpgsqlDataSource.Create(isolated.Factory.ConnectionString);
        await using(var otpSetup=await otpSource.OpenConnectionAsync()){
            var sql=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"otp-challenge-store-candidate.sql"));
            await using(var command=new NpgsqlCommand(sql,otpSetup))await command.ExecuteNonQueryAsync();
            await using(var command=new NpgsqlCommand("INSERT INTO identity_otp.admission_policy VALUES (true, 100)",otpSetup))await command.ExecuteNonQueryAsync();
        }
        using var kernel=new OtpChallengeKernel("fixture-role",RandomNumberGenerator.GetBytes(32));
        var store=new PostgresOtpChallengeStore(otpSource,kernel);var registry=new PostgresVerifiedMobileRegistry(otpSource);
        var binding=new OtpBinding("fixture",portalClient,"fixture-employee-role",OtpPurpose.InitialPassword,subject.ToString("D"),mobile);
        var proof=(await store.IssueAsync(binding,new OtpChallengePolicy(6,TimeSpan.FromMinutes(2),5)))!;
        Assert.Equal(OtpStoreResult.SendRecorded,await store.RecordSendAsync(proof.Challenge.Id,binding,0,new(OtpSmsStatus.Accepted,1)));
        Assert.Equal(OtpStoreResult.ConsumptionCommitted,await store.VerifyAsync(proof.Challenge.Id,binding,1,proof.Code));
        Assert.True(await registry.ReserveStaffInitialPasswordAsync(proof.Challenge.Id,binding));
        Assert.True(await registry.ClaimStaffPasswordWriteAsync(proof.Challenge.Id,binding));
        Assert.True(await registry.ConfirmStaffPasswordAsync(proof.Challenge.Id,binding));
        var issuer=new OtpIssuerBridgeOptions("https://identity.invalid/realms/fixture","fixture-bridge-audience","charkhoone-api","fixture-service",Guid.NewGuid().ToString("D"),"fixture",[portalClient]);
        var provider=new BrokerageEmployeeRoleFixture(subject,username,role){ConfirmAssignment=false};
        using var enabled=isolated.Factory.WithWebHostBuilder(builder=>{
            builder.UseSetting("CentralPartnerDirectory:BanksEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:OrganizationsEnabled","true");
            builder.UseSetting("CentralPartnerDirectory:StaffNominationsEnabled","true");
            builder.UseSetting("CentralAccountProvisioning:Enabled","true");
            builder.UseSetting("CentralAccountProvisioning:PartnerStaffEnabled","true");
            builder.UseSetting("PartnerStaff:"+kind+"EmployeePortalEnabled","true");
            builder.UseSetting("PartnerStaff:"+kind+"EmployeePlanReadEnabled","true");
            builder.UseSetting("BankReadSummary:RuntimeEnabled","true");
            builder.UseSetting("BankPlanAuthoring:RuntimeEnabled","true");
            builder.UseSetting("OrganizationPanel:ReadEnabled","true");
            builder.UseSetting("PartnerStaff:BankEmployeeRequestReadEnabled","true");
            builder.UseSetting("BankReadSummary:RequestReferencesRuntimeEnabled","true");
            builder.UseSetting("PartnerStaff:OrganizationEmployeeCaseReadEnabled","true");
            builder.UseSetting("PartnerStaff:OrganizationEmployeeRosterReadEnabled","true");
            builder.UseSetting("OrganizationPlanAcceptance:Enabled","true");
            builder.UseSetting("OrganizationPlanAcceptance:CustomerConsentEnabled","true");
            builder.UseSetting("OrganizationBeneficiaryRoster:Enabled","true");
            builder.UseSetting("OrganizationBeneficiaryRoster:HmacKey",Convert.ToBase64String(Enumerable.Repeat((byte)42,32).ToArray()));
            builder.UseSetting("PartnerStaff:OrganizationEmployeeRosterRegisterEnabled","true");
            builder.UseSetting("IdentityOtp:"+kind+"EmployeePhoneClaimsEnabled","true");
            foreach(var flag in new[]{"CentralPartnerDirectory:StaffDelegationsEnabled","CentralPartnerDirectory:ManagerNominationsEnabled","CentralPartnerDirectory:DelegatedStaffRuntimeEnabled","CentralAccountProvisioning:ActivationEnabled","CentralAccountProvisioning:DelegatedStaffLifecycleEnabled","IdentityOtp:StaffInitialPasswordEnabled","InternalStaffRegistry:IdentityBindingEnabled"})builder.UseSetting(flag,"true");
            builder.UseSetting("IdentityOtp:StaffInitialPasswordClients",portalClient);
            builder.UseSetting("IdentityOtp:Enabled","false");
            builder.UseSetting("Authentication:Authority","https://identity.invalid/realms/fixture");
            builder.UseSetting("KeycloakAdmin:BaseUrl","https://identity.invalid/");
            builder.UseSetting("KeycloakAdmin:Realm","fixture");
            builder.UseSetting("KeycloakAdmin:ClientId","fixture-admin");
            builder.UseSetting("KeycloakAdmin:ClientSecret","fixture-not-a-real-credential");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientId","fixture-employee-role-issuer");
            builder.UseSetting("KeycloakAdmin:EmployeeRoleClientSecret","fixture-isolated-role-credential");
            builder.UseSetting("KeycloakAdmin:"+kind+"EmployeeRoleIssuanceEnabled","true");
            builder.UseSetting("IdentityOtp:"+kind+"EmployeeRoleClientUuid",provider.ClientId.ToString("D"));
            builder.UseSetting("IdentityOtp:"+kind+"EmployeeRoleUuid",provider.RoleId.ToString("D"));
            builder.UseSetting("IdentityOtp:StaffInitialPasswordAllowedRoleIds",provider.BaselineId.ToString("D"));
            builder.ConfigureServices(services=>{
                services.AddSingleton<IClaimsTransformation>(new ScopedEmployeeClaims(subject,role,mobile,managerSubject,managerRole,managerMobile));
                services.AddSingleton(issuer);services.AddSingleton(registry);
                services.AddHttpClient(KeycloakAdminUsersClient.EmployeeRoleHttpClientName).ConfigurePrimaryHttpMessageHandler(()=>provider);
            });
        });
        using var client=enabled.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject",subject.ToString("D"));
        var root="/api/v1/partners/"+route;
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(root+"/employee-own")).StatusCode);
        var overview=await client.GetAsync(root+"/"+own.ToString("D")+"/employee-overview");
        Assert.Equal(HttpStatusCode.OK,overview.StatusCode);
        Assert.True(overview.Headers.CacheControl!.NoStore);
        Assert.DoesNotContain(mobile,await overview.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(root+"/"+other.ToString("D")+"/employee-overview")).StatusCode);
        var statusUrl=root+"/"+own.ToString("D")+"/staff-nominations/employee-role-status";
        var issueUrl=root+"/"+own.ToString("D")+"/staff-nominations/"+nomination.ToString("D")+"/issuer-role";
        var planUrl=root+"/"+own.ToString("D")+"/employee-plans";
        var planGrant=root+"/"+own.ToString("D")+"/staff-nominations/"+nomination.ToString("D")+"/plan-access";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(planUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PutAsync(planGrant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(statusUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(issueUrl,null)).StatusCode);
        using var director=enabled.CreateClient();
        director.DefaultRequestHeaders.Add("X-Test-Subject",managerSubject.ToString("D"));
        Assert.Equal(HttpStatusCode.OK,(await director.GetAsync(statusUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await director.PutAsync(planGrant,null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await director.PostAsync(root+"/"+other.ToString("D")+"/staff-nominations/"+nomination.ToString("D")+"/issuer-role",null)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await director.PostAsync(issueUrl,null)).StatusCode);
        Assert.Equal(1,provider.Writes);
        Assert.Equal(HttpStatusCode.Conflict,(await director.PostAsync(issueUrl,null)).StatusCode);
        Assert.Equal(1,provider.Writes);
        provider.Assigned=true;
        Assert.Equal(HttpStatusCode.NoContent,(await director.PostAsync(issueUrl,null)).StatusCode);
        Assert.Equal(1,provider.Writes);
        await using(var planDb=new CharkhooneDbContext(new DbContextOptionsBuilder<CharkhooneDbContext>().UseNpgsql(isolated.Factory.ConnectionString).Options))
        {
            var now=DateTimeOffset.UtcNow;
            if(kind==CentralPartnerKind.Bank)
            {
                await planDb.Database.ExecuteSqlInterpolatedAsync($"""
                 INSERT INTO central_bank_read_summary_grants ("NominationId","Capability","Subject","BankId","AuthorizedBy","AuthorizedAtUtc")
                 SELECT n."Id",'summary',u."OidcSubject",b."BankId",n."NominatedBy",{now}
                 FROM central_bank_manager_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_bank_directory b ON b."Id"=n."PartnerId" WHERE b."Id"={own};
                 INSERT INTO central_bank_plan_authoring_grants ("NominationId","Subject","BankId","AuthorizedBy","AuthorizedAtUtc")
                 SELECT n."Id",u."OidcSubject",b."BankId",n."NominatedBy",{now}
                 FROM central_bank_manager_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_bank_directory b ON b."Id"=n."PartnerId" WHERE b."Id"={own};
                 """);
            }
            else await planDb.Database.ExecuteSqlInterpolatedAsync($"""
                 INSERT INTO central_organization_read_grants ("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc")
                 SELECT n."Id",u."OidcSubject",n."NominatedBy",{now} FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId" WHERE n."PartnerId"={own}
                 """);
            var bankKey=await planDb.Database.SqlQuery<string>($"""SELECT "BankId" AS "Value" FROM central_bank_directory WHERE "Id"={own}""").SingleAsync();
            var foreignBank=kind==CentralPartnerKind.Bank?await planDb.Database.SqlQuery<string>($"""SELECT "BankId" AS "Value" FROM central_bank_directory WHERE "Id"={other}""").SingleAsync():bankKey;
            BankLoanPlanVersionRow Plan(string title,string bank,Guid org,BankLoanPlanStatus state)
            {
                var id=Guid.NewGuid();
                return new(){Id=id,PlanId=Guid.NewGuid(),Version="v1",BankId=bank,Title=title,InterestTerms="Fixture terms",
                    Scope=kind==CentralPartnerKind.Bank?BankLoanPlanScope.Public:BankLoanPlanScope.Organizational,Status=state,TermMonths=12,CreatedAtUtc=now,
                    AllowedOrganizations=kind==CentralPartnerKind.Bank?[]:[new(){PlanVersionId=id,OrganizationId=org}]};
            }
            var ownPlan=Plan("Own employee plan",bankKey,own,BankLoanPlanStatus.Published);
            var foreignPlan=Plan("Foreign employee plan",foreignBank,other,BankLoanPlanStatus.Published);
            var draftPlan=Plan("Draft employee plan",bankKey,own,BankLoanPlanStatus.Draft);
            planDb.BankLoanPlanVersions.AddRange(ownPlan,foreignPlan,draftPlan);
            await planDb.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(planGrant,null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(planGrant,null)).StatusCode);
            var allowed=await client.GetAsync(planUrl);Assert.Equal(HttpStatusCode.OK,allowed.StatusCode);Assert.True(allowed.Headers.CacheControl!.NoStore);
            var payload=await allowed.Content.ReadAsStringAsync();
            Assert.Contains("Own employee plan",payload);Assert.DoesNotContain("Foreign employee plan",payload);Assert.DoesNotContain("Draft employee plan",payload);
            var stem=root+"/"+own.ToString("D");var grantStem=stem+"/staff-nominations/"+nomination.ToString("D");
            var user=Guid.NewGuid();var outsideUser=Guid.NewGuid();
            planDb.Users.AddRange(new UserRow{Id=user,OidcSubject=Guid.NewGuid().ToString("D"),CreatedAtUtc=now},new UserRow{Id=outsideUser,OidcSubject=Guid.NewGuid().ToString("D"),CreatedAtUtc=now});
            await planDb.SaveChangesAsync();
            if(kind==CentralPartnerKind.Bank)
            {
                var requestUrl=stem+"/employee-requests";var requestGrant=grantStem+"/request-access";
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(requestUrl)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await director.PutAsync(requestGrant,null)).StatusCode);
                await planDb.Database.ExecuteSqlInterpolatedAsync($"""
                 INSERT INTO central_bank_read_summary_grants ("NominationId","Capability","Subject","BankId","AuthorizedBy","AuthorizedAtUtc")
                 SELECT n."Id",'request-references',u."OidcSubject",b."BankId",n."NominatedBy",{now}
                 FROM central_bank_manager_nominations n JOIN users u ON u."Id"=n."UserId" JOIN central_bank_directory b ON b."Id"=n."PartnerId" WHERE b."Id"={own}
                 """);
                CreditApplicationRow App(Guid id,Guid owner,BankLoanPlanVersionRow plan,CreditApplicationStatus status)=>new(){Id=id,ApplicantUserId=owner,BankLoanPlanId=plan.PlanId,BankLoanPlanVersion=plan.Version,Status=status,CreatedAtUtc=now,UpdatedAtUtc=now};
                var ownCase=Guid.NewGuid();var foreignCase=Guid.NewGuid();var earlyCase=Guid.NewGuid();
                planDb.CreditApplications.AddRange(App(ownCase,user,ownPlan,CreditApplicationStatus.BankApprovalPending),App(foreignCase,outsideUser,foreignPlan,CreditApplicationStatus.BankApprovalPending),App(earlyCase,user,ownPlan,CreditApplicationStatus.PlanSelectionPending));
                await planDb.SaveChangesAsync();
                Assert.Equal(HttpStatusCode.Forbidden,(await client.PutAsync(requestGrant,null)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(requestGrant,null)).StatusCode);
                var requestResponse=await client.GetAsync(requestUrl);Assert.Equal(HttpStatusCode.OK,requestResponse.StatusCode);
                var requestPayload=await requestResponse.Content.ReadAsStringAsync();
                Assert.Contains(ownCase.ToString("D"),requestPayload);Assert.DoesNotContain(foreignCase.ToString("D"),requestPayload);Assert.DoesNotContain(earlyCase.ToString("D"),requestPayload);
                Assert.DoesNotContain(user.ToString("D"),requestPayload);Assert.True(requestResponse.Headers.CacheControl!.NoStore);
                Assert.Equal(HttpStatusCode.NoContent,(await director.PostAsync(requestGrant+"/revoke",null)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(requestUrl)).StatusCode);
                Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(planUrl)).StatusCode);
            }
            else
            {
                var rosterUrl=stem+"/employee-roster";var rosterGrant=grantStem+"/roster-access";
                var caseUrl=stem+"/employee-cases";var caseGrant=grantStem+"/case-access";
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(rosterUrl)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(caseUrl)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await director.PutAsync(rosterGrant,null)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await director.PutAsync(caseGrant,null)).StatusCode);
                await planDb.Database.ExecuteSqlInterpolatedAsync($"""
                  INSERT INTO central_organization_beneficiary_grants ("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc")
                    SELECT n."Id",u."OidcSubject",n."NominatedBy",{now} FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId" WHERE n."PartnerId"={own};
                  INSERT INTO organization_plan_acceptance_grants ("NominationId","Subject","AuthorizedBy","AuthorizedAtUtc")
                    SELECT n."Id",u."OidcSubject",n."NominatedBy",{now} FROM central_organization_manager_nominations n JOIN users u ON u."Id"=n."UserId" WHERE n."PartnerId"={own};
                  """);
                var rosterId=Guid.NewGuid();var otherRoster=Guid.NewGuid();var appId=Guid.NewGuid();var consent=Guid.NewGuid();var acceptance=Guid.NewGuid();var caseId=Guid.NewGuid();
                var actorId=await planDb.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM users WHERE "OidcSubject"={managerSubject.ToString("D")}""").SingleAsync();
                planDb.CreditApplications.Add(new CreditApplicationRow{Id=appId,ApplicantUserId=user,Status=CreditApplicationStatus.PlanSelectionPending,CreatedAtUtc=now,UpdatedAtUtc=now});await planDb.SaveChangesAsync();
                await planDb.Database.ExecuteSqlInterpolatedAsync($"""
                  INSERT INTO organization_beneficiary_roster ("Id","OrganizationId","NationalDigest","LastFour","AddedBy","AddedAtUtc","FirstName","LastName")
                    VALUES ({rosterId},{own},{new byte[32]},'1234',{actorId},{now},'مریم','آزمون'),({otherRoster},{other},{new byte[32]},'9876',{actorId},{now},'نام','خصوصی');
                  INSERT INTO organization_beneficiary_account_consents ("Id","RosterId","UserId","ProfileUpdatedAtUtc","VerifiedUntilUtc","ConsentedAtUtc")
                    VALUES ({consent},{rosterId},{user},{now},{now.AddDays(1)},{now});
                  INSERT INTO organization_plan_acceptances ("Id","OrganizationId","PlanVersionId","OrganizationShareBps","AcceptedNominationId","AcceptedBy","AcceptedAtUtc")
                    SELECT {acceptance},{own},{ownPlan.Id},2500,n."Id",{actorId},{now} FROM central_organization_manager_nominations n WHERE n."PartnerId"={own};
                  INSERT INTO organization_case_plan_consents ("Id","ApplicationId","ApplicantUserId","OrganizationId","PlanVersionId","AcceptanceId","AccountConsentId","RosterId","OrganizationShareBps","TenantShareBps","ConsentedAtUtc")
                    VALUES ({caseId},{appId},{user},{own},{ownPlan.Id},{acceptance},{consent},{rosterId},2500,7500,{now});
                  """);
                Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(rosterGrant,null)).StatusCode);
                var registrationUrl=stem+"/employee-beneficiaries";var registerGrant=grantStem+"/roster-register-access";
                var registrationStatus=stem+"/employee-roster-register";
                object member=new{nationalId="0071234561",firstName="مریم",lastName="احمدی",mobile="09121234567",confirm=true};
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(registrationStatus)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync(registrationUrl,member)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync(stem+"/beneficiaries",member)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(registerGrant,null)).StatusCode);
                Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(registrationStatus)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(registrationUrl,member)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent,(await client.PostAsJsonAsync(registrationUrl,member)).StatusCode);
                var employeeId=await planDb.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM users WHERE "OidcSubject"={subject.ToString("D")}""").SingleAsync();
                Assert.Equal(1,await planDb.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM organization_beneficiary_roster WHERE "OrganizationId"={own} AND "AddedBy"={employeeId}""").SingleAsync());
                var bulkMember=new{nationalId="0071234561",firstName="مریم",lastName="احمدی",mobile="09121234567"};
                Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync(registrationUrl+"/bulk",new{members=new[]{bulkMember},confirm=true})).StatusCode);
                Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(registrationUrl+"/bulk",new{members=new[]{new{nationalId="0071234561",firstName="علی",lastName="احمدی",mobile="09121234567"}},confirm=true})).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync(root+"/"+other.ToString("D")+"/employee-beneficiaries",member)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent,(await director.PostAsync(registerGrant+"/revoke",null)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync(registrationUrl,member)).StatusCode);

                var roster=await client.GetAsync(rosterUrl);Assert.Equal(HttpStatusCode.OK,roster.StatusCode);
                var rosterJson=await roster.Content.ReadAsStringAsync();
                Assert.Contains("1234",rosterJson);Assert.DoesNotContain("9876",rosterJson);Assert.DoesNotContain("nationalDigest",rosterJson);Assert.DoesNotContain(user.ToString("D"),rosterJson);
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(caseUrl)).StatusCode);
                Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(caseGrant,null)).StatusCode);
                var cases=await client.GetAsync(caseUrl);Assert.Equal(HttpStatusCode.OK,cases.StatusCode);
                var casesJson=await cases.Content.ReadAsStringAsync();Assert.Contains(caseId.ToString("D"),casesJson);Assert.DoesNotContain(appId.ToString("D"),casesJson);Assert.DoesNotContain(user.ToString("D"),casesJson);
                // Withdraw account consent: staff must stop observing this case even with a still-valid employee grant.
                await planDb.Database.ExecuteSqlInterpolatedAsync($"""UPDATE organization_beneficiary_account_consents SET "RevokedAtUtc"={now} WHERE "Id"={consent}""");
                Assert.DoesNotContain(caseId.ToString("D"),await client.GetStringAsync(caseUrl));
                Assert.Equal(HttpStatusCode.NoContent,(await director.PostAsync(rosterGrant+"/revoke",null)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(rosterUrl)).StatusCode);
                Assert.Equal(HttpStatusCode.OK,(await client.GetAsync(planUrl)).StatusCode);
            }

            Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(root+"/"+other.ToString("D")+"/employee-plans")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await director.PostAsync(planGrant+"/revoke",null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(planUrl)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,(await director.PutAsync(planGrant,null)).StatusCode);
            if(kind==CentralPartnerKind.Bank)await planDb.Database.ExecuteSqlInterpolatedAsync($"""
               UPDATE central_bank_plan_authoring_grants SET "RevokedBy"="AuthorizedBy","RevokedAtUtc"={now} WHERE "BankId"={bankKey}
               """);
            else await planDb.Database.ExecuteSqlInterpolatedAsync($"""
               UPDATE central_organization_read_grants SET "RevokedBy"="AuthorizedBy","RevokedAtUtc"={now}
               WHERE "NominationId" IN (SELECT "Id" FROM central_organization_manager_nominations WHERE "PartnerId"={own})
               """);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(planUrl)).StatusCode);
        }
        await revoke();
        Assert.Equal(HttpStatusCode.NotFound,(await director.PostAsync(issueUrl,null)).StatusCode);
        Assert.Equal(1,provider.Writes);
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(root+"/"+own.ToString("D")+"/employee-overview")).StatusCode);
    }
    private sealed class ScopedEmployeeClaims(Guid subject,string role,string mobile,Guid managerSubject,string managerRole,string managerMobile):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p){
            if(p.Identity is ClaimsIdentity identity&&p.FindFirstValue("sub")==subject.ToString("D")&&!p.HasClaim("charkhoone_roles",role)){
                identity.AddClaim(new Claim("charkhoone_roles",role));
                identity.AddClaim(new Claim("phone_number",mobile));identity.AddClaim(new Claim("phone_number_verified","true"));
            }
            if(p.Identity is ClaimsIdentity director&&p.FindFirstValue("sub")==managerSubject.ToString("D")&&!p.HasClaim("charkhoone_roles",managerRole)){
                director.AddClaim(new Claim("charkhoone_roles",managerRole));
                director.AddClaim(new Claim("phone_number",managerMobile));director.AddClaim(new Claim("phone_number_verified","true"));
            }
            return Task.FromResult(p);
        }
    }
    private sealed class EmployeeClaims(Guid subject,string mobile,Guid manager,string managerMobile):IClaimsTransformation
    {
        public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal p){
            if(p.Identity is ClaimsIdentity identity&&p.FindFirstValue("sub")==subject.ToString("D")&&!p.HasClaim("charkhoone_roles","brokerage-staff")){
                identity.AddClaim(new Claim("charkhoone_roles","brokerage-staff"));
                identity.AddClaim(new Claim("phone_number",mobile));identity.AddClaim(new Claim("phone_number_verified","true"));
            }
            if(p.Identity is ClaimsIdentity director&&p.FindFirstValue("sub")==manager.ToString("D")&&!p.HasClaim("charkhoone_roles","brokerage-staff-manager")){
                director.AddClaim(new Claim("charkhoone_roles","brokerage-staff-manager"));
                director.AddClaim(new Claim("phone_number",managerMobile));director.AddClaim(new Claim("phone_number_verified","true"));
            }
            return Task.FromResult(p);
        }
    }
}
