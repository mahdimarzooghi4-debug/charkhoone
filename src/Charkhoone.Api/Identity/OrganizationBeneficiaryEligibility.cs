using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Infrastructure.IdentityVerification;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Identity;

// Only the authenticated user's current locally encrypted national ID, matching
// fresh external evidence for the OIDC-verified phone, can unlock a roster row.
// No lookup by phone alone, no new paid inquiry, and no roster values returned.
public static class OrganizationBeneficiaryEligibility
{
    public static bool Enabled(IConfiguration config) =>
        config.GetValue<bool>("CentralPartnerDirectory:OrganizationsEnabled") &&
        config.GetValue<bool>("OrganizationBeneficiaryRoster:Enabled");

    internal static byte[]? ReadKey(IConfiguration config)
    {
        try {
            var key=Convert.FromBase64String(config["OrganizationBeneficiaryRoster:HmacKey"]??"");
            if(key.Length==32 && key.Any(b=>b!=0))return key;
            CryptographicOperations.ZeroMemory(key);
        } catch(FormatException) { }
        return null;
    }
    internal static byte[] NationalDigest(byte[] key,string nationalId)=>
        HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("charkhoone:organization-beneficiary:v1:"+nationalId));
    internal static byte[] MobileDigest(byte[] key,string phone)=>
        HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("charkhoone:organization-beneficiary:mobile:v1:"+phone));
    internal static byte[] Fingerprint(byte[] key)=>
        HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("charkhoone:organization-beneficiary:key-check:v1"));

    internal static async Task<bool> KeyMatchesAsync(CharkhooneDbContext db,byte[] key,bool initialize,CancellationToken ct)
    {
        var tag=Fingerprint(key);
        try {
            if(initialize) await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.organization_beneficiary_roster_key (singleton,"KeyFingerprint")
                VALUES (true,{tag}) ON CONFLICT(singleton) DO NOTHING
                """,ct);
            return await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS(SELECT 1 FROM public.organization_beneficiary_roster_key
                WHERE singleton AND "KeyFingerprint"={tag}) AS "Value"
                """).SingleAsync(ct);
        } finally { CryptographicOperations.ZeroMemory(tag); }
    }

    /// <summary>
    /// Returns only organization IDs eligible now; callers must apply exact scope
    /// and never return this list to a customer. Invoke inside the same transaction
    /// for mutating selection/consent to serialize a concurrent roster revocation
    /// and profile change. It does not re-evaluate an already accepted obligation.
    /// </summary>
    public static async Task<Guid[]> ReadEligibleOrganizationIdsAsync(CharkhooneDbContext db,IConfiguration config,
        IPhoneNationalMatchService matches,ClaimsPrincipal principal,Guid userId,CancellationToken ct)
    {
        if(!Enabled(config)||userId==Guid.Empty||principal.Identity?.IsAuthenticated!=true||
            !principal.HasClaim("charkhoone_roles","customer")||
            principal.FindAll("charkhoone_roles").Any(x=>x.Value!="customer")||
            principal.FindFirstValue("sub") is not {Length:>0 and <=256} subject||
            !string.Equals(principal.FindFirstValue("phone_number_verified"),"true",StringComparison.OrdinalIgnoreCase)||
            EfPhoneNationalMatchService.NormalizeMobile(principal.FindFirstValue("phone_number")) is not {} phone)return [];
        var key=ReadKey(config);var profileKey=CustomerProfileNationalId.ReadKey(config);
        try {
            if(key is null||profileKey is null)return [];
            var inTransaction=db.Database.CurrentTransaction is not null;
            // Profile writes also lock the user row; take a lock only when the caller
            // owns the encompassing transaction, and always bind exactly to sub.
            var own=inTransaction?
                await db.Database.SqlQuery<Guid>($"""
                    SELECT "Id" AS "Value" FROM public.users WHERE "Id"={userId} AND "OidcSubject"={subject} FOR SHARE
                    """).ToListAsync(ct):
                await db.Database.SqlQuery<Guid>($"""
                    SELECT "Id" AS "Value" FROM public.users WHERE "Id"={userId} AND "OidcSubject"={subject}
                    """).ToListAsync(ct);
            if(own.Count!=1||!await KeyMatchesAsync(db,key,false,ct))return [];
            var profile=await CustomerProfileNationalId.ReadAsync(db,userId,ct);
            var national=profile is null?null:CustomerProfileNationalId.Decrypt(userId,profile.Ciphertext,profileKey);
            if(national is null||!await matches.IsVerifiedForPairAsync(userId,phone,national,ct))return [];
            var digest=NationalDigest(key,national);
            var mobileDigest=MobileDigest(key,phone);
            try {
                var ids=inTransaction?
                    await db.Database.SqlQuery<Guid>($"""
                        SELECT "OrganizationId" AS "Value" FROM public.organization_beneficiary_roster
                        WHERE "NationalDigest"={digest} AND ("MobileDigest" IS NULL OR "MobileDigest"={mobileDigest}) AND "RevokedAtUtc" IS NULL ORDER BY "OrganizationId" FOR SHARE
                        """).ToListAsync(ct):
                    await db.Database.SqlQuery<Guid>($"""
                        SELECT "OrganizationId" AS "Value" FROM public.organization_beneficiary_roster
                        WHERE "NationalDigest"={digest} AND ("MobileDigest" IS NULL OR "MobileDigest"={mobileDigest}) AND "RevokedAtUtc" IS NULL ORDER BY "OrganizationId"
                        """).ToListAsync(ct);
                return ids.Distinct().ToArray();
            } finally { CryptographicOperations.ZeroMemory(digest); CryptographicOperations.ZeroMemory(mobileDigest); }
        } finally {
            if(key is not null)CryptographicOperations.ZeroMemory(key);
            if(profileKey is not null)CryptographicOperations.ZeroMemory(profileKey);
        }
    }
}
