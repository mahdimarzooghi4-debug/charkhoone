using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Charkhoone.Api.Identity;
using Charkhoone.Api.Security;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Partners;
using Charkhoone.Infrastructure.IdentityMessaging;

namespace Charkhoone.Api.Endpoints;

public static partial class CentralAccountProvisioningEndpoints
{
    public static RouteGroupBuilder MapCentralAccountProvisioningEndpoints(this RouteGroupBuilder api)
    {
        var route = api.MapGroup("/admin/users/provisioning").RequireAuthorization(PlatformAdminRole.AuthorizationPolicy)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        route.MapPut("/{id:guid}", CreateAsync);
        route.MapGet("", ListAsync);
        route.MapGet("/{id:guid}", ReadAsync);
        route.MapPost("/{id:guid}/activate", ActivateAsync);
        var delegated=api.MapGroup("/partners").RequireAuthorization().RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        delegated.MapPut("/banks/{partnerId:guid}/staff-provisioning/{id:guid}", (Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct) =>
            CreateScopedAsync(CentralPartnerKind.Bank,partnerId,id,http,principal,users,registry,provider,config,time,ct));
        delegated.MapPut("/organizations/{partnerId:guid}/staff-provisioning/{id:guid}", (Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct) =>
            CreateScopedAsync(CentralPartnerKind.Organization,partnerId,id,http,principal,users,registry,provider,config,time,ct));
        ScopedPartnerEmployeeEndpoints.Map(delegated.MapGroup("/banks"),CentralPartnerKind.Bank);
        ScopedPartnerEmployeeEndpoints.Map(delegated.MapGroup("/organizations"),CentralPartnerKind.Organization);
        MapScopedStaffLifecycle(delegated.MapGroup("/banks/{partnerId:guid}/staff-provisioning"),CentralPartnerKind.Bank);
        MapScopedStaffLifecycle(delegated.MapGroup("/organizations/{partnerId:guid}/staff-provisioning"),CentralPartnerKind.Organization);
        delegated.MapPut("/brokerages/{partnerId:guid}/staff-provisioning/{id:guid}", CreateBrokerageStaffAsync);
        delegated.MapGet("/brokerages/{partnerId:guid}/staff-provisioning", ListBrokerageStaffAsync);
        delegated.MapPost("/brokerages/{partnerId:guid}/staff-provisioning/{id:guid}/activate", ActivateBrokerageStaffAsync);
        delegated.MapPost("/brokerages/{partnerId:guid}/staff-provisioning/{id:guid}/prepare-membership", PrepareBrokerageMembershipAsync);
        return api;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record Request(string? Category, Guid? PartnerId, string? Username, string? Email, string? FirstName, string? LastName, string? Mobile);

    private static bool Enabled(IConfiguration config) => config.GetValue<bool>("CentralAccountProvisioning:Enabled");
    internal static bool PartnerStaffEnabled(IConfiguration config) =>
        Enabled(config)&&config.GetValue<bool>("CentralAccountProvisioning:PartnerStaffEnabled");
    internal static bool PartnerStaffReady(CentralPartnerKind kind,IConfiguration config) =>
        PartnerStaffEnabled(config)&&config.GetValue<bool>("CentralAccountProvisioning:ActivationEnabled")&&
        config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled")&&config.GetValue<bool>("InternalStaffRegistry:IdentityBindingEnabled")&&
        (config["IdentityOtp:StaffInitialPasswordClients"]??"").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Contains(kind==CentralPartnerKind.Bank?"charkhoone-bank-web":"charkhoone-organization-web",StringComparer.Ordinal);
    private static bool BrokerageStaffPreparationEnabled(IConfiguration config) =>
        PartnerStaffEnabled(config)&&config.GetValue<bool>("CentralAccountProvisioning:BrokerageStaffPreparationEnabled")&&
        config.GetValue<bool>("CentralAccountProvisioning:ActivationEnabled")&&config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled")&&
        config.GetValue<bool>("InternalStaffRegistry:IdentityBindingEnabled")&&config.GetValue<bool>("CentralBrokerageRegistry:Enabled")&&config.GetValue<bool>("BrokerageStaff:Enabled")&&
        (config["IdentityOtp:StaffInitialPasswordClients"]??"").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Contains("charkhoone-brokerage-web",StringComparer.Ordinal);
    private static bool CanAdminRead(CentralAccountProvisioningEntry row,Guid actor,IConfiguration config)=>
        row.ActorId==actor||(PartnerStaffEnabled(config)&&EfCentralAccountProvisioning.IsScopedStaff(row.Category));

    private static Task<Guid?> Actor(ClaimsPrincipal principal, IUserIdentityLookup users, CancellationToken ct) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue("sub") is { Length: > 0 } subject
            ? users.FindInternalUserIdAsync(subject, ct) : Task.FromResult<Guid?>(null);

    private static object Projection(CentralAccountProvisioningEntry row, bool confirmed = false, bool activationAvailable = false,
        string? accountState = null, Guid? internalUserId = null, bool bindingAvailable = false) => new
    {
        row.Id, row.Category, partnerId = row.BankId ?? row.OrganizationId ?? row.BrokerageId,
        staffDisplayName=row.StaffDisplayName, row.State, subject = row.State == "created" ? row.Subject : null,
        mobileRegistered = true, mobileVerified = confirmed, passwordConfirmed = confirmed,
        activationState = row.ActivationState, activationAvailable = activationAvailable,
        activationAuthorized = false, accountState, internalUserId, bindingAvailable
    };

    private static async Task<IResult> ListAsync(int? page, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfCentralAccountProvisioning registry, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        var number = page ?? 1;
        if (number < 1 || number > 10000) return Results.BadRequest();
        const int size = 25;
        var rows = await registry.ListForActorAsync(actor, number, size, ct, PartnerStaffEnabled(config));
        http.Response.Headers["Cache-Control"] = "no-store";
        return Results.Ok(new { items = rows.Take(size), page = number, hasMore = rows.Count > size });
    }

    private static async Task<IResult> ReadAsync(Guid id, ClaimsPrincipal principal, IUserIdentityLookup users,
        EfCentralAccountProvisioning registry, IConfiguration config, HttpContext http,
        KeycloakAdminUsersClient provider, EfInternalStaffRegistry identity, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        var row = await registry.ReadAsync(id, ct);
        if (row is null || !CanAdminRead(row, actor, config)) return Results.NotFound();
        var confirmed = false;
        if (row.State == "created" && row.Subject is { } subject &&
            config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled") &&
            http.RequestServices.GetService<PostgresVerifiedMobileRegistry>() is { } mobileRegistry &&
            http.RequestServices.GetService<OtpIssuerBridgeOptions>() is { } issuer)
        {
            confirmed = await mobileRegistry.HasConfirmedStaffPasswordAsync(issuer.Realm, row.ExpectedMobile, subject.ToString("D"), ct);
        }
        string? accountState = null;
        Guid? internalUserId = null;
        var bindingAvailable = false;
        // The historical activation receipt is not a current account-state read.
        // Never expose an appointment target from a pending or disabled account.
        if (row.ActivationState == "activated" && row.Subject is { } activated &&
            await registry.IsActivatedSubjectAsync(activated, ct))
        {
            var state = await provider.ReadAccountStateAsync(activated.ToString("D"), ct);
            accountState = state.ToString().ToLowerInvariant();
            if (state == KeycloakAccountState.Enabled && config.GetValue<bool>("InternalStaffRegistry:IdentityBindingEnabled"))
            {
                var mapped = await identity.FindIdentityAsync(activated.ToString("D"), ct);
                if (mapped != Guid.Empty) internalUserId = mapped;
                else bindingAvailable = true;
            }
        }
        http.Response.Headers["Cache-Control"] = "no-store";
        return Results.Ok(Projection(row, confirmed, confirmed && row.ActivationState == "not_started" && ActivationEnabled(config),
            accountState, internalUserId, bindingAvailable));
    }

    private static bool ActivationEnabled(IConfiguration config) =>
        Enabled(config) && config.GetValue<bool>("IdentityOtp:StaffInitialPasswordEnabled") &&
        config.GetValue<bool>("CentralAccountProvisioning:ActivationEnabled");

    private static async Task<IResult> ActivateAsync(Guid id, HttpContext http, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralAccountProvisioning registry, KeycloakAdminUsersClient provider,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!ActivationEnabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || http.Request.ContentLength is > 0 ||
            http.Request.Headers.ContainsKey("Transfer-Encoding")) return Results.BadRequest();
        http.Response.Headers["Cache-Control"] = "no-store";
        var row = await registry.ReadAsync(id, ct);
        if (row is null || !CanAdminRead(row, actor, config)) return Results.NotFound();
        if (EfCentralAccountProvisioning.IsScopedStaff(row.Category) && !PartnerStaffEnabled(config)) return Results.NotFound();
        if (row.Category=="brokerage-staff" && !BrokerageStaffPreparationEnabled(config)) return Results.NotFound();
        return await ActivatePreparedAsync(id,row,actor,principal.FindFirstValue("sub"),http,registry,provider,config,time,ct,
            subject=>registry.AdmitActivationAsync(id,subject,actor,time.GetUtcNow(),ct,PartnerStaffEnabled(config)),
            ()=>Task.FromResult(true),(entry,confirmed)=>Projection(entry,confirmed));
    }

