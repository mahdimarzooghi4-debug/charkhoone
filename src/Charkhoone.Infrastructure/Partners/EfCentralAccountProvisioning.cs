using System.Security.Cryptography;
using System.Text;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;

public sealed class CentralAccountProvisioningEntry
{
    public Guid Id { get; set; }
    public string Category { get; set; } = "";
    public Guid? BankId { get; set; }
    public Guid? OrganizationId { get; set; }
    public Guid? BrokerageId { get; set; }
    public Guid ActorId { get; set; }
    public string PayloadHash { get; set; } = "";
    public string UsernameHash { get; set; } = "";
    public string ExpectedMobile { get; set; } = "";
    public string? StaffDisplayName { get; set; }
    public string State { get; set; } = "";
    public Guid? Subject { get; set; }
    public string ActivationState { get; set; } = "not_started";
}

public sealed class CentralProvisioningSummary
{
    public Guid Id { get; set; }
    public string Category { get; set; } = "";
    public string? PartnerName { get; set; }
    public string? StaffDisplayName { get; set; }
    public string State { get; set; } = "";
    public Guid? Subject { get; set; }
    public string ActivationState { get; set; } = "";
    public DateTimeOffset RequestedAtUtc { get; set; }
}

public sealed class EfCentralAccountProvisioning(CharkhooneDbContext db)
{
    public Task<CentralAccountProvisioningEntry?> ReadAsync(Guid id, CancellationToken ct) =>
        db.Database.SqlQuery<CentralAccountProvisioningEntry>(
            $"""SELECT "Id","Category","BankId","OrganizationId","BrokerageId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","ActivationState","StaffDisplayName" FROM central_account_provisioning WHERE "Id" = {id}""")
            .SingleOrDefaultAsync(ct);

    // Only the requesting operator's records; no credential, mobile, or hash projection.
    public Task<List<CentralProvisioningSummary>> ListForActorAsync(Guid actor, int page, int size, CancellationToken ct, bool includePartnerStaff = false) =>
        db.Database.SqlQuery<CentralProvisioningSummary>($"""
            SELECT p."Id", p."Category", COALESCE(b."Name", o."Name", r."Name") AS "PartnerName",
                p."StaffDisplayName", p."State", CASE WHEN p."State" = 'created' THEN p."Subject" ELSE NULL END AS "Subject",
                p."ActivationState", p."RequestedAtUtc"
            FROM central_account_provisioning p
            LEFT JOIN central_bank_directory b ON b."Id" = p."BankId"
            LEFT JOIN central_organization_directory o ON o."Id" = p."OrganizationId"
            LEFT JOIN brokerage_partners r ON r."Id" = p."BrokerageId"
            WHERE p."ActorId" = {actor} OR ({includePartnerStaff} AND p."Category" IN ('bank-staff','organization-staff','brokerage-staff'))
            ORDER BY p."RequestedAtUtc" DESC, p."Id" DESC
            LIMIT {size + 1} OFFSET {(page - 1) * size}
            """).ToListAsync(ct);

    // Used for display only. Reservation without an exact subject never establishes a category.
    public Task<CentralAccountProvisioningEntry?> FindForSubjectAsync(Guid subject, CancellationToken ct) =>
        db.Database.SqlQuery<CentralAccountProvisioningEntry>($"""
            SELECT "Id","Category","BankId","OrganizationId","BrokerageId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","State","Subject","ActivationState","StaffDisplayName"
            FROM central_account_provisioning WHERE "Subject" = {subject}
            ORDER BY CASE WHEN "State" = 'unknown' THEN 0 ELSE 1 END, "RequestedAtUtc" DESC LIMIT 1
            """).FirstOrDefaultAsync(ct);

