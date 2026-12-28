using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;

namespace Charkhoone.Api.Endpoints;

public static class BankPlanAuthoringEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record DraftInput(Guid Id,Guid? SourceVersionId,string? Title,string? InterestTerms,string? DetailsJson=null,Guid? BrokerageRelationshipId=null,Guid? RevenueAgreementId=null);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record EditInput(string? Title,string? InterestTerms,string? ExpectedTitle,string? ExpectedTerms,string? DetailsJson=null,string? ExpectedDetailsJson=null,Guid? BrokerageRelationshipId=null,Guid? ExpectedBrokerageRelationshipId=null,Guid? RevenueAgreementId=null,Guid? ExpectedRevenueAgreementId=null);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PublishInput(string? ExpectedTitle,string? ExpectedTerms,bool Confirm,string? ExpectedDetailsJson=null,Guid? ExpectedBrokerageRelationshipId=null,Guid? ExpectedRevenueAgreementId=null);
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record BrokerageRelationshipInput(Guid BrokerageId);

    public static RouteGroupBuilder MapBankPlanAuthoringEndpoints(this RouteGroupBuilder api)
    {
        var admin=api.MapGroup("/admin/banks/{partnerId:guid}/manager-nominations/{nominationId:guid}/plan-authoring-grant")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        admin.MapGet("",ReadGrant);
        admin.MapPut("",(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal principal,
            IUserIdentityLookup users,EfBankPlanAuthoring service,IConfiguration config,TimeProvider clock,CancellationToken ct)=>
            Grant(partnerId,nominationId,request,principal,users,service,config,clock,false,ct));
        admin.MapPost("/revoke",(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal principal,
            IUserIdentityLookup users,EfBankPlanAuthoring service,IConfiguration config,TimeProvider clock,CancellationToken ct)=>
            Grant(partnerId,nominationId,request,principal,users,service,config,clock,true,ct));
        var brokerages=api.MapGroup("/admin/banks/{partnerId:guid}/brokerage-relationships")
            .RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        brokerages.MapGet("",ReadBrokerages);
        brokerages.MapPut("/{relationshipId:guid}",AuthorizeBrokerage);
        brokerages.MapPost("/{relationshipId:guid}/revoke",RevokeBrokerage);
        var bank=api.MapGroup("/partners/banks/{partnerId:guid}/plan-authoring").RequireAuthorization()
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        bank.MapGet("",Read);
        bank.MapPost("/draft",Create);
        bank.MapPut("/draft/{id:guid}",Edit);
        bank.MapPost("/draft/{id:guid}/publish",Publish);
        return api;
    }
    private static bool Enabled(IConfiguration config,string flag)=>
        config.GetValue<bool>("CentralPartnerDirectory:BanksEnabled")&&
        config.GetValue<bool>("CentralPartnerDirectory:ManagerNominationsEnabled")&&
        config.GetValue<bool>($"BankPlanAuthoring:{flag}");
    private static bool Runtime(IConfiguration config)=>Enabled(config,"RuntimeEnabled")&&config.GetValue<bool>("BankReadSummary:RuntimeEnabled");
    private static bool Valid(string? value,int max)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=max&&
        value==value.Trim()&&!value.Any(char.IsControl);
    private static Task<Guid?> Actor(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)=>
        p.Identity?.IsAuthenticated==true&&p.FindFirstValue("sub") is {Length:>0} subject
            ?users.FindInternalUserIdAsync(subject,ct):Task.FromResult<Guid?>(null);
    private sealed record Manager(Guid User,string Subject,string Phone);
    private static async Task<Manager?> ExactManager(ClaimsPrincipal p,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!p.HasClaim("charkhoone_roles","bank-staff")||
           !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
           p.FindFirstValue("phone_number") is not {Length:11} phone||!phone.StartsWith("09",StringComparison.Ordinal)||!phone.All(char.IsAsciiDigit)||
           p.FindFirstValue("sub") is not {Length:>0} subject||!Guid.TryParseExact(subject,"D",out var key)||key==Guid.Empty||key.ToString("D")!=subject||
           await Actor(p,users,ct) is not {} actor)return null;
        return new(actor,subject,phone);
    }
    // Parse explicitly rather than relying on framework model-binding errors, which
    // are translated to HTTP 500 by the global exception handler in some hosts.
    // Reject duplicate and unknown fields and never forward an ambiguous body.
    private static async Task<T?> Parse<T>(HttpRequest request,string[] allowed,CancellationToken ct) where T:class
    {
        if(!request.HasJsonContentType()||request.ContentLength is >16384)return null;
        if(request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} limit)limit.MaxRequestBodySize=16384;
        try
        {
            using var doc=await JsonDocument.ParseAsync(request.Body,cancellationToken:ct);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return null;
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var field in doc.RootElement.EnumerateObject())
                if(!allowed.Contains(field.Name,StringComparer.Ordinal)||!seen.Add(field.Name))return null;
            return doc.RootElement.Deserialize<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch(JsonException){return null;}
        catch(BadHttpRequestException){return null;}
        catch(NotSupportedException){return null;}
    }
    private static IResult Outcome(NominationOutcome outcome)=>outcome switch
    {
        NominationOutcome.Created or NominationOutcome.Existing=>Results.NoContent(),
        NominationOutcome.NotFound=>Results.NotFound(),
        _=>Results.Conflict(new {code="bank_plan_authoring_conflict"})
    };

    private static async Task<IResult> ReadGrant(Guid partnerId,Guid nominationId,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfBankPlanAuthoring service,IConfiguration config,CancellationToken ct)
    {
        if(!Enabled(config,"GrantAdministrationEnabled"))return Results.NotFound();
        if(await Actor(principal,users,ct) is null)return Results.Forbid();
        if(partnerId==Guid.Empty||nominationId==Guid.Empty)return Results.BadRequest();
        var grant=await service.GrantAsync(partnerId,nominationId,ct);
        return grant is null?Results.NotFound():Results.Ok(new{grant.NominationId,grant.UserId,grant.AuthorizedAtUtc,grant.RevokedAtUtc});
    }
    private static async Task<IResult> Grant(Guid partnerId,Guid nominationId,HttpRequest request,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfBankPlanAuthoring service,IConfiguration config,TimeProvider clock,bool revoke,CancellationToken ct)
    {
        if(!Enabled(config,"GrantAdministrationEnabled"))return Results.NotFound();
        if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(partnerId==Guid.Empty||nominationId==Guid.Empty||request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)
            return Results.BadRequest();
        return Outcome(revoke?await service.RevokeAsync(partnerId,nominationId,actor,clock.GetUtcNow(),ct)
            :await service.AuthorizeAsync(partnerId,nominationId,actor,clock.GetUtcNow(),ct));
    }
    private static bool BrokerageAdministration(IConfiguration config)=>Enabled(config,"GrantAdministrationEnabled")&&
        config.GetValue<bool>("BankPlanAuthoring:BrokerageRelationshipAdministrationEnabled");
    private static async Task<IResult> ReadBrokerages(Guid partnerId,ClaimsPrincipal principal,IUserIdentityLookup users,
        CharkhooneDbContext db,IConfiguration config,HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";
        if(!BrokerageAdministration(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is null)return Results.Forbid();
        if(partnerId==Guid.Empty)return Results.BadRequest();
        return Results.Ok(await BankPlanBrokerageBinding.AdminChoicesAsync(db,partnerId,ct));
    }
    private static async Task<IResult> AuthorizeBrokerage(Guid partnerId,Guid relationshipId,HttpRequest request,ClaimsPrincipal principal,
        IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,CancellationToken ct)
    {
        if(!BrokerageAdministration(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        var input=await Parse<BrokerageRelationshipInput>(request,["brokerageId"],ct);
        if(input is null||partnerId==Guid.Empty||relationshipId==Guid.Empty||input.BrokerageId==Guid.Empty)return Results.BadRequest();
        return Outcome(await BankPlanBrokerageBinding.AuthorizeAsync(db,partnerId,relationshipId,input.BrokerageId,actor,clock.GetUtcNow(),ct));
    }
    private static async Task<IResult> RevokeBrokerage(Guid partnerId,Guid relationshipId,HttpRequest request,ClaimsPrincipal principal,
        IUserIdentityLookup users,CharkhooneDbContext db,IConfiguration config,TimeProvider clock,CancellationToken ct)
    {
        if(!BrokerageAdministration(config))return Results.NotFound();
        if(await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(partnerId==Guid.Empty||relationshipId==Guid.Empty||request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody!=false)
            return Results.BadRequest();
        return Outcome(await BankPlanBrokerageBinding.RevokeAsync(db,partnerId,relationshipId,actor,clock.GetUtcNow(),ct));
    }
    private static async Task<IResult> Read(Guid partnerId,int? page,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfBankPlanAuthoring service,IConfiguration config,HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";
        if(!Runtime(config))return Results.NotFound();
        if(await ExactManager(principal,users,ct) is not {} manager)return Results.Forbid();
        var number=page??1;
        if(partnerId==Guid.Empty||number is <1 or >10000)return Results.BadRequest();
        var result=await service.ReadAsync(partnerId,manager.User,manager.Subject,manager.Phone,number,ct,config.GetValue<bool>("BankPlanAuthoring:StructuredPublicationEnabled"),
            config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled"),config.GetValue<bool>("BankPlanAuthoring:RevenueAgreementBindingEnabled"),config.GetValue<bool>("BankPlanAuthoring:CatalogPublicationEnabled"));
        return result is null?Results.NotFound():Results.Ok(result);
    }
    private static async Task<IResult> Create(Guid partnerId,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfBankPlanAuthoring service,IConfiguration config,TimeProvider clock,CancellationToken ct)
    {
        if(!Runtime(config))return Results.NotFound();
        if(await ExactManager(principal,users,ct) is not {} manager)return Results.Forbid();
        var input=await Parse<DraftInput>(request,["id","sourceVersionId","title","interestTerms","detailsJson","brokerageRelationshipId","revenueAgreementId"],ct);
        if(input is null||partnerId==Guid.Empty||input.Id==Guid.Empty||input.SourceVersionId==Guid.Empty||!Valid(input.Title,120)||!Valid(input.InterestTerms,500))
            return Results.BadRequest();
        return Outcome(await service.CreateDraftAsync(partnerId,manager.User,manager.Subject,manager.Phone,input.Id,input.SourceVersionId,
            input.Title!,input.InterestTerms!,clock.GetUtcNow(),ct,input.DetailsJson,input.BrokerageRelationshipId,
            config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled"),input.RevenueAgreementId,config.GetValue<bool>("BankPlanAuthoring:RevenueAgreementBindingEnabled")));
    }
    private static async Task<IResult> Edit(Guid partnerId,Guid id,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfBankPlanAuthoring service,IConfiguration config,TimeProvider clock,CancellationToken ct)
    {
        if(!Runtime(config))return Results.NotFound();
        if(await ExactManager(principal,users,ct) is not {} manager)return Results.Forbid();
        var input=await Parse<EditInput>(request,["title","interestTerms","expectedTitle","expectedTerms","detailsJson","expectedDetailsJson","brokerageRelationshipId","expectedBrokerageRelationshipId","revenueAgreementId","expectedRevenueAgreementId"],ct);
        if(input is null||partnerId==Guid.Empty||id==Guid.Empty||!Valid(input.Title,120)||!Valid(input.InterestTerms,500)||
           !Valid(input.ExpectedTitle,120)||!Valid(input.ExpectedTerms,500))return Results.BadRequest();
        return Outcome(await service.EditDraftAsync(partnerId,manager.User,manager.Subject,manager.Phone,id,input.Title!,
            input.InterestTerms!,input.ExpectedTitle!,input.ExpectedTerms!,clock.GetUtcNow(),ct,input.DetailsJson,input.ExpectedDetailsJson,
            input.BrokerageRelationshipId,input.ExpectedBrokerageRelationshipId,config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled"),input.RevenueAgreementId,input.ExpectedRevenueAgreementId,config.GetValue<bool>("BankPlanAuthoring:RevenueAgreementBindingEnabled")));
    }
    private static async Task<IResult> Publish(Guid partnerId,Guid id,HttpRequest request,ClaimsPrincipal principal,IUserIdentityLookup users,
        EfBankPlanAuthoring service,IConfiguration config,TimeProvider clock,CancellationToken ct)
    {
        if(!Runtime(config))return Results.NotFound();
        if(await ExactManager(principal,users,ct) is not {} manager)return Results.Forbid();
        var input=await Parse<PublishInput>(request,["expectedTitle","expectedTerms","confirm","expectedDetailsJson","expectedBrokerageRelationshipId","expectedRevenueAgreementId"],ct);
        if(input is null||partnerId==Guid.Empty||id==Guid.Empty||!input.Confirm||!Valid(input.ExpectedTitle,120)||!Valid(input.ExpectedTerms,500))
            return Results.BadRequest();
        return Outcome(await service.PublishAsync(partnerId,manager.User,manager.Subject,manager.Phone,id,input.ExpectedTitle!,
            input.ExpectedTerms!,clock.GetUtcNow(),ct,input.ExpectedDetailsJson,config.GetValue<bool>("BankPlanAuthoring:StructuredPublicationEnabled"),
            input.ExpectedBrokerageRelationshipId,config.GetValue<bool>("BankPlanAuthoring:BrokerageBindingEnabled"),input.ExpectedRevenueAgreementId,config.GetValue<bool>("BankPlanAuthoring:RevenueAgreementBindingEnabled"),config.GetValue<bool>("BankPlanAuthoring:CatalogPublicationEnabled")));
    }
}
