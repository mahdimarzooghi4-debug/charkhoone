using System.Security.Claims;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

// Employee access is deliberately separate from manager, revenue, payments
// and staff administration. Local viewer/operations membership is necessary,
// but does not confer any financial or unimplemented operation capability.
internal static class BrokerageEmployeePortalEndpoints
{
    internal static void Map(RouteGroupBuilder route)
    {
        route.MapGet("/employee-own",ListAsync);
        route.MapGet("/{brokerageId:guid}/employee-overview",ReadAsync);
    }

    internal sealed class EmployeeRow
    {
        public Guid BrokerageId {get;set;}
        public string Name {get;set;}="";
        public string Role {get;set;}="";
    }

    internal static bool Enabled(IConfiguration config)=>config.GetValue<bool>("BrokeragePortal:Enabled")&&
        config.GetValue<bool>("BrokerageStaff:Enabled")&&config.GetValue<bool>("BrokerageStaff:EmployeePortalEnabled")&&
        config.GetValue<bool>("IdentityOtp:BrokerageEmployeePhoneClaimsEnabled");

    internal static bool Principal(ClaimsPrincipal p,out Guid subject,out string mobile)
    {
        subject=Guid.Empty;mobile="";
        if(p.Identity?.IsAuthenticated!=true||p.FindAll("charkhoone_roles").Count()!=1||!p.HasClaim("charkhoone_roles","brokerage-staff")||
            p.FindAll("sub").Count()!=1||p.FindAll("phone_number").Count()!=1||p.FindAll("phone_number_verified").Count()!=1||
            !string.Equals(p.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            !Guid.TryParseExact(p.FindFirstValue("sub"),"D",out subject)||subject==Guid.Empty||
            p.FindFirstValue("sub")!=subject.ToString("D")||p.FindFirstValue("phone_number") is not {} phone||
            phone.Length!=11||!phone.StartsWith("09",StringComparison.Ordinal)||!phone.All(char.IsAsciiDigit))return false;
        mobile=phone;return true;
    }

    internal static Task<List<EmployeeRow>> Rows(CharkhooneDbContext db,Guid subject,string mobile,Guid? brokerage,int offset,int size,CancellationToken ct)=>
        db.Database.SqlQuery<EmployeeRow>($"""
            SELECT b."Id" AS "BrokerageId",b."Name",s."Role"
            FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
            JOIN brokerage_staff s ON s."UserId"=u."Id" AND s."BrokerageId"=p."BrokerageId"
            JOIN brokerage_partners b ON b."Id"=s."BrokerageId"
            WHERE p."Subject"={subject} AND p."Category"='brokerage-staff' AND p."ExpectedMobile"={mobile}
                AND p."State"='created' AND p."ActivationState"='activated' AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
                AND b."IsActive" AND s."IsActive" AND s."Role" IN ('viewer','operations')
                AND ({brokerage}::uuid IS NULL OR b."Id"={brokerage})
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=u."Id" AND x."IsActive" AND x."BrokerageId"<>b."Id")
            ORDER BY b."Id" LIMIT {size} OFFSET {offset}
            """).ToListAsync(ct);

    private static async Task<IResult> ListAsync(int? page,ClaimsPrincipal principal,CharkhooneDbContext db,
        IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(!Principal(principal,out var subject,out var mobile)) return Results.Forbid();
        var number=page??1;if(number is <1 or >10000)return Results.BadRequest();
        const int size=25;
        var rows=await Rows(db,subject,mobile,null,(number-1)*size,size+1,ct);
        return Results.Ok(new{page=number,hasMore=rows.Count>size,items=rows.Take(size)});
    }

    private static async Task<IResult> ReadAsync(Guid brokerageId,ClaimsPrincipal principal,IUserIdentityLookup users,CharkhooneDbContext db,
        IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers.CacheControl="private, no-store";
        if(!Enabled(config))return Results.NotFound();
        if(!Principal(principal,out var subject,out var mobile)) return Results.Forbid();
        if(brokerageId==Guid.Empty)return Results.BadRequest();
        var rows=await Rows(db,subject,mobile,brokerageId,0,2,ct);
        if(rows.Count!=1)return Results.NotFound();
        var employee=await users.FindInternalUserIdAsync(subject.ToString("D"),ct);
        var available=employee is {} id&&await BrokerageEmployeeAgreementEndpoints.IsGranted(config,db,brokerageId,id,ct);
        var row=rows[0];return Results.Ok(new{row.BrokerageId,row.Name,row.Role,agreementReadAvailable=available});
    }
}
