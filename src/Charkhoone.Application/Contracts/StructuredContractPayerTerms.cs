using Charkhoone.Domain.Finance;

namespace Charkhoone.Application.Contracts;

/// <summary>Exact immutable selection identity, not lender approval or a monetary quote.</summary>
public sealed record StructuredPropertyContractSelection(
    Guid ApplicationId, Guid ApplicantUserId, Guid PlanVersionId, Guid PlanId, string PlanVersion,
    Guid BankPartnerId, string BankId, Guid BrokerageId, Guid RelationshipId,
    string Scope, Guid? ConsentId, Guid? OrganizationId, Guid? AcceptanceId,
    int OrganizationShareBps, int TenantShareBps, string AnnualRatePercent, int TermMonths);

/// <summary>Gross tenant contractual payment before organizational support; never owner + bank payouts.</summary>
public sealed record StructuredTenantMonthlyPaymentInput(int ContractMonthNumber, DateTimeOffset DueAtUtc, decimal TenantMonthlyPaymentRial);

public sealed record StructuredPropertyContractPayerEvidence(StructuredPropertyContractSelection Selection,
    string PayerTermsReference, IReadOnlyList<StructuredTenantMonthlyPaymentInput> TenantMonthlyPayments);

public sealed record StructuredContractPayerTermsInput(StructuredPropertyContractSelection Selection,
    string PayerTermsReference, string EvidenceProvider, IReadOnlyList<StructuredTenantMonthlyPaymentInput> TenantMonthlyPayments);

public sealed record StructuredContractPayerMonthSnapshot(int ContractMonthNumber, DateTimeOffset DueAtUtc,
    decimal TenantMonthlyPaymentRial, decimal OrganizationPaymentRial, decimal TenantPaymentRial);

public sealed record StructuredContractPayerTermsSnapshot(StructuredPropertyContractSelection Selection,
    string PayerTermsReference, string EvidenceProvider, IReadOnlyList<StructuredContractPayerMonthSnapshot> Months);

public static class StructuredContractPayerTermsPolicy
{
    private static bool Text(string? value,int maximum)=>value is { Length: >0 }&&value.Length<=maximum&&
        value==value.Trim()&&!string.IsNullOrWhiteSpace(value)&&!value.Any(char.IsControl);

    public static bool ValidSelection(StructuredPropertyContractSelection? s)
    {
        if(s is null||s.ApplicationId==Guid.Empty||s.ApplicantUserId==Guid.Empty||s.PlanVersionId==Guid.Empty||s.PlanId==Guid.Empty||
            s.BankPartnerId==Guid.Empty||s.BrokerageId==Guid.Empty||s.RelationshipId==Guid.Empty||!Text(s.PlanVersion,64)||!Text(s.BankId,128)||
            s.TermMonths!=12||s.OrganizationShareBps is <0 or >10000||s.TenantShareBps!=10000-s.OrganizationShareBps||
            !Text(s.AnnualRatePercent,8)||!decimal.TryParse(s.AnnualRatePercent,System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture,out var rate)||rate is <0 or >100||rate.ToString("0.####",System.Globalization.CultureInfo.InvariantCulture)!=s.AnnualRatePercent)return false;
        return s.Scope switch {
            "Public"=>s.ConsentId is null&&s.OrganizationId is null&&s.AcceptanceId is null&&s.OrganizationShareBps==0,
            "Organizational"=>s.ConsentId.HasValue&&s.ConsentId.Value!=Guid.Empty&&s.OrganizationId.HasValue&&s.OrganizationId.Value!=Guid.Empty&&s.AcceptanceId.HasValue&&s.AcceptanceId.Value!=Guid.Empty,
            _=>false
        };
    }

    /// <summary>Apply only the existing exact floor/remainder policy to the provided authoritative total.</summary>
    public static StructuredContractPayerTermsSnapshot? Capture(StructuredContractPayerTermsInput? input,
        IReadOnlyList<LeaseContractScheduleMonthInput>? schedule)
    {
        if(input is null||!ValidSelection(input.Selection)||!Text(input.PayerTermsReference,256)||!Text(input.EvidenceProvider,128)||
            string.Equals(input.EvidenceProvider,"unavailable",StringComparison.OrdinalIgnoreCase)||string.Equals(input.EvidenceProvider,"development-mock",StringComparison.OrdinalIgnoreCase)||
            schedule is null||schedule.Count!=12||schedule.Any(x=>x is null)||
            input.TenantMonthlyPayments is null||input.TenantMonthlyPayments.Count!=12||input.TenantMonthlyPayments.Any(x=>x is null))return null;
        var ordered=schedule.OrderBy(x=>x.ContractMonthNumber).ToArray();
        var payer=input.TenantMonthlyPayments.OrderBy(x=>x.ContractMonthNumber).ToArray();
        var rows=new List<StructuredContractPayerMonthSnapshot>();
        try
        {
            for(var i=0;i<12;i++)
            {
                if(ordered[i].ContractMonthNumber!=i+1||payer[i].ContractMonthNumber!=i+1||ordered[i].DueAtUtc!=payer[i].DueAtUtc||
                    i>0&&ordered[i-1].DueAtUtc>=ordered[i].DueAtUtc)return null;
                var gross=payer[i].TenantMonthlyPaymentRial;
                var (org,tenant)=BankPlanFinancialPolicy.SplitMonthlyPayment(gross,input.Selection.OrganizationShareBps);
                rows.Add(new(i+1,ordered[i].DueAtUtc,gross,org,tenant));
            }
        }
        catch(ArgumentException){return null;}catch(OverflowException){return null;}
        return new(input.Selection,input.PayerTermsReference,input.EvidenceProvider,rows);
    }

    public static bool Matches(StructuredContractPayerTermsSnapshot? left,StructuredContractPayerTermsSnapshot? right)
        =>left is null?right is null:right is not null&&left.Selection==right.Selection&&
            left.PayerTermsReference==right.PayerTermsReference&&left.EvidenceProvider==right.EvidenceProvider&&left.Months.SequenceEqual(right.Months);
}
