using System.Data;
using System.Security.Claims;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

public static class CustomerPropertyEndpoints
{
    public static RouteGroupBuilder MapCustomerPropertyEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/customer/properties", ReadAsync).RequireAuthorization();
        return api;
    }

    private static async Task<IResult> ReadAsync(ClaimsPrincipal principal, IUserIdentityLookup lookup,
        CharkhooneDbContext db, CancellationToken ct, int page = 1, int pageSize = 20)
    {
        if (page is < 1 or > 10000 || pageSize is < 1 or > 25)
            return Results.BadRequest(new { code = "invalid_pagination" });
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject)) return Results.Unauthorized();
        var user = await lookup.FindInternalUserIdAsync(subject, ct);
        if (user is null) return Results.Forbid();
        var id = user.Value;
        // A property association is evidence from the user's own persisted lease,
        // not an independent ownership registry or a claim about a property address.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var scoped = db.LeaseContracts.AsNoTracking().Where(c => c.PropertyId != Guid.Empty &&
            (c.OwnerUserId == id || c.TenantUserId == id));
        var pageKeys = await scoped.GroupBy(c => c.PropertyId)
            .Select(g => new { PropertyId = g.Key, Updated = g.Max(c => c.UpdatedAtUtc) })
            .OrderByDescending(x => x.Updated).ThenBy(x => x.PropertyId)
            .Skip((page - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        var rows = new List<CustomerPropertyItem>();
        foreach (var key in pageKeys.Take(pageSize))
        {
            // Bounded (at most 25) indexed lookups, restricted to the same user's
            // contracts, and deterministic on equal timestamps.
            var c = await scoped.Where(x => x.PropertyId == key.PropertyId)
                .OrderByDescending(x => x.UpdatedAtUtc).ThenByDescending(x => x.Id).FirstAsync(ct);
            rows.Add(new(c.PropertyId, c.Id, c.TenantUserId == id ? "Tenant" : "Owner",
                c.Status.ToString(), c.UpdatedAtUtc));
        }
        await tx.CommitAsync(ct);
        return Results.Ok(new CustomerPropertyPage(page, pageSize, pageKeys.Count > pageSize, rows));
    }
}
public sealed record CustomerPropertyItem(Guid PropertyId, Guid ContractId, string Role, string Status, DateTimeOffset UpdatedAtUtc);
public sealed record CustomerPropertyPage(int Page, int PageSize, bool HasMore, IReadOnlyList<CustomerPropertyItem> Items);
