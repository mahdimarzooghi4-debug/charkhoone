using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Payments;

// Computes the approved basis from the immutable interest schedule, not from
// principal, tenant collection, owner rent or a supplied amount. A caller must
// have selected the exact partner revenue agreement. This quote cannot execute
// a transfer or recognize revenue without confirmed funds/accounting evidence.
public static class BankInterestRevenueQuote
{
    public sealed record Quote(Guid ContractId,int Month,Guid BankPartnerId,Guid AgreementId,
        string ContractReference,DateOnly EligiblePaymentDate,decimal RatePercent,
        decimal GrossInterestRial,decimal CharKhooneShareRial,decimal NetBankInterestRial);
    public sealed class AgreementRow
    {
        public Guid Id {get;set;}
        public Guid BankDirectoryId {get;set;}
        public string ContractReference {get;set;}="";
        public decimal RatePercent {get;set;}
        public DateOnly StartsOn {get;set;}
        public DateOnly? EndsOn {get;set;}
    }

    // A linked plan must not fall through to the legacy gross-bank remittance
    // path while its separate net-payment and retention journal are not enabled.
    public static Task<bool> HasBindingAsync(CharkhooneDbContext db,Guid contractId,CancellationToken ct=default)=>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.lease_contracts c JOIN public.bank_loan_plan_versions v
              ON v."PlanId"=c."BankLoanPlanId" AND v."Version"=c."BankLoanPlanVersion"
              JOIN public.bank_plan_revenue_agreement_bindings b ON b."PlanVersionId"=v."Id"
              WHERE c."Id"={contractId}) AS "Value"
            """).SingleAsync(ct);

    public static async Task<Quote?> ReadForContractAsync(CharkhooneDbContext db,Guid contractId,int month,CancellationToken ct=default)
    {
        if(contractId==Guid.Empty||month is <1 or >12)return null;
        var binding=await BankPlanBrokerageBinding.ReadForContractAsync(db,contractId,ct);
        if(binding is null)return null;
        var agreementId=await db.Database.SqlQuery<Guid?>($"""
            SELECT "AgreementId" AS "Value" FROM public.bank_plan_revenue_agreement_bindings
            WHERE "PlanVersionId"={binding.PlanVersionId} AND "BankPartnerId"={binding.BankPartnerId}
            """).SingleOrDefaultAsync(ct);
        return agreementId is Guid ag?await ReadAsync(db,contractId,month,ag,ct):null;
    }

    public static async Task<Quote?> ReadAsync(CharkhooneDbContext db,Guid contractId,int month,Guid agreementId,
        CancellationToken ct=default)
    {
        if(contractId==Guid.Empty||agreementId==Guid.Empty||month is <1 or >12)return null;
        var binding=await BankPlanBrokerageBinding.ReadForContractAsync(db,contractId,ct);
        if(binding is null)return null;
        var due=await db.LeaseContractScheduleMonths.AsNoTracking().SingleOrDefaultAsync(
            x=>x.ContractId==contractId&&x.ContractMonthNumber==month,ct);
        if(due is null)return null;
        var basisDate=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(due.DueAtUtc,TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran")).DateTime);
        var agreement=await db.Database.SqlQuery<AgreementRow>($"""
            SELECT "Id","BankDirectoryId","ContractReference","RatePercent","StartsOn","EndsOn"
            FROM public.partner_revenue_agreements
            WHERE "Id"={agreementId} AND "BankDirectoryId"={binding.BankPartnerId} AND "BrokerageId" IS NULL
            """).SingleOrDefaultAsync(ct);
        if(agreement is null||basisDate<agreement.StartsOn||agreement.EndsOn is {} end&&basisDate>end)return null;
        var split=BankPlanFinancialPolicy.SplitBankInterest(due.BankInterestRial,agreement.RatePercent);
        return new(contractId,month,binding.BankPartnerId,agreement.Id,agreement.ContractReference,basisDate,
            agreement.RatePercent,split.GrossInterestRial,split.CharKhooneShareRial,split.BankNetInterestRial);
    }
}
