using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Charkhoone.Infrastructure.Payments;

public sealed record BoundInitialContributionCandidate(Guid AllocationId,Guid ContractId,Guid BrokerageId,string AmountRial,
    Guid? RequestId,string State);

// No form-supplied amount, counterparty, provider, verified account, or payment approval.
public sealed class EfBoundInitialContributionRequests(CharkhooneDbContext db,IConfiguration config,EfBankManualReview review,TimeProvider clock)
{
    internal static Guid RequestId(Guid allocation,string purpose)=>Guid.ParseExact(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"ck-bound-initial-contribution-v1:{allocation:D}:{purpose}")).AsSpan(0,16)),"N");
    private sealed class Request
    {
        public Guid Id{get;set;}public Guid FundingAllocationId{get;set;}public Guid ContractId{get;set;}
        public Guid MembershipUsageId{get;set;}public Guid TenantUserId{get;set;}public Guid BrokerageId{get;set;}
        public Guid? CollectionRequestId{get;set;}public Guid? SettlementPartyId{get;set;}public Guid RequestedBy{get;set;}
        public decimal AmountRial{get;set;}public string Purpose{get;set;}="";
    }
    private sealed class Receipt
    {
        public Guid RequestId{get;set;}public Guid DestinationPartyId{get;set;}
        public DateTimeOffset ConfirmedAtUtc{get;set;}public decimal AmountRial{get;set;}
    }
    public async Task<BoundInitialContributionCandidate?> ReadOrRequestAsync(Guid applicationId,Guid actor,bool placement,bool request,CancellationToken ct)
    {
        if(actor==Guid.Empty||!BoundInitialContributionPolicy.Enabled(config))return null;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var selected=await BoundInitialContributionPolicy.ReadApprovedCaseAsync(db,config,review,applicationId,placement?null:actor,ct);
        if(selected is null)return null;
        var membership=await BoundInitialContributionPolicy.ValidMembershipUsageAsync(db,selected,ct);
        if(membership is null)return null;
        var allocation=selected.Allocation;
        var purpose=placement?"BrokeragePlacement":"TenantContribution";
        var id=RequestId(allocation.Id,purpose);
        Guid? collectionId=null,settlement=null;
        if(placement)
        {
            collectionId=RequestId(allocation.Id,"TenantContribution");
            var receipt=await db.Database.SqlQuery<Receipt>($"""
                SELECT "RequestId","DestinationPartyId","ConfirmedAtUtc","AmountRial"
                FROM public.bound_initial_contribution_receipts WHERE "RequestId"={collectionId.Value} AND "Purpose"='TenantContribution'
                  AND "FundingAllocationId"={allocation.Id} AND "ContractId"={selected.Contract.Id} AND "AmountRial"={allocation.TenantContributionRial}
                """).SingleOrDefaultAsync(ct);
            if(receipt is null||receipt.DestinationPartyId==Guid.Empty||receipt.ConfirmedAtUtc>clock.GetUtcNow())return null;
            settlement=receipt.DestinationPartyId;
        }
        var existing=await db.Database.SqlQuery<Request>($"""
            SELECT "Id","FundingAllocationId","ContractId","MembershipUsageId","TenantUserId","BrokerageId","CollectionRequestId",
                "SettlementPartyId","RequestedBy","Purpose","AmountRial" FROM public.bound_initial_contribution_requests
            WHERE "FundingAllocationId"={allocation.Id} AND "Purpose"={purpose}
            """).SingleOrDefaultAsync(ct);
        if(existing is not null&&(existing.Id!=id||existing.ContractId!=selected.Contract.Id||existing.MembershipUsageId!=membership.Value||
            existing.TenantUserId!=selected.Application.ApplicantUserId||existing.BrokerageId!=selected.Destination.BrokerageId||
            existing.AmountRial!=allocation.TenantContributionRial||existing.CollectionRequestId!=collectionId||existing.SettlementPartyId!=settlement))return null;
        if(existing is null&&await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_claim_keys c WHERE c."ContractId"={selected.Contract.Id} AND c."Purpose"={purpose}) AS "Value"
            """).SingleAsync(ct))return null;
        if(existing is null&&request)
        {
            var now=clock.GetUtcNow();
            var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.bound_initial_contribution_requests
                  ("Id","Purpose","FundingAllocationId","BankApprovalId","ApplicationId","ContractId","PlanVersionId","TenantUserId","BankPartnerId",
                   "BrokerageId","RelationshipId","MembershipUsageId","AmountRial","CollectionRequestId","SettlementPartyId","RequestedBy","RequestedAtUtc")
                VALUES({id},{purpose},{allocation.Id},{selected.Approval.Id},{selected.Application.Id},{selected.Contract.Id},{selected.Plan.Id},
                  {selected.Application.ApplicantUserId},{selected.Destination.BankPartnerId},{selected.Destination.BrokerageId},{selected.Destination.RelationshipId},
                  {membership.Value},{allocation.TenantContributionRial},{collectionId},{settlement},{actor},{now}) ON CONFLICT DO NOTHING
                """,ct);
            if(inserted!=1)return null;
            db.AuditEvents.Add(new AuditEventRow{Id=Guid.NewGuid(),AggregateType="BoundInitialContributionRequest",AggregateId=id,
                ActorId=$"user:{actor:D}",Action=placement?"initial_brokerage_placement_requested":"tenant_contribution_payment_requested",
                Reason="Exact pending semantic initial contribution leg, no financial execution.",OccurredAtUtc=now});
            await db.SaveChangesAsync(ct);
        }
        var captured=existing is not null||request;
        if(captured&&!await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_requests q WHERE q."Id"={id}
               AND public.bound_initial_contribution_request_is_current(q)) AS "Value"
            """).SingleAsync(ct))return null;
        var paid=captured&&await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM public.bound_initial_contribution_receipts e WHERE e."RequestId"={id}) AS "Value"
            """).SingleAsync(ct);
        await tx.CommitAsync(ct);
        return new(allocation.Id,selected.Contract.Id,selected.Destination.BrokerageId,
            allocation.TenantContributionRial.ToString("0",CultureInfo.InvariantCulture),captured?id:null,
            paid?"PaymentConfirmed":captured?"PaymentRequested":"ReadyToRequest");
    }
}
