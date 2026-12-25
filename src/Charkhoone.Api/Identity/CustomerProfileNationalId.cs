using System.Security.Cryptography;
using System.Text;
using Charkhoone.Infrastructure.IdentityVerification;
using Charkhoone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Api.Identity;

// This self-declared profile value is separate from authoritative identity proof.
// Only encrypted ciphertext is persisted, and the owner sees masked readback.
public static class CustomerProfileNationalId
{
    public sealed class CipherRow { public byte[] Ciphertext { get; set; } = []; public DateTimeOffset UpdatedAtUtc { get; set; } }

    public static string? Normalize(string? input)
    {
        if (input is null || input.Length > 32) return null;
        var value = new string(input.Trim().Select(c => c switch
        {
            >= '\u06f0' and <= '\u06f9' => (char)('0'+c-'\u06f0'),
            >= '\u0660' and <= '\u0669' => (char)('0'+c-'\u0660'),
            _ => c,
        }).ToArray());
        return EfPhoneNationalMatchService.ValidNationalId(value) ? value : null;
    }

    public static byte[]? ReadKey(IConfiguration config)
    {
        var encoded=config["CustomerProfile:NationalIdEncryptionKey"];
        if (string.IsNullOrWhiteSpace(encoded)) return null;
        try
        {
            var key=Convert.FromBase64String(encoded);
            if (key.Length==32) return key;
            CryptographicOperations.ZeroMemory(key);return null;
        }
        catch (FormatException) { return null; }
    }

    public static byte[] Encrypt(Guid userId,string nationalId,byte[] key)
    {
        var result=new byte[39];result[0]=1;
        RandomNumberGenerator.Fill(result.AsSpan(1,12));
        var plaintext=Encoding.ASCII.GetBytes(nationalId);
        try
        {
            using var cipher=new AesGcm(key,16);
            cipher.Encrypt(result.AsSpan(1,12),plaintext,result.AsSpan(13,10),result.AsSpan(23,16),AssociatedData(userId));
            return result;
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public static string? Decrypt(Guid userId,byte[] ciphertext,byte[]? key)
    {
        if (key is null || ciphertext.Length!=39 || ciphertext[0]!=1) return null;
        byte[] plaintext=new byte[10];
        try
        {
            using var cipher=new AesGcm(key,16);
            cipher.Decrypt(ciphertext.AsSpan(1,12),ciphertext.AsSpan(13,10),ciphertext.AsSpan(23,16),plaintext,AssociatedData(userId));
            var value=Encoding.ASCII.GetString(plaintext);
            return EfPhoneNationalMatchService.ValidNationalId(value)?value:null;
        }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    private static byte[] AssociatedData(Guid userId)=>Encoding.ASCII.GetBytes("charkhoone:profile-national-id:v1:"+userId.ToString("D"));

    public static Task<CipherRow?> ReadAsync(CharkhooneDbContext db,Guid userId,CancellationToken ct)=>
        db.Database.SqlQuery<CipherRow>($"""SELECT ciphertext AS "Ciphertext", updated_at AS "UpdatedAtUtc" FROM public.customer_profile_national_id WHERE user_id={userId}""").SingleOrDefaultAsync(ct);

}