    private static async Task<IResult> ActivatePreparedAsync(Guid id,CentralAccountProvisioningEntry row,Guid actor,string? actorSubject,
        HttpContext http,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct,
        Func<Guid,Task<bool>> admit,Func<Task<bool>> recheck,Func<CentralAccountProvisioningEntry,bool,object> project)
    {
        if (row.State != "created" || row.Subject is not { } subject ||
            string.Equals(actorSubject, subject.ToString("D"), StringComparison.OrdinalIgnoreCase))
            return Results.Conflict();
        if (row.ActivationState == "activated") return Results.Ok(project(row, true));
        if (row.ActivationState != "not_started") return Results.Conflict(project(row, false));
        var mobile = http.RequestServices.GetService<PostgresVerifiedMobileRegistry>();
        var issuer = http.RequestServices.GetService<OtpIssuerBridgeOptions>();
        var evidence = http.RequestServices.GetService<IStaffInitialPasswordFlowResolver>();
        if (mobile is null || issuer is null || evidence is null ||
            !Uri.TryCreate(config["KeycloakAdmin:BaseUrl"], UriKind.Absolute, out var adminBase) ||
            !Uri.TryCreate(issuer.Authority, UriKind.Absolute, out var authority) ||
            (adminBase.Scheme == Uri.UriSchemeHttps && adminBase.GetLeftPart(UriPartial.Authority) != authority.GetLeftPart(UriPartial.Authority)) ||
            !string.Equals(config["KeycloakAdmin:Realm"]?.Trim(), issuer.Realm, StringComparison.Ordinal) ||
            !string.Equals(config["Authentication:Authority"]?.Trim().TrimEnd('/'), issuer.Authority, StringComparison.Ordinal))
            return Results.StatusCode(503);
        if (!await mobile.HasConfirmedStaffPasswordAsync(issuer.Realm, row.ExpectedMobile, subject.ToString("D"), ct))
            return Results.Conflict(project(row, false));
        if (!await evidence.CheckActivationAsync(row, ct)) return Results.Conflict(project(row, true));
        if (!await admit(subject))
            return Results.Conflict();
        var confirmed = false;
        try
        {
            // Re-check the issuer after durable admission; only this scoped action
            // may bypass the generic reservation denial for the exact username.
            if (await recheck() && await evidence.CheckActivationAsync(row, ct))
            {
                var result = await provider.SetEnabledAsync(subject.ToString("D"), true, ct,
                    (name, _) => Task.FromResult(EfCentralAccountProvisioning.HashUsername(name) != row.UsernameHash), requireDisabled: true);
                confirmed = result == KeycloakUserMutationResult.Succeeded &&
                    await provider.ReadAccountStateAsync(subject.ToString("D"), ct) == KeycloakAccountState.Enabled;
            }
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        catch (OperationCanceledException) { }
        await registry.CompleteActivationAsync(id, actor, confirmed, time.GetUtcNow(), CancellationToken.None);
        var completed = await registry.ReadAsync(id, CancellationToken.None)
            ?? throw new InvalidOperationException("Activation record missing.");
        return confirmed ? Results.Ok(project(completed, true)) :
            Results.Json(project(completed, true), statusCode: 503);
    }

    private static async Task<IResult> CreateAsync(Guid id, HttpRequest http, ClaimsPrincipal principal,
        IUserIdentityLookup users, EfCentralAccountProvisioning registry, KeycloakAdminUsersClient provider,
        IConfiguration config, TimeProvider time, CancellationToken ct)
    {
        if (!Enabled(config)) return Results.NotFound();
        if (await Actor(principal, users, ct) is not { } actor) return Results.Forbid();
        if (id == Guid.Empty || !http.HasJsonContentType()) return Results.BadRequest();
        Request? input;
        try { input = await http.ReadFromJsonAsync<Request>(ct); }
        catch (JsonException) { return Results.BadRequest(); }
        catch (BadHttpRequestException e) when (e.StatusCode == 400) { return Results.BadRequest(); }
        if (input is null || input.Category is not ("internal-staff" or "bank-manager" or "organization-manager" or "brokerage-manager" or "bank-staff" or "organization-staff" or "brokerage-staff"))
            return Results.BadRequest();
        return await PrepareAsync(input,id,actor,registry,provider,config,time,ct);
    }

    private static async Task<IResult> CreateScopedAsync(CentralPartnerKind kind,Guid partner,Guid id,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        if(!PartnerStaffReady(kind,config)||!PartnerStaffDelegationEndpoints.Enabled(kind,config)||!config.GetValue<bool>("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled"))return Results.NotFound();
        var role=kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff";
        if(!principal.HasClaim("charkhoone_roles",role)||!string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            principal.FindAll("phone_number").Count()!=1||principal.FindAll("sub").Count()!=1||principal.FindAll("phone_number_verified").Count()!=1||
            principal.FindFirstValue("phone_number") is not {} mobile||!mobile.All(char.IsAsciiDigit)||
            principal.FindFirstValue("sub") is not {} subject||await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(id==Guid.Empty||partner==Guid.Empty||!http.Request.HasJsonContentType())return Results.BadRequest();
        Request? input;
        try{input=await http.Request.ReadFromJsonAsync<Request>(ct);}
        catch(JsonException){return Results.BadRequest();}
        catch(BadHttpRequestException e) when(e.StatusCode==400){return Results.BadRequest();}
        if(input is null||input.Category!=role||input.PartnerId!=partner)return Results.BadRequest();
        http.Response.Headers["Cache-Control"]="no-store";
        return await PrepareAsync(input,id,actor,registry,provider,config,time,ct,new(actor,subject),mobile);
    }

    private static void MapScopedStaffLifecycle(RouteGroupBuilder route,CentralPartnerKind kind)
    {
        route.MapGet("",(Guid partnerId,int? page,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,EfCentralAccountProvisioning registry,IConfiguration config,CancellationToken ct)=>
            ListScopedStaffAsync(kind,partnerId,page,http,principal,users,registry,config,ct));
        route.MapPost("/{id:guid}/activate",(Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            ActivateScopedStaffAsync(kind,partnerId,id,http,principal,users,registry,provider,config,time,ct));
        route.MapPost("/{id:guid}/bind",(Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)=>
            BindScopedStaffAsync(kind,partnerId,id,http,principal,users,registry,provider,config,time,ct));
    }

    private static bool ScopedStaffLifecycleEnabled(CentralPartnerKind kind,IConfiguration config)=>
        PartnerStaffReady(kind,config)&&config.GetValue<bool>("CentralAccountProvisioning:DelegatedStaffLifecycleEnabled")&&
        PartnerStaffDelegationEndpoints.Enabled(kind,config)&&config.GetValue<bool>("CentralPartnerDirectory:DelegatedStaffRuntimeEnabled");

    internal static async Task<StaffDelegationActor?> ScopedManagerActorAsync(CentralPartnerKind kind,ClaimsPrincipal principal,IUserIdentityLookup users,CancellationToken ct)
    {
        var role=kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff";
        if(!principal.HasClaim("charkhoone_roles",role)||
            !string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            principal.FindAll("phone_number").Count()!=1||principal.FindAll("sub").Count()!=1||principal.FindAll("phone_number_verified").Count()!=1||
            principal.FindFirstValue("phone_number") is not {} mobile||!mobile.All(char.IsAsciiDigit)||
            principal.FindFirstValue("sub") is not {} subject||await Actor(principal,users,ct) is not {} actor)return null;
        return new(actor,subject,mobile);
    }

    private static async Task<IResult> ListScopedStaffAsync(CentralPartnerKind kind,Guid partnerId,int? page,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,IConfiguration config,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!ScopedStaffLifecycleEnabled(kind,config))return Results.NotFound();
        if(await ScopedManagerActorAsync(kind,principal,users,ct) is not {} actor)return Results.Forbid();
        var number=page??1;if(partnerId==Guid.Empty||number<1||number>10000)return Results.BadRequest();
        const int size=25;var rows=await registry.ListScopedPartnerStaffAsync(kind,partnerId,actor,actor.VerifiedMobile!,number,size,ct);
        return rows is null?Results.NotFound():Results.Ok(new{partnerId,page=number,hasMore=rows.Count>size,items=rows.Take(size)});
    }

    private static async Task<IResult> ActivateScopedStaffAsync(CentralPartnerKind kind,Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!ScopedStaffLifecycleEnabled(kind,config))return Results.NotFound();
        if(await ScopedManagerActorAsync(kind,principal,users,ct) is not {} actor)return Results.Forbid();
        if(id==Guid.Empty||partnerId==Guid.Empty||http.Request.ContentLength is >0||http.Request.Headers.ContainsKey("Transfer-Encoding"))return Results.BadRequest();
        var row=await registry.ReadScopedPartnerStaffAsync(kind,partnerId,id,actor,actor.VerifiedMobile!,ct);
        if(row is null)return Results.NotFound();
        return await ActivatePreparedAsync(id,row,actor.UserId,actor.Subject,http,registry,provider,config,time,ct,
            subject=>registry.AdmitScopedPartnerStaffActivationAsync(kind,partnerId,id,subject,actor,actor.VerifiedMobile!,time.GetUtcNow(),ct),
            async()=>await registry.ReadScopedPartnerStaffAsync(kind,partnerId,id,actor,actor.VerifiedMobile!,ct) is not null,
            (entry,confirmed)=>new{entry.Id,partnerId,entry.State,entry.ActivationState,mobileVerified=confirmed,passwordConfirmed=confirmed});
    }

    private static async Task<IResult> BindScopedStaffAsync(CentralPartnerKind kind,Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!ScopedStaffLifecycleEnabled(kind,config))return Results.NotFound();
        if(await ScopedManagerActorAsync(kind,principal,users,ct) is not {} actor)return Results.Forbid();
        if(id==Guid.Empty||partnerId==Guid.Empty||http.Request.ContentLength is >0||http.Request.Headers.ContainsKey("Transfer-Encoding"))return Results.BadRequest();
        var row=await registry.ReadScopedPartnerStaffAsync(kind,partnerId,id,actor,actor.VerifiedMobile!,ct);
        if(row is null)return Results.NotFound();
        if(row.State!="created"||row.ActivationState!="activated"||row.Subject is not {} subject||
            !await registry.IsActivatedSubjectAsync(subject,ct))return Results.Conflict();
        var mobile=http.RequestServices.GetService<PostgresVerifiedMobileRegistry>();
        var issuer=http.RequestServices.GetService<OtpIssuerBridgeOptions>();
        if(mobile is null||issuer is null||!Uri.TryCreate(config["KeycloakAdmin:BaseUrl"],UriKind.Absolute,out var adminBase)||
            !Uri.TryCreate(issuer.Authority,UriKind.Absolute,out var authority)||
            (adminBase.Scheme==Uri.UriSchemeHttps&&adminBase.GetLeftPart(UriPartial.Authority)!=authority.GetLeftPart(UriPartial.Authority))||
            !string.Equals(config["KeycloakAdmin:Realm"]?.Trim(),issuer.Realm,StringComparison.Ordinal)||
            !string.Equals(config["Authentication:Authority"]?.Trim().TrimEnd('/'),issuer.Authority,StringComparison.Ordinal))return Results.StatusCode(503);
        if(!await mobile.HasConfirmedStaffPasswordAsync(issuer.Realm,row.ExpectedMobile,subject.ToString("D"),ct)||
            await provider.ReadAccountStateAsync(subject.ToString("D"),ct)!=KeycloakAccountState.Enabled)return Results.Conflict();
        return await registry.BindScopedPartnerStaffIdentityAsync(kind,partnerId,id,subject,actor,actor.VerifiedMobile!,time.GetUtcNow(),ct)?Results.NoContent():Results.NotFound();
    }

