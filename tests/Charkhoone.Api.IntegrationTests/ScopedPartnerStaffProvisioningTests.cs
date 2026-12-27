using Charkhoone.Infrastructure.Partners;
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
        await Activate(request,subject,manager);
        Assert.Null(await provisioning.FindActivatedPartnerManagerMobileAsync(subject,"bank-manager",default));
        Assert.Empty((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true))!.Candidates!);
        db.Users.Add(new UserRow{Id=target,OidcSubject=subject.ToString("D"),CreatedAtUtc=now});await db.SaveChangesAsync();
        var ready=Assert.Single((await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true))!.Candidates!);
        Assert.Equal(request,ready.Id);Assert.Equal("مریم احمدی",ready.DisplayName);Assert.Equal("0001",ready.MobileSuffix);
        Assert.Equal(StaffNominationOutcome.Conflict,(await staff.NominateAsync(CentralPartnerKind.Organization,same,Guid.NewGuid(),target,admin,now,default)).Outcome);
        Assert.Equal(StaffNominationOutcome.Conflict,(await staff.NominateAsync(CentralPartnerKind.Bank,other,Guid.NewGuid(),target,admin,now,default)).Outcome);
        Assert.Equal(NominationOutcome.Conflict,(await directors.NominateAsync(CentralPartnerKind.Bank,same,Guid.NewGuid(),target,admin,now,default)).Outcome);
        var nomination=Guid.NewGuid();
        Assert.Equal(StaffNominationOutcome.Created,(await staff.NominateAsync(CentralPartnerKind.Bank,same,nomination,Guid.Empty,manager,now,default,delegated,request,true)).Outcome);
        var list=await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true);
        Assert.Empty(list!.Candidates!);Assert.Equal("مریم احمدی",Assert.Single(list.Items).DisplayName);
        Assert.Equal(StaffNominationOutcome.Existing,(await staff.CancelAsync(CentralPartnerKind.Bank,same,nomination,manager,now,default,delegated)).Outcome);
        Assert.Equal(NominationOutcome.Existing,await grants.RevokeAsync(CentralPartnerKind.Bank,same,approval,admin,now,default));
        Assert.Equal("missing",(await Admit(Guid.NewGuid(),"bank-staff",same,manager,"09120000002","علی احمدی",delegated,delegated.VerifiedMobile)).Outcome);
        Assert.Null(await staff.WorkspaceAsync(CentralPartnerKind.Bank,same,1,25,delegated,default,true));
    }
}
