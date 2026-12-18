using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;

namespace Charkhoone.Api.Endpoints;

public static class CentralPartnerDirectoryEndpoints
{
    public static RouteGroupBuilder MapCentralPartnerDirectoryEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/banks", ListBanksAsync);
        route.MapPut("/banks/{id:guid}", RegisterBankAsync);
        route.MapDelete("/banks/{id:guid}", DeleteBankAsync);
        route.MapGet("/banks/{id:guid}", ReadBankAsync);
        route.MapGet("/organizations", ListOrganizationsAsync);
        route.MapPut("/organizations/{id:guid}", RegisterOrganizationAsync);
        route.MapDelete("/organizations/{id:guid}", DeleteOrganizationAsync);
        route.MapGet("/organizations/{id:guid}", ReadOrganizationAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record BankRequest(string? BankId = null, string? Name = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record OrganizationRequest(string? Name);

    private static Task<Guid?> ResolveActorAsync(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct)
            : Task.FromResult<Guid?>(null);

    private static bool ValidPage(int page, int size) => page is >= 1 and <= 10000 && size is >= 1 and <= 100;
    private static bool ValidLabel(string? value, int max) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl);

    private static async Task<T?> ReadStrictAsync<T>(HttpRequest request, CancellationToken ct) where T : class
    {
        if (!request.HasJsonContentType()) return null;
        try { return await request.ReadFromJsonAsync<T>(ct); }
        catch (JsonException) { return null; }
        catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status400BadRequest) { return null; }
    }

    private static IResult Invalid() => Results.BadRequest(new { code = "partner_directory_input_invalid" });
    private static IResult MutationResult<T>(PartnerDirectoryResult<T> result) => result.Outcome switch
    {
        PartnerDirectoryOutcome.Created => Results.Json(result.Entry, statusCode: StatusCodes.Status201Created),
        PartnerDirectoryOutcome.Existing => Results.Ok(result.Entry),
        _ => Results.Conflict(new { code = "partner_directory_conflict" })
    };

    private static async Task<IResult> ListBanksAsync(int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralPartnerDirectory directory, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (!ValidPage(number, size)) return Invalid();
        var entries = await directory.ListBanksAsync((number - 1) * size, size + 1, ct);
        return Results.Ok(new { items = entries.Take(size), page = number, pageSize = size, hasMore = entries.Count > size });
    }

    private static async Task<IResult> ListOrganizationsAsync(int? page, int? pageSize, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralPartnerDirectory directory, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        var number = page ?? 1;
        var size = pageSize ?? 25;
        if (!ValidPage(number, size)) return Invalid();
        var entries = await directory.ListOrganizationsAsync((number - 1) * size, size + 1, ct);
        return Results.Ok(new { items = entries.Take(size), page = number, pageSize = size, hasMore = entries.Count > size });
    }

    private static async Task<IResult> ReadBankAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfCentralPartnerDirectory directory, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        var entry = await directory.ReadBankAsync(id, ct);
        return entry is null ? Results.NotFound() : Results.Ok(entry);
    }

    private static async Task<IResult> ReadOrganizationAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfCentralPartnerDirectory directory, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is null) return Results.Forbid();
        var entry = await directory.ReadOrganizationAsync(id, ct);
        return entry is null ? Results.NotFound() : Results.Ok(entry);
    }

    private static async Task<IResult> RegisterBankAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralPartnerDirectory directory, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        var input = await ReadStrictAsync<BankRequest>(request, ct);
        var bankId = input?.BankId;
        // Existing explicitly keyed registrations remain compatible. Name-only registration
        // creates a reserved internal key, never a provider or inferred financial identity.
        const string prefix = "central-directory:";
        var name = input?.Name?.Trim();
        if (id == Guid.Empty || !ValidLabel(name, 120) || (bankId is not null &&
            (!ValidLabel(bankId, 128) || bankId != bankId.Trim() || bankId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))))
            return Invalid();
        return MutationResult(await directory.RegisterBankAsync(id, bankId ?? prefix + id.ToString("D"), name!, actor, time.GetUtcNow(), ct));
    }

    private static async Task<IResult> RegisterOrganizationAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralPartnerDirectory directory, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        var input = await ReadStrictAsync<OrganizationRequest>(request, ct);
        var name = input?.Name?.Trim();
        if (id == Guid.Empty || !ValidLabel(name, 120)) return Invalid();
        return MutationResult(await directory.RegisterOrganizationAsync(id, name!, actor, time.GetUtcNow(), ct));
    }

    private static Task<IResult> DeleteBankAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        CharkhooneDbContext db, IConfiguration config, CancellationToken ct) =>
        DeleteAsync("banks", "CentralPartnerDirectory:BanksEnabled", id, principal, users, db, config, ct);

    private static Task<IResult> DeleteOrganizationAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        CharkhooneDbContext db, IConfiguration config, CancellationToken ct) =>
        DeleteAsync("organizations", "CentralPartnerDirectory:OrganizationsEnabled", id, principal, users, db, config, ct);

    internal static async Task<IResult> DeleteAsync(string kind, string flag, Guid id, ClaimsPrincipal principal,
        IUserIdentityLookup users, CharkhooneDbContext db, IConfiguration config, CancellationToken ct)
    {
        if (!config.GetValue<bool>(flag)) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty) return Invalid();
        return await GuardedPartnerDeletion.DeleteAsync(db, kind, id, actor, ct) switch
        {
            "deleted" => Results.NoContent(),
            "not_found" => Results.NotFound(),
            _ => Results.Conflict(new { code = "partner_has_dependencies_or_external_identity" })
        };
    }
}
