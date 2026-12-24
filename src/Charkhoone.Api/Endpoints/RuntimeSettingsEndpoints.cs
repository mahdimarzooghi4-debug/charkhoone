using System.Globalization;
using Charkhoone.Domain.Finance;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Application.IdentityMessaging;
using Charkhoone.Infrastructure.IdentityMessaging;

namespace Charkhoone.Api.Endpoints;
internal static class RuntimeSettingsEndpoints
{
    internal static void Map(RouteGroupBuilder settings)
    {
        settings.MapGet("/calculator-policy",ReadCalculatorAsync);
        settings.MapPut("/calculator-policy",SaveCalculatorAsync);
        settings.MapGet("/general",ReadGeneralAsync);
        settings.MapPut("/general",SaveGeneralAsync);
        settings.MapGet("/website",ReadWebsiteAsync);
        settings.MapPut("/website",SaveWebsiteAsync);
        settings.MapPost("/website/publish",PublishWebsiteAsync);
        settings.MapGet("/sms",ReadSmsConfiguration);
    }
    internal static void MapPublic(RouteGroupBuilder api)
    {
        api.MapGet("/public/platform",ReadPublicAsync).AllowAnonymous();
        api.MapGet("/public/calculator-policy",ReadPublicCalculatorAsync).AllowAnonymous();
        api.MapGet("/public/calculator",CalculatePublicAsync).AllowAnonymous();
        api.MapGet("/public/calculator/financing",CalculateFinancingAsync).AllowAnonymous();
    }

