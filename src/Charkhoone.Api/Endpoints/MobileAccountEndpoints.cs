using System.Security.Claims;
using System.Security.Cryptography;
using System.Buffers;
using System.Text.Json;
using Charkhoone.Api.Identity;
using Charkhoone.Application.CreditApplications;
using Charkhoone.Application.IdentityVerification;
using Charkhoone.Api.Security;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Endpoints;

public static class MobileAccountEndpoints
{
    public static RouteGroupBuilder MapMobileAccountEndpoints(this RouteGroupBuilder api)
    {
        var account = api.MapGroup("/mobile/account").RequireAuthorization();
        account.MapPost("/activate", ActivateAsync);
        account.MapGet("/identity-status", GetIdentityStatusAsync);
        account.MapGet("/national-id", ReadNationalIdAsync);
        account.MapPut("/national-id", SaveNationalIdAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        account.MapPost("/identity/verify", VerifyPhoneNationalMatchAsync)
            .RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);

        account.MapGet("", GetAsync);
        account.MapPut("/name", UpdateNameAsync);
        account.MapPut("/photo", UpdatePhotoAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        account.MapDelete("/photo", DeletePhotoAsync).RequireRateLimiting(ApiRateLimitPolicies.SensitiveMutation);
        return api;
    }

    public sealed record VerifyPhoneNationalRequest(string? NationalId, bool Confirm);

    // Identity evidence requires a claim from a trusted OIDC issuer, not a
    // user-entered phone or an unverified OTP screen.
    private static string? VerifiedPhone(ClaimsPrincipal principal) =>
        string.Equals(principal.FindFirst("phone_number_verified")?.Value, "true",
            StringComparison.OrdinalIgnoreCase)
            ? principal.FindFirst("phone_number")?.Value : null;

    private static async Task<IResult> GetIdentityStatusAsync(
        ClaimsPrincipal principal,
        IUserIdentityLookup lookup,
        IPhoneNationalMatchService matches,
        CancellationToken ct)
    {
        var userId = await UserIdAsync(principal, lookup, ct);
        if (userId is null) return Results.Forbid();
        var phone = VerifiedPhone(principal);
        var verified = phone is not null &&
            await matches.IsVerifiedForPhoneAsync(userId.Value, phone, ct);
        return Results.Ok(new
        {
            verified,
            status = verified ? "Verified" : "Unverified",
            requiresVerifiedPhone = phone is null,
            initiatedNewInquiry = false,
        });
    }

    public sealed record SaveNationalIdRequest(string? NationalId);
    private static async Task<IResult> ReadNationalIdAsync(ClaimsPrincipal principal, IUserIdentityLookup lookup,
        IPhoneNationalMatchService matches, CharkhooneDbContext db, IConfiguration config, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        var userId=await UserIdAsync(principal,lookup,ct);
        if(userId is null)return Results.Forbid();
        var row=await CustomerProfileNationalId.ReadAsync(db,userId.Value,ct);
        var key=CustomerProfileNationalId.ReadKey(config);
        try
        {
            if(row is null)return Results.Ok(new {saved=false,nationalIdMasked=(string?)null,verified=false,canSave=key is not null});
            var value=CustomerProfileNationalId.Decrypt(userId.Value,row.Ciphertext,key);
            if(value is null)return Results.StatusCode(503);
            return await NationalIdViewAsync(userId.Value,value,principal,matches,ct);
        }
        finally { if(key is not null)CryptographicOperations.ZeroMemory(key); }
    }

    private static async Task<IResult> SaveNationalIdAsync(SaveNationalIdRequest input, ClaimsPrincipal principal,
        IUserIdentityLookup lookup,IPhoneNationalMatchService matches,CharkhooneDbContext db,IConfiguration config,HttpContext http,CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"]="no-store";
        var userId=await UserIdAsync(principal,lookup,ct);
        if(userId is null)return Results.Forbid();
        var nationalId=CustomerProfileNationalId.Normalize(input.NationalId);
        if(nationalId is null)return Results.BadRequest(new {code="invalid_national_id"});
        var key=CustomerProfileNationalId.ReadKey(config);
        if(key is null)return Results.StatusCode(503);
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(ct);
            var user=await db.Users.FromSqlInterpolated($"SELECT * FROM users WHERE \"Id\" = {userId.Value} FOR UPDATE").SingleOrDefaultAsync(ct);
            if(user is null)return Results.Forbid();
            var current=await CustomerProfileNationalId.ReadAsync(db,userId.Value,ct);
            if(current is not null && CustomerProfileNationalId.Decrypt(userId.Value,current.Ciphertext,key) is null)
                return Results.StatusCode(503); // a missing/rotated key must not silently overwrite existing data
            var ciphertext=CustomerProfileNationalId.Encrypt(userId.Value,nationalId,key);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO public.customer_profile_national_id (user_id,ciphertext,updated_at)
                VALUES ({userId.Value},{ciphertext},clock_timestamp())
                ON CONFLICT (user_id) DO UPDATE SET ciphertext=EXCLUDED.ciphertext,updated_at=EXCLUDED.updated_at
                """,ct);
            await tx.CommitAsync(ct);
            return await NationalIdViewAsync(userId.Value,nationalId,principal,matches,ct);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static async Task<IResult> NationalIdViewAsync(Guid userId,string value,ClaimsPrincipal principal,
        IPhoneNationalMatchService matches,CancellationToken ct)
    {
        var phone=VerifiedPhone(principal);
        // Read-only exact-pair proof; never starts an identity provider inquiry.
        var verified=phone is not null && await matches.IsVerifiedForPairAsync(userId,phone,value,ct);
        return Results.Ok(new {saved=true,nationalIdMasked="••••••"+value[^4..],verified,canSave=true});
    }

    private static async Task<IResult> VerifyPhoneNationalMatchAsync(
        VerifyPhoneNationalRequest request,
        ClaimsPrincipal principal,
        IUserIdentityLookup lookup,
        IPhoneNationalMatchService matches,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (!request.Confirm || string.IsNullOrWhiteSpace(request.NationalId))
            return Results.BadRequest(new { code = "explicit_identity_match_confirmation_required" });
        var userId = await UserIdAsync(principal, lookup, ct);
        if (userId is null) return Results.Forbid();

        var phone = VerifiedPhone(principal);
        if (phone is null)
            return Results.Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Trusted OIDC phone verification is required.",
                extensions: new Dictionary<string, object?> { ["code"] = "verified_oidc_phone_required" });

        var result = await matches.VerifyAsync(
            userId.Value, phone, request.NationalId, clock.GetUtcNow(), ct);
        return result.Status switch
        {
            PhoneNationalMatchProcessStatus.Verified
                or PhoneNationalMatchProcessStatus.AlreadyVerified
                => Results.Ok(new { verified = true, status = result.Status.ToString() }),
            PhoneNationalMatchProcessStatus.InvalidInput
                => Results.BadRequest(new { code = "invalid_identity_match_input" }),
            PhoneNationalMatchProcessStatus.UserNotFound => Results.Forbid(),
            PhoneNationalMatchProcessStatus.Mismatch
                => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "Mobile and national identification did not match.",
                    extensions: new Dictionary<string, object?> { ["code"] = "identity_match_mismatch" }),
            PhoneNationalMatchProcessStatus.NotConfigured
                => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Authoritative phone ownership verification is unavailable.",
                    extensions: new Dictionary<string, object?> { ["code"] = "identity_match_provider_unconfigured" }),
            _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Phone ownership verification could not be completed.",
                extensions: new Dictionary<string, object?> { ["code"] = "identity_match_indeterminate" }),
        };
    }

    private static async Task<Guid?> UserIdAsync(ClaimsPrincipal principal, IUserIdentityLookup lookup, CancellationToken ct)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        return string.IsNullOrWhiteSpace(subject) ? null : await lookup.FindInternalUserIdAsync(subject, ct);
    }

    private static async Task<IResult> ActivateAsync(ClaimsPrincipal principal, CharkhooneDbContext db, CancellationToken ct)
    {
        var subject = principal.FindFirst("sub")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 256)
            return Results.Unauthorized();
        // Unique OIDC subject makes simultaneous first-login requests idempotent.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO users (\"Id\", \"OidcSubject\", \"CreatedAtUtc\") VALUES ({Guid.NewGuid()}, {subject}, {DateTimeOffset.UtcNow}) ON CONFLICT (\"OidcSubject\") DO NOTHING",
            ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetAsync(ClaimsPrincipal principal, IUserIdentityLookup lookup, CharkhooneDbContext db, CancellationToken ct)
    {
        var userId = await UserIdAsync(principal, lookup, ct);
        if (userId is null) return Results.Forbid();
        var user = await db.Users.AsNoTracking().Where(x => x.Id == userId.Value)
            .Select(x => new { x.PreferredName, x.AvatarDataUrl }).SingleOrDefaultAsync(ct);
        return user is null ? Results.Forbid() : Results.Ok(user);
    }

    private static async Task<IResult> UpdateNameAsync(NameRequest input, ClaimsPrincipal principal, IUserIdentityLookup lookup, CharkhooneDbContext db, CancellationToken ct)
    {
        var name = input.PreferredName?.Trim();
        if (name is null || name.Length is < 2 or > 120 || name.Any(char.IsControl))
            return Results.BadRequest(new { code = "invalid_preferred_name" });
        var userId = await UserIdAsync(principal, lookup, ct);
        if (userId is null) return Results.Forbid();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId.Value, ct);
        if (user is null) return Results.Forbid();
        user.PreferredName = name;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { user.PreferredName, user.AvatarDataUrl });
    }

    public const int MaxProfilePhotoBytes=500_000;
    private const int MaxPhotoBase64Length=((MaxProfilePhotoBytes+2)/3)*4;
    private const int MaxPhotoJsonBytes=700_000;
    private static readonly JsonSerializerOptions PhotoJsonOptions=new(JsonSerializerDefaults.Web);

    private static async Task<IResult> UpdatePhotoAsync(HttpContext http, ClaimsPrincipal principal, IUserIdentityLookup lookup, CharkhooneDbContext db, CancellationToken ct)
    {
        var userId=await UserIdAsync(principal,lookup,ct);
        if(userId is null)return Results.Forbid();
        var request=http.Request;
        if(!request.HasJsonContentType())return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if(request.ContentLength>MaxPhotoJsonBytes)return Results.Json(new {code="photo_too_large",maxBytes=MaxProfilePhotoBytes},statusCode:StatusCodes.Status413PayloadTooLarge);
        // Bound the request even for chunked transfer before JSON/base64 allocation.
        // The buffer contains private picture data and is cleared when returned.
        var buffer=ArrayPool<byte>.Shared.Rent(MaxPhotoJsonBytes+1);
        PhotoRequest? input;
        try
        {
            var length=0;
            while(length<=MaxPhotoJsonBytes)
            {
                var read=await request.Body.ReadAsync(buffer.AsMemory(length,MaxPhotoJsonBytes+1-length),ct);
                if(read==0)break;
                length+=read;
            }
            if(length>MaxPhotoJsonBytes)return Results.Json(new {code="photo_too_large",maxBytes=MaxProfilePhotoBytes},statusCode:StatusCodes.Status413PayloadTooLarge);
            try { input=JsonSerializer.Deserialize<PhotoRequest>(buffer.AsSpan(0,length),PhotoJsonOptions); }
            catch(JsonException){return Results.BadRequest(new {code="invalid_photo"});}
        }
        finally { ArrayPool<byte>.Shared.Return(buffer,clearArray:true); }
        var value=input?.DataUrl;
        if(value is null)return Results.BadRequest(new {code="invalid_photo"});
        var comma=value.IndexOf(',');
        if(comma<0||comma>30)return Results.BadRequest(new {code="invalid_photo"});
        var prefix=value[..comma];
        if(prefix is not ("data:image/jpeg;base64" or "data:image/png;base64" or "data:image/webp;base64"))
            return Results.BadRequest(new {code="unsupported_photo_type"});
        var encoded=value.AsSpan(comma+1);
        if(encoded.Length>MaxPhotoBase64Length)return Results.BadRequest(new {code="photo_too_large",maxBytes=MaxProfilePhotoBytes});
        if(encoded.IsEmpty||encoded.Length%4!=0)return Results.BadRequest(new {code="invalid_photo"});
        var padding=encoded[^1]=='='?(encoded[^2]=='='?2:1):0;
        var decodedLength=encoded.Length/4*3-padding;
        if(decodedLength>MaxProfilePhotoBytes)return Results.BadRequest(new {code="photo_too_large",maxBytes=MaxProfilePhotoBytes});
        if(decodedLength<16)return Results.BadRequest(new {code="invalid_photo"});
        // Convert.TryFromBase64Chars allows whitespace; require canonical payload length.
        var bytes=new byte[decodedLength];
        if(!Convert.TryFromBase64Chars(encoded,bytes,out var written)||written!=decodedLength||!IsValidImage(prefix,bytes))
            return Results.BadRequest(new {code="invalid_photo"});
        var user=await db.Users.SingleOrDefaultAsync(x=>x.Id==userId.Value,ct);
        if(user is null)return Results.Forbid();
        user.AvatarDataUrl=value;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new {user.PreferredName,user.AvatarDataUrl});
    }

    private static bool IsValidImage(string prefix, byte[] bytes) => prefix switch
    {
        "data:image/jpeg;base64" => bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff && bytes[^2] == 0xff && bytes[^1] == 0xd9,
        "data:image/png;base64" => bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "data:image/webp;base64" => bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8),
        _ => false,
    };

    private static async Task<IResult> DeletePhotoAsync(ClaimsPrincipal principal, IUserIdentityLookup lookup, CharkhooneDbContext db, CancellationToken ct)
    {
        var userId = await UserIdAsync(principal, lookup, ct);
        if (userId is null) return Results.Forbid();
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId.Value, ct);
        if (user is null) return Results.Forbid();
        user.AvatarDataUrl = null;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { user.PreferredName, user.AvatarDataUrl });
    }
}

public sealed record NameRequest(string? PreferredName);
public sealed record PhotoRequest(string? DataUrl);