    public async Task<(string Outcome, CentralAccountProvisioningEntry? Entry)> AdmitAsync(
        Guid id, string category, Guid? partner, Guid actor, string hash, string username, string expectedMobile, DateTimeOffset now, CancellationToken ct, string? staffDisplayName = null, StaffDelegationActor? delegated = null, string? managerMobile = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        bool staff = IsScopedStaff(category);
        if (staffDisplayName is not null && (staffDisplayName.Length > 120 || !System.Text.RegularExpressions.Regex.IsMatch(staffDisplayName, @"^\p{L}[\p{L}\p{M} .‌'-]{1,119}$"))) return ("conflict",null);
        if (staff != (staffDisplayName is not null) || (delegated is not null && (!staff || delegated.UserId != actor || partner is null ||
            !await AllowsStaffProvisioningAsync(category, partner.Value, delegated, managerMobile, ct)))) return ("missing", null);
        Guid? bank = category is "bank-manager" or "bank-staff" ? partner : null;
        Guid? organization = category is "organization-manager" or "organization-staff" ? partner : null;
        Guid? brokerage = category is "brokerage-manager" or "brokerage-staff" ? partner : null;
        // Exact registered entity, never a name match. FK constraints preserve scope.
        var exists = category switch
        {
            "internal-staff" => partner is null,
            "bank-manager" or "bank-staff" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_bank_directory WHERE "Id" = {bank}) AS "Value" """).SingleAsync(ct),
            "organization-manager" or "organization-staff" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_organization_directory WHERE "Id" = {organization}) AS "Value" """).SingleAsync(ct),
            "brokerage-manager" or "brokerage-staff" => await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM brokerage_partners WHERE "Id" = {brokerage}) AS "Value" """).SingleAsync(ct),
            _ => false
        };
        if (!exists) return ("missing", null);
        var usernameHash = HashUsername(username);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO central_account_provisioning ("Id","Category","BankId","OrganizationId","BrokerageId","ActorId","PayloadHash","UsernameHash","ExpectedMobile","StaffDisplayName","State","RequestedAtUtc")
            VALUES ({id},{category},{bank},{organization},{brokerage},{actor},{hash},{usernameHash},{expectedMobile},{staffDisplayName},'pending',{now})
            ON CONFLICT DO NOTHING
            """, ct);
        var row = await ReadAsync(id, ct);
        if (row is null || row.ActorId != actor || row.Category != category || row.BankId != bank ||
            row.OrganizationId != organization || row.BrokerageId != brokerage || row.PayloadHash != hash || row.UsernameHash != usernameHash || row.ExpectedMobile != expectedMobile || row.StaffDisplayName != staffDisplayName)
            return ("conflict", null);
        if (inserted == 1)
        {
            Audit(id, actor, "central_account_provisioning_admitted", category, now);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (inserted == 1 ? "admitted" : "existing", row);
    }

    public static bool IsScopedStaff(string category) => category is "bank-staff" or "organization-staff" or "brokerage-staff";

    // External scope-specific services may reuse the same partner-lock admission.
    public Task<bool> RequireCurrentScopedPartnerManagerAsync(CentralPartnerKind kind,Guid partner,StaffDelegationActor actor,CancellationToken ct)=>
        db.Database.CurrentTransaction is not null
          ?AllowsStaffProvisioningAsync(ScopedCategory(kind),partner,actor,actor.VerifiedMobile,ct):Task.FromResult(false);

    public Task<bool> RequireCurrentScopedBrokerageManagerAsync(Guid partner,StaffDelegationActor actor,CancellationToken ct)=>
        db.Database.CurrentTransaction is not null
          ?AllowsStaffProvisioningAsync("brokerage-staff",partner,actor,actor.VerifiedMobile,ct):Task.FromResult(false);

    // Must run under the partner lock, in the same transaction as admission.
    internal async Task<bool> AllowsStaffProvisioningAsync(string category, Guid partner, StaffDelegationActor actor,
        string? mobile, CancellationToken ct)
    {
        if (!IsScopedStaff(category) || string.IsNullOrEmpty(mobile) || mobile.Length != 11 || !mobile.StartsWith("09", StringComparison.Ordinal) ||
            !mobile.All(char.IsAsciiDigit) || !Guid.TryParseExact(actor.Subject, "D", out var subject) ||
            subject == Guid.Empty || actor.Subject != subject.ToString("D")) return false;
        if (category == "brokerage-staff")
        {
            if (await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM brokerage_partners WHERE "Id"={partner} AND "IsActive" FOR UPDATE""").SingleOrDefaultAsync(ct)==Guid.Empty)
                return false;
            return await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
                    JOIN central_account_provisioning p ON p."Subject"::text=u."OidcSubject"
                    WHERE s."BrokerageId"={partner} AND s."UserId"={actor.UserId} AND s."IsActive" AND s."Role"='manager'
                    AND u."OidcSubject"={actor.Subject} AND p."Category"='brokerage-manager' AND p."BrokerageId"={partner}
                    AND p."BankId" IS NULL AND p."OrganizationId" IS NULL AND p."ExpectedMobile"={mobile}
                    AND p."State"='created' AND p."ActivationState"='activated'
                    AND NOT EXISTS(SELECT 1 FROM central_account_provisioning q WHERE q."Subject"=p."Subject" AND
                       (q."Category"<>'brokerage-manager' OR q."BrokerageId" IS DISTINCT FROM {partner} OR q."State"<>'created' OR q."ActivationState"<>'activated'))
                ) AS "Value"
                """).SingleAsync(ct);
        }
        var kind = category == "bank-staff" ? CentralPartnerKind.Bank : CentralPartnerKind.Organization;
        FormattableString lockQuery = kind == CentralPartnerKind.Bank
            ? (FormattableString)$"""SELECT "Id" AS "Value" FROM central_bank_directory WHERE "Id"={partner} FOR UPDATE"""
            : (FormattableString)$"""SELECT "Id" AS "Value" FROM central_organization_directory WHERE "Id"={partner} FOR UPDATE""";
        if (await db.Database.SqlQuery<Guid>(lockQuery).SingleOrDefaultAsync(ct)==Guid.Empty ||
            !await EfPartnerStaffDelegations.AllowsAsync(db,kind,partner,actor,StaffCapability.Nominate,ct)) return false;
        var row=await FindForSubjectAsync(subject,ct);
        return row is not null && row.Category==(kind==CentralPartnerKind.Bank?"bank-manager":"organization-manager")
            && row.State=="created" && row.ActivationState=="activated" && row.ExpectedMobile==mobile
            && (kind==CentralPartnerKind.Bank?row.BankId==partner&&row.OrganizationId is null:row.OrganizationId==partner&&row.BankId is null)
            && row.BrokerageId is null
            && !await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"={subject} AND x."Id"<>{row.Id}) AS "Value"
                """).SingleAsync(ct);
    }


    public sealed class ScopedPartnerProvisioningRow
    {
        public Guid Id {get;set;}
        public string StaffDisplayName {get;set;}="";
        public string MobileSuffix {get;set;}="";
        public string State {get;set;}="";
        public string ActivationState {get;set;}="";
        public bool AccountBound {get;set;}
    }

    private static string ScopedCategory(CentralPartnerKind kind)=>kind==CentralPartnerKind.Bank?"bank-staff":"organization-staff";
    private static bool IsExactScopedPartnerStaff(CentralAccountProvisioningEntry? row,CentralPartnerKind kind,Guid partner,StaffDelegationActor actor)=>
        row is not null&&row.Category==ScopedCategory(kind)&&row.BrokerageId is null&&
        (kind==CentralPartnerKind.Bank?row.BankId==partner&&row.OrganizationId is null:row.OrganizationId==partner&&row.BankId is null)&&
        row.Subject?.ToString("D")!=actor.Subject;

    public async Task<List<ScopedPartnerProvisioningRow>?> ListScopedPartnerStaffAsync(CentralPartnerKind kind,Guid partner,StaffDelegationActor actor,string mobile,int page,int size,CancellationToken ct)
    {
        var category=ScopedCategory(kind);Guid? bank=kind==CentralPartnerKind.Bank?partner:null,organization=kind==CentralPartnerKind.Organization?partner:null;
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync(category,partner,actor,mobile,ct))return null;
        return await db.Database.SqlQuery<ScopedPartnerProvisioningRow>($"""
            SELECT p."Id",p."StaffDisplayName",right(p."ExpectedMobile",4) AS "MobileSuffix",p."State",p."ActivationState",
                (p."State"='created' AND p."ActivationState"='activated' AND EXISTS(SELECT 1 FROM users u WHERE u."OidcSubject"=p."Subject"::text)) AS "AccountBound"
            FROM central_account_provisioning p WHERE p."Category"={category}
                AND p."BankId" IS NOT DISTINCT FROM {bank} AND p."OrganizationId" IS NOT DISTINCT FROM {organization} AND p."BrokerageId" IS NULL
            ORDER BY p."RequestedAtUtc" DESC,p."Id" DESC LIMIT {size+1} OFFSET {(page-1)*size}
            """).ToListAsync(ct);
    }

    public async Task<CentralAccountProvisioningEntry?> ReadScopedPartnerStaffAsync(CentralPartnerKind kind,Guid partner,Guid id,StaffDelegationActor actor,string mobile,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync(ScopedCategory(kind),partner,actor,mobile,ct))return null;
        var row=await ReadAsync(id,ct);return IsExactScopedPartnerStaff(row,kind,partner,actor)?row:null;
    }

    public async Task<bool> AdmitScopedPartnerStaffActivationAsync(CentralPartnerKind kind,Guid partner,Guid id,Guid subject,StaffDelegationActor actor,string mobile,DateTimeOffset now,CancellationToken ct)
    {
        var category=ScopedCategory(kind);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync(category,partner,actor,mobile,ct))return false;
        var row=await ReadAsync(id,ct);
        if(!IsExactScopedPartnerStaff(row,kind,partner,actor)||row!.Subject!=subject)return false;
        var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_account_provisioning p SET "ActivationState"='pending',"ActivationActorId"={actor.UserId},"ActivationRequestedAtUtc"={now}
            WHERE p."Id"={id} AND p."Subject"={subject} AND p."Category"={category}
              AND p."BankId" IS NOT DISTINCT FROM {row.BankId} AND p."OrganizationId" IS NOT DISTINCT FROM {row.OrganizationId} AND p."BrokerageId" IS NULL
              AND p."State"='created' AND p."ActivationState"='not_started'
              AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            """,ct);
        if(changed!=1)return false;
        Audit(id,actor.UserId,"central_account_activation_admitted","explicit_partner_staff_activation",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }

    // Only after verified password and independently enabled provider evidence,
    // permit the current scope-pinned manager to bind the exact employee subject.
    // The existing nomination workflow remains independent; binding issues no role.
    public async Task<bool> BindScopedPartnerStaffIdentityAsync(CentralPartnerKind kind,Guid partner,Guid id,Guid subject,StaffDelegationActor actor,string mobile,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync(ScopedCategory(kind),partner,actor,mobile,ct))return false;
        var row=await ReadAsync(id,ct);
        if(!IsExactScopedPartnerStaff(row,kind,partner,actor)||row!.Subject!=subject||row.State!="created"||row.ActivationState!="activated"||
            string.IsNullOrWhiteSpace(row.StaffDisplayName))return false;
        if(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"={subject} AND p."Id"<>{id}) AS "Value"
            """).SingleAsync(ct))return false;
        var exactSubject=subject.ToString("D");
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO users ("Id","OidcSubject","CreatedAtUtc") VALUES ({Guid.NewGuid()},{exactSubject},{now})
            ON CONFLICT ("OidcSubject") DO NOTHING
            """,ct);
        var target=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM users WHERE "OidcSubject"={exactSubject} FOR UPDATE""").SingleOrDefaultAsync(ct);
        if(target==Guid.Empty||target==actor.UserId)return false;
        if(inserted==1)Audit(id,actor.UserId,"partner_staff_identity_bound","exact_provider_subject",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }

    public sealed class BrokerageProvisioningRow
    {
        public Guid Id { get; set; }
        public string StaffDisplayName { get; set; } = "";
        public string MobileSuffix { get; set; } = "";
        public string State { get; set; } = "";
        public string ActivationState { get; set; } = "";
        public bool MembershipPrepared { get; set; }
    }

    public async Task<List<BrokerageProvisioningRow>?> ListBrokerageStaffAsync(Guid partner,StaffDelegationActor actor,string mobile,int page,int size,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync("brokerage-staff",partner,actor,mobile,ct))return null;
        return await db.Database.SqlQuery<BrokerageProvisioningRow>($"""
            SELECT p."Id", p."StaffDisplayName", right(p."ExpectedMobile",4) AS "MobileSuffix",p."State",p."ActivationState",
              EXISTS(SELECT 1 FROM brokerage_staff s JOIN users u ON u."Id"=s."UserId"
                WHERE s."BrokerageId"={partner} AND u."OidcSubject"=p."Subject"::text AND s."Role" IS DISTINCT FROM 'manager') AS "MembershipPrepared"
            FROM central_account_provisioning p
            WHERE p."Category"='brokerage-staff' AND p."BrokerageId"={partner}
                AND p."BankId" IS NULL AND p."OrganizationId" IS NULL
            ORDER BY p."RequestedAtUtc" DESC,p."Id" DESC LIMIT {size+1} OFFSET {(page-1)*size}
            """).ToListAsync(ct);
    }

    public async Task<CentralAccountProvisioningEntry?> ReadBrokerageStaffAsync(Guid partner,Guid id,StaffDelegationActor actor,string mobile,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync("brokerage-staff",partner,actor,mobile,ct))return null;
        var row=await ReadAsync(id,ct);
        return IsExactBrokerageStaff(row,partner,actor)?row:null;
    }

    private static bool IsExactBrokerageStaff(CentralAccountProvisioningEntry? row,Guid partner,StaffDelegationActor actor)=>
        row is not null&&row.Category=="brokerage-staff"&&row.BrokerageId==partner&&row.BankId is null&&row.OrganizationId is null&&
        row.Subject?.ToString("D")!=actor.Subject;

    public async Task<bool> AdmitBrokerageStaffActivationAsync(Guid partner,Guid id,Guid subject,StaffDelegationActor actor,string mobile,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync("brokerage-staff",partner,actor,mobile,ct))return false;
        var row=await ReadAsync(id,ct);
        if(!IsExactBrokerageStaff(row,partner,actor)||row!.Subject!=subject)return false;
        var changed=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE central_account_provisioning p SET "ActivationState"='pending',"ActivationActorId"={actor.UserId},"ActivationRequestedAtUtc"={now}
            WHERE p."Id"={id} AND p."Subject"={subject} AND p."Category"='brokerage-staff' AND p."BrokerageId"={partner}
                AND p."State"='created' AND p."ActivationState"='not_started'
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
            """,ct);
        if(changed!=1)return false;
        Audit(id,actor.UserId,"central_account_activation_admitted","explicit_brokerage_staff_activation",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }

    // Only the scope-pinned activation endpoint calls this after re-reading enabled
    // account state and verified password evidence. A roster entry is deliberately
    // inactive and does not issue or substitute an identity-provider role.
    public async Task<bool> PrepareBrokerageStaffMembershipAsync(Guid partner,Guid id,Guid subject,StaffDelegationActor actor,string mobile,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await AllowsStaffProvisioningAsync("brokerage-staff",partner,actor,mobile,ct))return false;
        var row=await ReadAsync(id,ct);
        if(!IsExactBrokerageStaff(row,partner,actor)||row!.Subject!=subject||row.State!="created"||row.ActivationState!="activated"||
            string.IsNullOrWhiteSpace(row.StaffDisplayName))return false;
        if(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM central_account_provisioning p WHERE p."Subject"={subject} AND p."Id"<>{id}) AS "Value"
            """).SingleAsync(ct))return false;
        var exactSubject=subject.ToString("D");
        var bound=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO users ("Id","OidcSubject","CreatedAtUtc") VALUES ({Guid.NewGuid()},{exactSubject},{now})
            ON CONFLICT ("OidcSubject") DO NOTHING
            """,ct);
        var target=await db.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM users WHERE "OidcSubject"={exactSubject} FOR UPDATE""").SingleOrDefaultAsync(ct);
        if(target==Guid.Empty||target==actor.UserId)return false;
        if(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS(SELECT 1 FROM brokerage_staff s WHERE s."UserId"={target} AND
                (s."BrokerageId"<>{partner} OR s."Role"='manager')) AS "Value"
            """).SingleAsync(ct))return false;
        var inserted=await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO brokerage_staff ("BrokerageId","UserId","Role","IsActive","UpdatedAtUtc")
            VALUES ({partner},{target},NULL,false,{now}) ON CONFLICT DO NOTHING
            """,ct);
        if(bound==1)Audit(id,actor.UserId,"brokerage_staff_identity_bound","exact_provider_subject",now);
        if(inserted==1)Audit(id,actor.UserId,"brokerage_staff_membership_prepared","inactive_scoped_membership",now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }

    public async Task CompleteAsync(Guid id, Guid actor, string state, Guid? subject, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE central_account_provisioning SET "State" = {state}, "Subject" = {subject}, "CompletedAtUtc" = {now}
            WHERE "Id" = {id} AND "ActorId" = {actor} AND "State" = 'pending'
            """, ct);
        if (changed != 1) throw new InvalidOperationException("Provisioning completion not recorded.");
        Audit(id, actor, "central_account_provisioning_completed", state, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<bool> IsProvisionedSubjectAsync(Guid subject, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning WHERE "Subject" = {subject}) AS "Value" """).SingleAsync(ct);

    // Internal lookup only: a match identifies the intended account, never
    // verified phone ownership, an application identity, or login authority.
    public Task<Guid?> FindInitialPasswordRequestAsync(Guid subject, string mobile, CancellationToken ct) =>
        subject == Guid.Empty || string.IsNullOrEmpty(mobile) || mobile.Length != 11 ||
        !mobile.StartsWith("09", StringComparison.Ordinal) || !mobile.All(char.IsAsciiDigit)
            ? Task.FromResult<Guid?>(null)
            : db.Database.SqlQuery<Guid?>(
                $"""
                SELECT p."Id" AS "Value" FROM central_account_provisioning p
                WHERE p."State" = 'created' AND p."Subject" = {subject} AND p."ExpectedMobile" = {mobile}
                  AND NOT EXISTS (SELECT 1 FROM central_account_provisioning uncertain
                    WHERE uncertain."Subject" = p."Subject" AND uncertain."State" = 'unknown')
                """).SingleOrDefaultAsync(ct);

    public async Task<bool> AdmitActivationAsync(Guid id, Guid subject, Guid actor, DateTimeOffset now, CancellationToken ct, bool adminScopedStaff = false)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE central_account_provisioning p
            SET "ActivationState" = 'pending', "ActivationActorId" = {actor}, "ActivationRequestedAtUtc" = {now}
            WHERE p."Id" = {id} AND (p."ActorId" = {actor} OR ({adminScopedStaff} AND p."Category" IN ('bank-staff','organization-staff','brokerage-staff'))) AND p."Subject" = {subject}
              AND p."State" = 'created' AND p."ActivationState" = 'not_started'
              AND NOT EXISTS (SELECT 1 FROM central_account_provisioning u
                WHERE u."Subject" = p."Subject" AND u."State" = 'unknown')
            """, ct);
        if (changed != 1) return false;
        Audit(id, actor, "central_account_activation_admitted", "explicit_scoped_activation", now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task CompleteActivationAsync(Guid id, Guid actor, bool confirmed, DateTimeOffset now, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var state = confirmed ? "activated" : "unknown";
        var changed = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE central_account_provisioning SET "ActivationState" = {state}, "ActivationCompletedAtUtc" = {now}
            WHERE "Id" = {id} AND "ActivationActorId" = {actor} AND "ActivationState" = 'pending'
            """, ct);
        if (changed != 1) throw new InvalidOperationException("Activation completion not recorded.");
        Audit(id, actor, "central_account_activation_completed", state, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<bool> IsActivatedSubjectAsync(Guid subject, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM central_account_provisioning p
              WHERE p."Subject" = {subject} AND p."State" = 'created' AND p."ActivationState" = 'activated'
                AND NOT EXISTS (SELECT 1 FROM central_account_provisioning u
                    WHERE u."Subject" = p."Subject" AND u."State" = 'unknown')) AS "Value"
            """).SingleAsync(ct);

    // Read-only claim source for the issuer's existing authenticated user session.
    // The account must have completed explicit activation and internal mapping.
    public Task<string?> FindActivatedInternalStaffMobileAsync(Guid subject, CancellationToken ct) =>
        db.Database.SqlQuery<string>($"""
            SELECT p."ExpectedMobile" AS "Value" FROM central_account_provisioning p
            JOIN users u ON u."OidcSubject" = p."Subject"::text
            WHERE p."Subject" = {subject} AND p."Category" = 'internal-staff'
              AND p."State" = 'created' AND p."ActivationState" = 'activated'
              AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x
                WHERE x."Subject" = p."Subject" AND x."State" = 'unknown')
            """).SingleOrDefaultAsync(ct);

    // Phone evidence for the existing password-authenticated partner manager.
    // The category must come from the separately verified issuer role contract.
    public Task<string?> FindActivatedPartnerManagerMobileAsync(Guid subject, string category, CancellationToken ct) =>
        category is not ("bank-manager" or "organization-manager" or "brokerage-manager")
            ? Task.FromResult<string?>(null)
            : db.Database.SqlQuery<string>($"""
                SELECT p."ExpectedMobile" AS "Value" FROM central_account_provisioning p
                JOIN users u ON u."OidcSubject" = p."Subject"::text
                WHERE p."Subject" = {subject} AND p."Category" = {category}
                  AND p."State" = 'created' AND p."ActivationState" = 'activated'
                  AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x
                    WHERE x."Subject" = p."Subject" AND x."State" = 'unknown')
                """).SingleOrDefaultAsync(ct);

    // Employee phone evidence is distinct from manager evidence; only a current
    // activated scoped local membership can receive the dedicated employee claim.
    public Task<string?> FindActivatedBrokerageEmployeeMobileAsync(Guid subject,CancellationToken ct)=>
        db.Database.SqlQuery<string>($"""
            SELECT p."ExpectedMobile" AS "Value" FROM central_account_provisioning p
            JOIN users u ON u."OidcSubject"=p."Subject"::text
            JOIN brokerage_staff s ON s."UserId"=u."Id" AND s."BrokerageId"=p."BrokerageId"
            JOIN brokerage_partners b ON b."Id"=s."BrokerageId"
            WHERE p."Subject"={subject} AND p."Category"='brokerage-staff' AND p."State"='created' AND p."ActivationState"='activated'
                AND p."BankId" IS NULL AND p."OrganizationId" IS NULL AND b."IsActive" AND s."IsActive" AND s."Role" IN ('viewer','operations')
                AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                AND NOT EXISTS(SELECT 1 FROM brokerage_staff x WHERE x."UserId"=u."Id" AND x."IsActive" AND x."BrokerageId"<>b."Id")
            """).SingleOrDefaultAsync(ct);

    // Employee claim evidence is separate from the manager category. The current
    // scoped nomination, exact provisioned subject and local binding are required.
    public Task<string?> FindActivatedScopedPartnerEmployeeMobileAsync(CentralPartnerKind kind,Guid subject,CancellationToken ct)=>
        db.Database.SqlQuery<string>(kind==CentralPartnerKind.Bank
            ?(FormattableString)$"""
                SELECT p."ExpectedMobile" AS "Value" FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
                JOIN central_bank_staff_nominations n ON n."UserId"=u."Id" AND n."PartnerId"=p."BankId"
                WHERE p."Subject"={subject} AND p."Category"='bank-staff' AND p."State"='created' AND p."ActivationState"='activated'
                  AND p."OrganizationId" IS NULL AND p."BrokerageId" IS NULL AND n."CancelledAtUtc" IS NULL
                  AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                """
            :(FormattableString)$"""
                SELECT p."ExpectedMobile" AS "Value" FROM central_account_provisioning p JOIN users u ON u."OidcSubject"=p."Subject"::text
                JOIN central_organization_staff_nominations n ON n."UserId"=u."Id" AND n."PartnerId"=p."OrganizationId"
                WHERE p."Subject"={subject} AND p."Category"='organization-staff' AND p."State"='created' AND p."ActivationState"='activated'
                  AND p."BankId" IS NULL AND p."BrokerageId" IS NULL AND n."CancelledAtUtc" IS NULL
                  AND NOT EXISTS(SELECT 1 FROM central_account_provisioning x WHERE x."Subject"=p."Subject" AND x."Id"<>p."Id")
                """).SingleOrDefaultAsync(ct);

    public Task<Guid?> FindActivatedInternalStaffSubjectAsync(string mobile, CancellationToken ct) =>
        db.Database.SqlQuery<Guid?>($"""
            SELECT p."Subject" AS "Value" FROM central_account_provisioning p
            JOIN users u ON u."OidcSubject" = p."Subject"::text
            WHERE p."ExpectedMobile" = {mobile} AND p."Category" = 'internal-staff'
              AND p."State" = 'created' AND p."ActivationState" = 'activated'
              AND NOT EXISTS (SELECT 1 FROM central_account_provisioning x
                WHERE x."Subject" = p."Subject" AND x."State" = 'unknown')
            """).SingleOrDefaultAsync(ct);

    public static string HashUsername(string username) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(username.Trim().ToLowerInvariant())));

    // Check the independently read provider username, not browser input. Even a
    // lost create response with no subject must not reopen the generic enable path.
    public Task<bool> IsReservedUsernameAsync(string username, CancellationToken ct)
    {
        var hash = HashUsername(username);
        return db.Database.SqlQuery<bool>(
            $"""SELECT EXISTS (SELECT 1 FROM central_account_provisioning WHERE "UsernameHash" = {hash} AND "State" IN ('pending','created','unknown')) AS "Value" """).SingleAsync(ct);
    }

    // Existing identities retain their existing contract. Newly provisioned identities
    // are constrained by their durable category and exact registered partner.
    // Unknown evidence can only deny, never authorize an appointment.
    internal static Task<bool> MatchesAppointmentScopeAsync(CharkhooneDbContext db, Guid target,
        string category, Guid? partner, CancellationToken ct) =>
        db.Database.SqlQuery<bool>(
            $"""
            SELECT NOT EXISTS (
                SELECT 1 FROM central_account_provisioning p JOIN users u ON p."Subject"::text = u."OidcSubject"
                WHERE u."Id" = {target} AND (
                    p."State" <> 'created' OR p."ActivationState" <> 'activated' OR p."Category" <> {category}
                    OR COALESCE(p."BankId",p."OrganizationId",p."BrokerageId") IS DISTINCT FROM {partner}
                )
            ) AS "Value"
            """).SingleAsync(ct);

    private void Audit(Guid id, Guid actor, string action, string reason, DateTimeOffset now) =>
        db.AuditEvents.Add(new AuditEventRow { Id = Guid.NewGuid(), AggregateType = "CentralAccountProvisioning",
            AggregateId = id, ActorId = $"user:{actor:D}", Action = action, Reason = reason, OccurredAtUtc = now });
}