    private static async Task<StaffDelegationActor?> BrokerageActorAsync(ClaimsPrincipal principal,IUserIdentityLookup users,CancellationToken ct)
    {
        if(!principal.HasClaim("charkhoone_roles","brokerage-staff-manager")||
            !string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            principal.FindAll("phone_number").Count()!=1||principal.FindAll("sub").Count()!=1||principal.FindAll("phone_number_verified").Count()!=1||
            principal.FindFirstValue("phone_number") is not {} mobile||!mobile.All(char.IsAsciiDigit)||
            principal.FindFirstValue("sub") is not {} subject||await Actor(principal,users,ct) is not {} actor)return null;
        return new(actor,subject,mobile);
    }

    private static async Task<IResult> ListBrokerageStaffAsync(Guid partnerId,int? page,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,IConfiguration config,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!BrokerageStaffPreparationEnabled(config))return Results.NotFound();
        if(await BrokerageActorAsync(principal,users,ct) is not {} actor)return Results.Forbid();
        var number=page??1;if(partnerId==Guid.Empty||number<1||number>10000)return Results.BadRequest();
        const int size=25;
        var rows=await registry.ListBrokerageStaffAsync(partnerId,actor,actor.VerifiedMobile!,number,size,ct);
        return rows is null?Results.NotFound():Results.Ok(new{partnerId,page=number,hasMore=rows.Count>size,items=rows.Take(size)});
    }

    private static async Task<IResult> ActivateBrokerageStaffAsync(Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!BrokerageStaffPreparationEnabled(config))return Results.NotFound();
        if(await BrokerageActorAsync(principal,users,ct) is not {} actor)return Results.Forbid();
        if(id==Guid.Empty||partnerId==Guid.Empty||http.Request.ContentLength is >0||http.Request.Headers.ContainsKey("Transfer-Encoding"))return Results.BadRequest();
        var row=await registry.ReadBrokerageStaffAsync(partnerId,id,actor,actor.VerifiedMobile!,ct);
        if(row is null)return Results.NotFound();
        return await ActivatePreparedAsync(id,row,actor.UserId,actor.Subject,http,registry,provider,config,time,ct,
            subject=>registry.AdmitBrokerageStaffActivationAsync(partnerId,id,subject,actor,actor.VerifiedMobile!,time.GetUtcNow(),ct),
            async()=>await registry.ReadBrokerageStaffAsync(partnerId,id,actor,actor.VerifiedMobile!,ct) is not null,
            (entry,confirmed)=>new{entry.Id,partnerId,entry.State,entry.ActivationState,mobileVerified=confirmed,passwordConfirmed=confirmed});
    }

    private static async Task<IResult> PrepareBrokerageMembershipAsync(Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        if(!BrokerageStaffPreparationEnabled(config))return Results.NotFound();
        if(await BrokerageActorAsync(principal,users,ct) is not {} actor)return Results.Forbid();
        if(id==Guid.Empty||partnerId==Guid.Empty||http.Request.ContentLength is >0||http.Request.Headers.ContainsKey("Transfer-Encoding"))return Results.BadRequest();
        var row=await registry.ReadBrokerageStaffAsync(partnerId,id,actor,actor.VerifiedMobile!,ct);
        if(row is null)return Results.NotFound();
        if(row.State!="created"||row.ActivationState!="activated"||row.Subject is not {} subject||
            !await registry.IsActivatedSubjectAsync(subject,ct))return Results.Conflict();
        var mobile=http.RequestServices.GetService<PostgresVerifiedMobileRegistry>();
        var issuer=http.RequestServices.GetService<OtpIssuerBridgeOptions>();
        if(mobile is null||issuer is null||!Uri.TryCreate(config["KeycloakAdmin:BaseUrl"],UriKind.Absolute,out var adminBase)||
            !Uri.TryCreate(issuer.Authority,UriKind.Absolute,out var authority)||
            (adminBase.Scheme==Uri.UriSchemeHttps&&adminBase.GetLeftPart(UriPartial.Authority)!=authority.GetLeftPart(UriPartial.Authority))||
            !string.Equals(config["KeycloakAdmin:Realm"]?.Trim(),issuer.Realm,StringComparison.Ordinal)||
            !string.Equals(config["Authentication:Authority"]?.Trim().TrimEnd('/'),issuer.Authority,StringComparison.Ordinal))return Results.StatusCode(503);
        if(!await mobile.HasConfirmedStaffPasswordAsync(issuer.Realm,row.ExpectedMobile,subject.ToString("D"),ct)||
            await provider.ReadAccountStateAsync(subject.ToString("D"),ct)!=KeycloakAccountState.Enabled)return Results.Conflict();
        return await registry.PrepareBrokerageStaffMembershipAsync(partnerId,id,subject,actor,actor.VerifiedMobile!,time.GetUtcNow(),ct)?Results.NoContent():Results.NotFound();
    }

    private static async Task<IResult> CreateBrokerageStaffAsync(Guid partnerId,Guid id,HttpContext http,ClaimsPrincipal principal,
        IUserIdentityLookup users,EfCentralAccountProvisioning registry,KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct)
    {
        if(!BrokerageStaffPreparationEnabled(config))return Results.NotFound();
        if(!principal.HasClaim("charkhoone_roles","brokerage-staff-manager")||!string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            principal.FindAll("phone_number").Count()!=1||principal.FindAll("sub").Count()!=1||principal.FindAll("phone_number_verified").Count()!=1||
            principal.FindFirstValue("phone_number") is not {} mobile||!mobile.All(char.IsAsciiDigit)||
            principal.FindFirstValue("sub") is not {} subject||await Actor(principal,users,ct) is not {} actor)return Results.Forbid();
        if(id==Guid.Empty||partnerId==Guid.Empty||!http.Request.HasJsonContentType())return Results.BadRequest();
        Request? input;
        try{input=await http.Request.ReadFromJsonAsync<Request>(ct);}
        catch(JsonException){return Results.BadRequest();}
        catch(BadHttpRequestException e) when(e.StatusCode==400){return Results.BadRequest();}
        if(input is null||input.Category!="brokerage-staff"||input.PartnerId!=partnerId)return Results.BadRequest();
        http.Response.Headers["Cache-Control"]="no-store";
        return await PrepareAsync(input,id,actor,registry,provider,config,time,ct,new(actor,subject),mobile);
    }

    private static async Task<IResult> PrepareAsync(Request input,Guid id,Guid actor,EfCentralAccountProvisioning registry,
        KeycloakAdminUsersClient provider,IConfiguration config,TimeProvider time,CancellationToken ct,StaffDelegationActor? delegated=null,string? managerMobile=null)
    {
        var category=input.Category!;
        if (category == "internal-staff" ? input.PartnerId is not null : input.PartnerId is null || input.PartnerId == Guid.Empty)
            return Results.BadRequest();
        bool scopedStaff=EfCentralAccountProvisioning.IsScopedStaff(category);
        if(scopedStaff&&(category=="brokerage-staff"?!BrokerageStaffPreparationEnabled(config):!PartnerStaffReady(category=="bank-staff"?CentralPartnerKind.Bank:CentralPartnerKind.Organization,config)))return Results.NotFound();
        var requiredFlag = category switch
        {
            "bank-manager" or "bank-staff" => "CentralPartnerDirectory:BanksEnabled",
            "organization-manager" or "organization-staff" => "CentralPartnerDirectory:OrganizationsEnabled",
            "brokerage-manager" or "brokerage-staff" => "CentralBrokerageRegistry:Enabled",
            _ => "InternalStaffRegistry:NominationsEnabled"
        };
        if (!config.GetValue<bool>(requiredFlag)) return Results.NotFound();
        var username = input.Username?.Trim();
        var mobile = CanonicalMobile(input.Mobile);
        var email = Clean(input.Email);
        var first = Clean(input.FirstName);
        var last = Clean(input.LastName);
        if (mobile is null || username is null || !ValidUsername().IsMatch(username) ||
            (email is not null && (email.Length > 254 || !new EmailAddressAttribute().IsValid(email))) ||
            first?.Length > 100 || last?.Length > 100 || first?.Any(char.IsControl) == true || last?.Any(char.IsControl) == true)
            return Results.BadRequest();

        var staffName=scopedStaff?$"{first} {last}".Trim():null;
        if(scopedStaff&&(first is null||last is null||staffName!.Length>120||!Regex.IsMatch(staffName,@"^\p{L}[\p{L}\p{M} .‌'-]{1,119}$")))return Results.BadRequest();
        if(delegated is not null&&mobile==managerMobile)return Results.BadRequest();
        var payload = new CreateKeycloakUserRequest(username, email, first, last);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));
        var admission = await registry.AdmitAsync(id, category, input.PartnerId, actor, hash, username, mobile, time.GetUtcNow(), ct, staffName, delegated, managerMobile);
        if (admission.Outcome == "missing") return Results.NotFound();
        if (admission.Entry is null) return Results.Conflict();
        if (admission.Outcome == "existing")
            return admission.Entry.State == "created" ? Results.Ok(delegated is null?Projection(admission.Entry):ScopedReceipt(admission.Entry)) :
                Results.Conflict(delegated is null?Projection(admission.Entry):ScopedReceipt(admission.Entry)); // No automatic resend or adoption.
        var state = "unknown";
        Guid? providerSubject = null;
        try
        {
            (state, providerSubject) = await provider.CreatePendingScopedAsync(payload, ct);
        }
        catch (HttpRequestException) { }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        catch (OperationCanceledException) { }
        await registry.CompleteAsync(id, actor, state, providerSubject, time.GetUtcNow(), CancellationToken.None);
        var completed = await registry.ReadAsync(id, CancellationToken.None)
            ?? throw new InvalidOperationException("Provisioning record missing.");
        var result=delegated is null?Projection(completed):ScopedReceipt(completed);
        return state=="created"?Results.Json(result,statusCode:201):state=="conflict"?Results.Conflict(result):Results.Json(result,statusCode:503);
    }

    private static object ScopedReceipt(CentralAccountProvisioningEntry row)=>new{row.Id,partnerId=row.BankId??row.OrganizationId??row.BrokerageId,row.State};
    private static string? CanonicalMobile(string? value)
    {
        if (value is null || value.Length > 64) return null;
        var normalized = new string(value.Trim().Select(ch => ch switch
        {
            >= '\u06f0' and <= '\u06f9' => (char)('0' + ch - '\u06f0'),
            >= '\u0660' and <= '\u0669' => (char)('0' + ch - '\u0660'),
            _ => ch
        }).ToArray());
        return normalized.Length == 11 && normalized.StartsWith("09", StringComparison.Ordinal) &&
            normalized.All(char.IsAsciiDigit) ? normalized : null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    [GeneratedRegex("^[A-Za-z0-9._@+\\-]{3,120}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidUsername();
}