    private static async Task<IResult> ReadPublicCalculatorAsync(RuntimePlatformSettings store,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!Enabled(config))return Results.NotFound();
        var snapshot=await store.ReadAsync<CalculatorPlatformSettings>("calculator",ct);
        return snapshot.Value.IsValid()?Results.Ok(snapshot):Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> CalculatePublicAsync(string? cashDepositRial,string? monthlyRentRial,
        RuntimePlatformSettings store,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!Enabled(config))return Results.NotFound();
        return await AdminSettingsEndpoints.Calculate(cashDepositRial,monthlyRentRial,store,config,ct);
    }
    private static async Task<IResult> CalculateFinancingAsync(string? cashDepositRial,string? monthlyRentRial,
        string? creditSubGrade,string? annualInterestPercent,RuntimePlatformSettings store,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!Enabled(config))return Results.NotFound();
        if(!decimal.TryParse(cashDepositRial,NumberStyles.None,CultureInfo.InvariantCulture,out var cash)||
            !decimal.TryParse(monthlyRentRial,NumberStyles.None,CultureInfo.InvariantCulture,out var rent)||
            !decimal.TryParse(annualInterestPercent,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var rate)||
            rate<0||rate>100||rate!=decimal.Round(rate,4)||string.IsNullOrWhiteSpace(creditSubGrade)||creditSubGrade.Length!=2)
            return Results.BadRequest(new {code="financing_estimate_input_invalid"});
        var policy=(await store.ReadAsync<CalculatorPlatformSettings>("calculator",ct)).Value;
        if(!policy.IsValid())return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        if(!policy.Allows(cash,rent))return Results.BadRequest(new {code="calculator_outside_configured_limits"});
        FinancingEstimate result;
        try { result=FinancingEstimateCalculator.Calculate(cash,rent,policy.ConversionRatio,creditSubGrade,rate); }
        catch(ArgumentException) { return Results.BadRequest(new {code="financing_estimate_input_invalid"}); }
        string F(decimal amount)=>amount.ToString(CultureInfo.InvariantCulture);
        return Results.Ok(new {estimateOnly=true,creditSubGrade=creditSubGrade.ToUpperInvariant(),annualInterestPercent=F(rate),
            conversionRatio=F(policy.ConversionRatio),gradeRatio=F(result.GradeRatio),termMonths=BankLoanPlanVersion.RequiredTermMonths,
            ownerFeeRate=F(FinancingEstimateCalculator.OwnerServiceFeeRate),cashDepositRial=F(cash),monthlyRentRial=F(rent),
            rentEquivalentRial=F(result.RentEquivalentRial),fullDepositRial=F(result.FullDepositRial),estimatedLoanRial=F(result.EstimatedLoanRial),
            minimumGradeLoanRial=F(result.MinimumGradeLoanRial),maximumGradeLoanRial=F(result.MaximumGradeLoanRial),tenantContributionRial=F(result.TenantContributionRial),
            monthlyInterestRial=F(result.MonthlyInterestRial),twelveMonthInterestRial=F(result.TwelveMonthInterestRial),monthlyDifferenceRial=F(result.MonthlyDifferenceRial),
            ownerGrossRial=F(result.OwnerGrossRial),ownerFeeRial=F(result.OwnerFeeRial),ownerNetRial=F(result.OwnerNetRial)});
    }

    internal static bool Enabled(IConfiguration configuration)=>configuration.GetValue<bool>("PlatformSettings:Enabled");

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record GeneralWrite(int Revision,GeneralPlatformSettings? Value);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record WebsiteWrite(int Revision,WebsiteContentSettings? Value);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PublishWrite(int DraftRevision,int LiveRevision);

    private static Task<Guid?> ResolveActor(ClaimsPrincipal principal,IUserIdentityLookup users,CancellationToken ct)=>
        principal.FindFirstValue("sub") is {Length:>0} subject?users.FindInternalUserIdAsync(subject,ct):Task.FromResult<Guid?>(null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CalculatorWrite(int Revision,CalculatorPlatformSettings? Value);
    private static async Task<IResult> ReadCalculatorAsync(RuntimePlatformSettings store,IConfiguration config,CancellationToken ct)=>
        Enabled(config)?Results.Ok(await store.ReadAsync<CalculatorPlatformSettings>("calculator",ct)):Results.NotFound();
    private static async Task<IResult> SaveCalculatorAsync(CalculatorWrite input,RuntimePlatformSettings store,IConfiguration config,
        ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(input.Revision<1||input.Value is null||!input.Value.IsValid())return Results.BadRequest();
        return await store.WriteAsync("calculator",input.Revision,input.Value,actor,clock.GetUtcNow(),ct)?Results.NoContent():Results.Conflict();
    }
    private static async Task<IResult> ReadGeneralAsync(RuntimePlatformSettings store,IConfiguration config,CancellationToken ct)=>
        Enabled(config)?Results.Ok(await store.ReadAsync<GeneralPlatformSettings>("general",ct)):Results.NotFound();

    private static async Task<IResult> SaveGeneralAsync(GeneralWrite input,RuntimePlatformSettings store,IConfiguration config,
        ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(input.Revision<1||input.Value is null||!input.Value.IsValid())return Results.BadRequest();
        return await store.WriteAsync("general",input.Revision,input.Value,actor,clock.GetUtcNow(),ct)?Results.NoContent():Results.Conflict();
    }
    private static async Task<IResult> ReadWebsiteAsync(RuntimePlatformSettings store,IConfiguration config,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        return Results.Ok(new {draft=await store.ReadAsync<WebsiteContentSettings>("website-draft",ct),live=await store.ReadAsync<WebsiteContentSettings>("website-live",ct)});
    }
    private static async Task<IResult> SaveWebsiteAsync(WebsiteWrite input,RuntimePlatformSettings store,IConfiguration config,
        ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(input.Revision<1||input.Value is null||!input.Value.IsValid())return Results.BadRequest();
        return await store.WriteAsync("website-draft",input.Revision,input.Value,actor,clock.GetUtcNow(),ct)?Results.NoContent():Results.Conflict();
    }
    private static async Task<IResult> PublishWebsiteAsync(PublishWrite input,RuntimePlatformSettings store,IConfiguration config,
        ClaimsPrincipal principal,IUserIdentityLookup users,TimeProvider clock,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        if(await ResolveActor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(input.DraftRevision<1||input.LiveRevision<1)return Results.BadRequest();
        return await store.PublishWebsiteAsync(input.DraftRevision,input.LiveRevision,actor,clock.GetUtcNow(),ct)?Results.NoContent():Results.Conflict();
    }
    private static async Task<IResult> ReadPublicAsync(RuntimePlatformSettings store,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        if(!Enabled(config))return Results.NotFound();
        http.Response.Headers["Cache-Control"]="no-store";
        var general=(await store.ReadAsync<GeneralPlatformSettings>("general",ct)).Value;
        var website=(await store.ReadAsync<WebsiteContentSettings>("website-live",ct)).Value;
        return Results.Ok(new {general.Name,general.SupportEmail,general.SupportPhone,general.Maintenance,general.MaintenanceMessage,website});
    }
    private static IResult ReadSmsConfiguration(IConfiguration configuration,IOtpSmsTransport transport)=>
        Results.Ok(new {configured=transport is SmsIrOtpTransport,registrationEnabled=configuration.GetValue<bool>("IdentityOtp:Enabled"),
            templateId=transport is SmsIrOtpTransport&&int.TryParse(configuration["IdentityMessaging:SmsIr:TemplateId"],out var template)?(int?)template:null});
}
