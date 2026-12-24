using System.Globalization;
using Charkhoone.Api.Security;
using Charkhoone.Domain.Finance;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Partners;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Charkhoone.Api.Endpoints;

internal static class AdminSettingsEndpoints
{
    internal static void Map(RouteGroupBuilder pilot)
    {
        // Inherits pilot exact-sub authorization; also require the central admin role.
        var settings = pilot.MapGroup("/settings").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        settings.MapGet("/health", ReadHealthAsync);
        settings.MapGet("/calculator", Calculate);
        settings.MapGet("/financial-products", ReadPlansAsync);
        AdminCatalogEndpoints.Map(settings);
        AdminRevenueEndpoints.Map(settings);
        AdminRevenueAgreementEndpoints.Map(settings);
        RuntimeSettingsEndpoints.Map(settings);
    }

    private static async Task<IResult> ReadHealthAsync(HealthCheckService health, IHostEnvironment environment,
        IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var report = await health.CheckHealthAsync(registration => registration.Tags.Contains("ready"), timeout.Token);
            var postgres = report.Entries.TryGetValue("postgres", out var database) ? database.Status.ToString() : "Unknown";
            var rabbitmq = !configuration.GetValue<bool>("RabbitMq:Enabled") ? "Disabled" :
                report.Entries.TryGetValue("rabbitmq", out var queue) ? queue.Status.ToString() : "Unknown";
            // Do not return diagnostic messages/connections, external provider health or business access flags.
            return Results.Ok(new { environment = environment.EnvironmentName, checkedAtUtc = clock.GetUtcNow(),
                postgres, rabbitmq });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    internal static async Task<IResult> Calculate(string? cashDepositRial, string? monthlyRentRial, RuntimePlatformSettings store, IConfiguration config, CancellationToken ct)
    {
        const decimal limit = 1000000000000000m;
        if (!decimal.TryParse(cashDepositRial, NumberStyles.None, CultureInfo.InvariantCulture, out var cash) ||
            !decimal.TryParse(monthlyRentRial, NumberStyles.None, CultureInfo.InvariantCulture, out var rent) ||
            cash < 0 || rent < 0 || cash > limit || rent > limit)
            return Results.BadRequest(new { code = "calculator_input_invalid" });
        var ratio=FullDepositCalculator.MonthlyRentToFullDepositRatio;
        if(RuntimeSettingsEndpoints.Enabled(config))
        {
            var policy=(await store.ReadAsync<CalculatorPlatformSettings>("calculator",ct)).Value;
            if(!policy.IsValid()||!policy.Allows(cash,rent))return Results.BadRequest(new {code="calculator_outside_configured_limits"});
            ratio=policy.ConversionRatio;
        }
        var total = FinancingEstimateCalculator.FullDeposit(cash,rent,ratio);
        return Results.Ok(new { fullDepositRial = total.ToString(CultureInfo.InvariantCulture),
            conversionRatio = ratio.ToString(CultureInfo.InvariantCulture) });
    }

    private static async Task<IResult> ReadPlansAsync(int? page, CharkhooneDbContext db, CancellationToken ct)
    {
        var number = page ?? 1;
        const int size = 25;
        if (number is < 1 or > 10000) return Results.BadRequest();
        var rows = await db.BankLoanPlanVersions.AsNoTracking().OrderBy(x => x.Title)
            .ThenBy(x => x.PlanId).ThenBy(x => x.Version).Skip((number - 1) * size).Take(size + 1)
            .Select(x => new { x.Id, x.PlanId, x.Version, x.Title, x.Scope, x.Status, x.TermMonths }).ToListAsync(ct);
        return Results.Ok(new { page = number, hasMore = rows.Count > size,
            items = rows.Take(size).Select(x => new { x.Id, x.PlanId, x.Version, x.Title, scope = x.Scope.ToString(),
                status = x.Status.ToString(), x.TermMonths }) });
    }
}
