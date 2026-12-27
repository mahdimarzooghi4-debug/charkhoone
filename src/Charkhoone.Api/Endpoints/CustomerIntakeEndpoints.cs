using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.BankFunding;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Domain.CreditApplications;
using Charkhoone.Infrastructure.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Charkhoone.Infrastructure.Partners;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Api.Endpoints;
public static class CustomerIntakeEndpoints
{
    public sealed record SaveRequest(string? Role,bool Confirm,Dictionary<string,CustomerIntakeSummary.Field>? Fields);
    public sealed record AdvanceRequest(Guid Revision,bool ConfirmIdentity);
    public sealed record BankRequest(string? Revision,bool Confirm);
    public static RouteGroupBuilder MapCustomerIntakeEndpoints(this RouteGroupBuilder api)
    {
        var route=api.MapGroup("/customer/contract-intake").RequireAuthorization();
        route.MapGet("",ReadAsync);
        route.MapPost("",SaveAsync).AddEndpointFilter(RuntimeIntakeGate.NewCaseFilter).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPost("/{id:guid}/next",AdvanceAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/{id:guid}/bank-summary",ReadBankSummaryAsync);
        route.MapPost("/{id:guid}/bank-confirm",ConfirmBankAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        return api;
    }
    private static Task<Guid?> User(ClaimsPrincipal p,IUserIdentityLookup lookup,CancellationToken ct)
        => string.IsNullOrWhiteSpace(p.FindFirst("sub")?.Value)?Task.FromResult<Guid?>(null):lookup.FindInternalUserIdAsync(p.FindFirst("sub")!.Value,ct);
    private static void NoStore(HttpContext http)=>http.Response.Headers.CacheControl="no-store";
    private static object ViewOf(CreditApplicationRow app,CustomerIntakeSummary.Stored stored,Dictionary<string,CustomerIntakeSummary.Field> summary)
        => new {applicationId=app.Id,status=app.Status.ToString(),revision=stored.Revision,summary,bankConsentRecorded=stored.BankConsentRevision is not null};
    private static Task<CreditApplicationRow?> Latest(CharkhooneDbContext db,Guid user,CancellationToken ct)
        => db.CreditApplications.AsNoTracking().Where(x=>x.ApplicantUserId==user).OrderByDescending(x=>x.UpdatedAtUtc).ThenByDescending(x=>x.Id).FirstOrDefaultAsync(ct);

    private static async Task<IResult> ReadAsync(ClaimsPrincipal p,IUserIdentityLookup lookup,CharkhooneDbContext db,IConfiguration conf,HttpContext http,CancellationToken ct)
    {
        NoStore(http);var user=await User(p,lookup,ct);if(user is null)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var app=await Latest(db,user.Value,ct);
        if(app is null)return Results.Ok(new {intake=(object?)null});
        var stored=await CustomerIntakeSummary.ReadAsync(db,app.Id,ct);
        if(stored is null)return Results.Ok(new {intake=(object?)null});
        if(stored.UserId!=user)return Results.NotFound();
        var key=CustomerProfileNationalId.ReadKey(conf);if(key is null)return Results.StatusCode(503);
        try{
            var fields=CustomerIntakeSummary.Decrypt(stored,key);if(fields is null)return Results.StatusCode(503);
            return Results.Ok(new {intake=ViewOf(app,stored,fields)});
        }finally{CryptographicOperations.ZeroMemory(key);}
    }
    private static async Task<IResult> SaveAsync(SaveRequest request,ClaimsPrincipal p,IUserIdentityLookup lookup,ICreditApplicationService service,CharkhooneDbContext db,IConfiguration conf,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        NoStore(http);if(request.Role!="Tenant"||!request.Confirm||!CustomerIntakeSummary.Valid(request.Fields))return Results.BadRequest(new {code="confirmed_contract_summary_required"});
        var user=await User(p,lookup,ct);if(user is null)return Results.Forbid();
        var key=CustomerProfileNationalId.ReadKey(conf);if(key is null)return Results.StatusCode(503);
        try{
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            // Shared lock with the existing tenant draft path.
            var lockId=BitConverter.ToInt64(user.Value.ToByteArray(),0);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})",ct);
            var prior=await Latest(db,user.Value,ct);
            var id=prior?.Id??(await service.CreateDraftAsync(user.Value,clock.GetUtcNow(),ct)).Id;
            var app=await db.CreditApplications.FromSqlInterpolated($"""SELECT * FROM credit_applications WHERE "Id"={id} AND "ApplicantUserId"={user.Value} FOR UPDATE""").SingleAsync(ct);
            if(app.Status!=CreditApplicationStatus.Draft)return Results.Conflict(new {code="application_already_submitted"});
            var stored=await CustomerIntakeSummary.ReadAsync(db,id,ct);
            if(stored is not null)
            {
                if(stored.UserId!=user)return Results.NotFound();
                var existing=CustomerIntakeSummary.Decrypt(stored,key);if(existing is null)return Results.StatusCode(503);
                if(existing.Count==request.Fields!.Count&&existing.All(x=>request.Fields.TryGetValue(x.Key,out var value)&&value==x.Value))
                    return Results.Ok(new {intake=ViewOf(app,stored,existing)});
            }
            var rev=Guid.NewGuid();var encrypted=CustomerIntakeSummary.Encrypt(id,user.Value,rev,request.Fields!,key);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.customer_intake_summaries(application_id,user_id,revision,ciphertext,confirmed_at)
                VALUES({id},{user.Value},{rev},{encrypted},{clock.GetUtcNow()})
                ON CONFLICT(application_id) DO UPDATE SET revision=EXCLUDED.revision,ciphertext=EXCLUDED.ciphertext,confirmed_at=EXCLUDED.confirmed_at
                WHERE customer_intake_summaries.user_id=EXCLUDED.user_id AND customer_intake_summaries.bank_consent_revision IS NULL
                """,ct);
            var persisted=await CustomerIntakeSummary.ReadAsync(db,id,ct);
            if(persisted is null||persisted.Revision!=rev||persisted.UserId!=user)return Results.Conflict();
            await tx.CommitAsync(ct);return Results.Ok(new {intake=ViewOf(app,persisted,request.Fields!)});
        }finally{CryptographicOperations.ZeroMemory(key);}
    }
    private static async Task<IResult> AdvanceAsync(Guid id,AdvanceRequest request,ClaimsPrincipal p,IUserIdentityLookup lookup,ICreditApplicationService service,IPhoneNationalMatchService matches,CharkhooneDbContext db,IConfiguration conf,TimeProvider clock,HttpContext http,CancellationToken ct)
    {
        NoStore(http);var user=await User(p,lookup,ct);if(user is null)return Results.Forbid();
        var intake=await CustomerIntakeSummary.ReadAsync(db,id,ct);
        if(intake is null||intake.UserId!=user)return Results.NotFound();
        if(intake.Revision!=request.Revision)return Results.Conflict(new {code="summary_changed"});
        var app=await db.CreditApplications.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.ApplicantUserId==user,ct);
        if(app?.Status!=CreditApplicationStatus.Draft)return Results.Conflict(new {code="application_not_draft"});
        if(!string.Equals(p.FindFirst("phone_number_verified")?.Value,"true",StringComparison.OrdinalIgnoreCase)||string.IsNullOrWhiteSpace(p.FindFirst("phone_number")?.Value))
            return Results.Conflict(new {code="verified_phone_required"});
        var phone=p.FindFirst("phone_number")!.Value;
        var key=CustomerProfileNationalId.ReadKey(conf);if(key is null)return Results.StatusCode(503);
        try{
            if(CustomerIntakeSummary.Decrypt(intake,key) is null)return Results.StatusCode(503);
            var saved=await CustomerProfileNationalId.ReadAsync(db,user.Value,ct);
            if(saved is null)return Results.Conflict(new {code="national_id_required"});
            var national=CustomerProfileNationalId.Decrypt(user.Value,saved.Ciphertext,key);if(national is null)return Results.StatusCode(503);
            if(!await matches.IsVerifiedForPairAsync(user.Value,phone,national,ct))
            {
                if(!request.ConfirmIdentity)return Results.Conflict(new {code="identity_consent_required"});
                var result=await matches.VerifyAsync(user.Value,phone,national,clock.GetUtcNow(),ct);
                if(result.Status is not (PhoneNationalMatchProcessStatus.Verified or PhoneNationalMatchProcessStatus.AlreadyVerified))
                    return Results.Problem(statusCode:result.Status==PhoneNationalMatchProcessStatus.Mismatch?409:503,extensions:new Dictionary<string,object?>{{"code",result.Status==PhoneNationalMatchProcessStatus.Mismatch?"identity_mismatch":"identity_provider_unavailable"}});
                var current=await CustomerProfileNationalId.ReadAsync(db,user.Value,ct);
                if(current is null||CustomerProfileNationalId.Decrypt(user.Value,current.Ciphertext,key)!=national)return Results.Conflict(new {code="identity_changed"});
            }
            if(!await matches.IsVerifiedForPairAsync(user.Value,phone,national,ct))return Results.Conflict(new {code="identity_not_verified"});
            var submitted=await service.SubmitConfirmedIntakeAsync(id,user.Value,request.Revision,clock.GetUtcNow(),ct);
            if(submitted.Outcome is not (SubmitCreditApplicationOutcome.Submitted or SubmitCreditApplicationOutcome.AlreadySubmitted))return Results.Conflict(new {code="submission_changed"});
            return Results.Ok(new {applicationId=id,status=submitted.Application!.Status.ToString()});
        }finally{CryptographicOperations.ZeroMemory(key);}
    }

    private sealed record BankView(CreditApplicationRow App,CustomerIntakeSummary.Stored Intake,CreditEligibilityAssessmentRow Eligibility,LeaseContractTermsRow Terms,BankLoanPlanVersionRow Plan,string Revision);
    private static async Task<BankView?> BankRead(CharkhooneDbContext db,Guid id,Guid user,IConfiguration config,CancellationToken ct)
    {
        var intake=await CustomerIntakeSummary.ReadAsync(db,id,ct);
        var app=await db.CreditApplications.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.ApplicantUserId==user,ct);
        if(intake?.UserId!=user||app?.Status!=CreditApplicationStatus.DecisionReady||app.BankLoanPlanId is null)return null;
        var assessment=await db.CreditEligibilityAssessments.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==id,ct);
        var contract=await db.LeaseContracts.AsNoTracking().SingleOrDefaultAsync(x=>x.CreditApplicationId==id&&x.TenantUserId==user&&x.BankLoanPlanId==app.BankLoanPlanId&&x.BankLoanPlanVersion==app.BankLoanPlanVersion,ct);
        var plan=await db.BankLoanPlanVersions.AsNoTracking().SingleOrDefaultAsync(x=>x.PlanId==app.BankLoanPlanId&&x.Version==app.BankLoanPlanVersion,ct);
        if(assessment is null||assessment.Status!="Valid"||assessment.MaximumEligibleLoanRial is null||assessment.MaximumEligibleLoanRial<=0||assessment.ExternalSubGrade is null||contract is null||plan is null||plan.TermMonths!=12||(plan.StructuredDetailsJson is null&&plan.Scope!=Charkhoone.Domain.Finance.BankLoanPlanScope.Public))return null;
        var terms=await db.LeaseContractTerms.AsNoTracking().SingleOrDefaultAsync(x=>x.ContractId==contract.Id,ct);
        if(terms is null||terms.FullDepositEquivalentRial!=assessment.FullDepositEquivalentRial||assessment.MaximumEligibleLoanRial>terms.FullDepositEquivalentRial)return null;
        if(plan.StructuredDetailsJson is not null)
        {
            if(!StructuredPublicPlanPolicy.UnderwritingEnabled(config,plan))return null;
            var trusted=await StructuredPublicPlanPolicy.ReadTrustedTermsAsync(db,plan,contract,ct);
            if(trusted is null||!StructuredPublicPlanPolicy.MatchesEligibility(trusted,assessment))return null;
        }
        return new(app,intake,assessment,terms,plan,CustomerIntakeSummary.BankRevision(intake,app,assessment,terms,plan));
    }
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static async Task<IResult> ReadBankSummaryAsync(Guid id,ClaimsPrincipal p,IUserIdentityLookup lookup,CharkhooneDbContext db,BankApprovalAdapterSelection bankSelection,EfBankManualReview manualReview,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        NoStore(http);var user=await User(p,lookup,ct);if(user is null)return Results.Forbid();
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var v=await BankRead(db,id,user.Value,config,ct);if(v is null)return Results.Conflict(new {code="bank_summary_not_ready"});
        var adapter=bankSelection.ForBank(v.Plan.BankId);
        var canSend=await manualReview.CanSubmitForPlanAsync(v.Plan,v.Terms.ContractId,adapter.Provider,ct);
        return Results.Ok(new {applicationId=id,revision=v.Revision,grade=v.Eligibility.ExternalSubGrade,planTitle=v.Plan.Title,interestTerms=v.Plan.InterestTerms,termMonths=v.Plan.TermMonths,maximumEligibleLoanRial=v.Eligibility.MaximumEligibleLoanRial!.Value.ToString("0",Inv),fullDepositRial=v.Terms.FullDepositEquivalentRial.ToString("0",Inv),estimatedContributionRial=(v.Terms.FullDepositEquivalentRial-v.Eligibility.MaximumEligibleLoanRial.Value).ToString("0",Inv),canSend,consentRecorded=v.Intake.BankConsentRevision==v.Revision});
    }
    private static async Task<IResult> ConfirmBankAsync(Guid id,BankRequest request,ClaimsPrincipal p,IUserIdentityLookup lookup,CharkhooneDbContext db,BankApprovalAdapterSelection bankSelection,EfBankManualReview manualReview,IBankFundingService funding,TimeProvider clock,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        NoStore(http);if(!request.Confirm||string.IsNullOrEmpty(request.Revision))return Results.BadRequest(new {code="explicit_bank_consent_required"});
        var user=await User(p,lookup,ct);if(user is null)return Results.Forbid();
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            var locked=await db.CreditApplications.FromSqlInterpolated($"""SELECT * FROM credit_applications WHERE "Id"={id} AND "ApplicantUserId"={user.Value} FOR UPDATE""").SingleOrDefaultAsync(ct);
            if(locked is null)return Results.NotFound();
            var view=await BankRead(db,id,user.Value,config,ct);
            if(view is null||view.Revision!=request.Revision)return Results.Conflict(new {code="bank_summary_changed"});
            var adapter=bankSelection.ForBank(view.Plan.BankId);
            if(!await manualReview.CanSubmitForPlanAsync(view.Plan,view.Terms.ContractId,adapter.Provider,ct))return Results.Problem(statusCode:503,extensions:new Dictionary<string,object?>{{"code","bank_provider_unavailable"}});
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE public.customer_intake_summaries SET bank_consent_revision={view.Revision},bank_consent_at={clock.GetUtcNow()} WHERE application_id={id} AND user_id={user.Value}""",ct);
            await tx.CommitAsync(ct);
        }
        var result=await funding.ProcessAsync(id,user.Value,clock.GetUtcNow(),ct);
        if(result.Outcome is ProcessBankFundingOutcome.NotFound or ProcessBankFundingOutcome.InvalidState or ProcessBankFundingOutcome.Conflict)
            return Results.Conflict(new {code="bank_submission_not_confirmed"});
        return Results.Ok(new {applicationId=id,status=result.Funding?.ApplicationStatus.ToString(),outcome=result.Outcome.ToString()});
    }
}
