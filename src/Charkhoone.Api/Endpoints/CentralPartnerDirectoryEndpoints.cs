using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;

namespace Charkhoone.Api.Endpoints;

public static class CentralPartnerDirectoryEndpoints
{
    public static RouteGroupBuilder MapCentralPartnerDirectoryEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapGet("/banks", ListBanksAsync);
        route.MapPut("/banks/{id:guid}", RegisterBankAsync);
        route.MapGet("/organizations", ListOrganizationsAsync);
        route.MapPut("/organizations/{id:guid}", RegisterOrganizationAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record BankRequest(string? BankId, string? Name);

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

    private static async Task<IResult> RegisterBankAsync(Guid id, HttpRequest request, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralPartnerDirectory directory, IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")) return Results.NotFound();
        if (await ResolveActorAsync(principal, users, ct) is not { } actor) return Results.Forbid();
        var input = await ReadStrictAsync<BankRequest>(request, ct);
        var bankId = input?.BankId;
        var name = input?.Name?.Trim();
        if (id == Guid.Empty || !ValidLabel(bankId, 128) || bankId != bankId?.Trim() || !ValidLabel(name, 120))
            return Invalid();
        return MutationResult(await directory.RegisterBankAsync(id, bankId!, name!, actor, time.GetUtcNow(), ct));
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
}
