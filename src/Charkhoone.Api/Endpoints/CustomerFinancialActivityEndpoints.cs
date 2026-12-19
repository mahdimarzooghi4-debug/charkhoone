using System.Globalization;
using System.Security.Claims;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Domain.Payments;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Read-only, subject-bound monthly financial instructions. No balance calculation,
// settlement mutation, provider transaction details or recipient identifiers.
public static class CustomerFinancialActivityEndpoints
{
    public static RouteGroupBuilder MapCustomerFinancialActivityEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customer/financial-activity", ReadAsync)
            .RequireAuthorization()
            .WithName("GetCustomerFinancialActivity")
            .Produces<CustomerFinancialActivityPage>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        return api;
    }

    private static async Task<IResult> ReadAsync(
        ClaimsPrincipal principal,
        IUserIdentityLookup lookup,
        CharkhooneDbContext db,
        CancellationToken ct,
        int page = 1,
        int pageSize = 25)
    {
        if (page is < 1 or > 10000 || pageSize is < 1 or > 50)
            return Results.BadRequest(new { code = "invalid_pagination" });

        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
        var userId = await lookup.FindInternalUserIdAsync(subject, ct);
        if (userId is null) return Results.Forbid();

        var id = userId.Value;
        // A tenant owes the bank-interest component; the owner's own receipt
        // is the OwnerPayment component. Never expose a bank-interest row to
        // a person just because they own the property, and never count the
        // owner component as an additional tenant debit.
        var rows = await (
            from payment in db.PaymentInstructions.AsNoTracking()
            join component in db.MonthlyObligationComponents.AsNoTracking()
                on payment.Id equals component.PaymentInstructionId
            join obligation in db.MonthlyObligations.AsNoTracking()
                on component.MonthlyObligationId equals obligation.Id
            join contract in db.LeaseContracts.AsNoTracking()
                on obligation.ContractId equals contract.Id
            where payment.ObligationId == obligation.Id &&
                ((contract.TenantUserId == id && component.Kind == MonthlyObligationComponentKind.BankInterest)
                 || (contract.OwnerUserId == id && component.Kind == MonthlyObligationComponentKind.OwnerPayment))
            orderby payment.UpdatedAtUtc descending, payment.Id descending, component.Kind
            select new
            {
                payment.Id,
                obligation.ContractId,
                obligation.ContractMonthNumber,
                component.Kind,
                payment.DueAtUtc,
                payment.AmountRial,
                payment.Status,
                payment.UpdatedAtUtc
            }).Skip((page - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);

        var items = rows.Take(pageSize).Select(row => new CustomerFinancialActivityItem(
            row.Id, row.ContractId, row.ContractMonthNumber,
            row.Kind == MonthlyObligationComponentKind.BankInterest ? "Tenant" : "Owner",
            row.Kind.ToString(), row.DueAtUtc,
            row.AmountRial.ToString("0.############################", CultureInfo.InvariantCulture),
            row.Status.ToString(), row.UpdatedAtUtc)).ToArray();
        return Results.Ok(new CustomerFinancialActivityPage(page, pageSize, rows.Count > pageSize, items));
    }
}

public sealed record CustomerFinancialActivityPage(
    int Page, int PageSize, bool HasMore, IReadOnlyList<CustomerFinancialActivityItem> Items);
public sealed record CustomerFinancialActivityItem(
    Guid PaymentInstructionId, Guid ContractId, int ContractMonthNumber,
    string Role, string Kind, DateTimeOffset DueAtUtc, string AmountRial,
    string Status, DateTimeOffset UpdatedAtUtc);
