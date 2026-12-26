using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.CreditApplications;

// Only the customer-confirmed summary is persisted, not authoritative contract evidence.
// Separate AEAD domain/key from the encrypted national-ID profile.
public static class CustomerIntakeSummary
{
    public sealed record Field(string Value, int Page);
    public sealed class Stored
    {
        public Guid ApplicationId { get; set; }
        public Guid UserId { get; set; }
        public Guid Revision { get; set; }
        public byte[] Ciphertext { get; set; } = [];
        public string? BankConsentRevision { get; set; }
    }
    private static readonly string[] Fields = ["trackingCode","owner","tenant","start","end","depositRial","rentRial","address","postalCode","plate","unit"];
    private static readonly string[] Required = ["trackingCode","owner","tenant","start","end","depositRial","rentRial"];
    public static bool Valid(IReadOnlyDictionary<string,Field>? summary)
    {
        if(summary is null || summary.Count>Fields.Length || !Required.All(summary.ContainsKey))return false;
        foreach(var (name,field) in summary)
        {
            if(!Fields.Contains(name)||field is null||field.Page is not (1 or 2)||string.IsNullOrWhiteSpace(field.Value)||field.Value.Length>280||field.Value.Any(char.IsControl))return false;
            if(name=="trackingCode" && (field.Page!=1||field.Value.Length!=13||!field.Value.All(char.IsAsciiDigit)))return false;
            if(name is "depositRial" or "rentRial" && (!field.Value.All(char.IsAsciiDigit)||!decimal.TryParse(field.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var amount)||amount<0||amount>1_000_000_000_000_000m))return false;
        }
        return true;
    }
    public static Task<Stored?> ReadAsync(CharkhooneDbContext db,Guid app, CancellationToken ct)=>
        db.Database.SqlQuery<Stored>($"""SELECT application_id AS "ApplicationId",user_id AS "UserId",revision AS "Revision",ciphertext AS "Ciphertext",bank_consent_revision AS "BankConsentRevision" FROM public.customer_intake_summaries WHERE application_id={app}""").SingleOrDefaultAsync(ct);
    private static byte[] Key(byte[] root)=>HMACSHA256.HashData(root,"charkhoone:customer-intake-summary:v1"u8);
    private static byte[] Aad(Guid app,Guid user,Guid revision)=>Encoding.UTF8.GetBytes($"intake:v1:{app:D}:{user:D}:{revision:D}");
    public static byte[] Encrypt(Guid app,Guid user,Guid revision,IReadOnlyDictionary<string,Field> data,byte[] root)
    {
        var key=Key(root);var payload=JsonSerializer.SerializeToUtf8Bytes(data.OrderBy(x=>x.Key,StringComparer.Ordinal).ToDictionary());
        try { var result=new byte[29+payload.Length];result[0]=1;RandomNumberGenerator.Fill(result.AsSpan(1,12));
            using var aes=new AesGcm(key,16);aes.Encrypt(result.AsSpan(1,12),payload,result.AsSpan(13,payload.Length),result.AsSpan(13+payload.Length,16),Aad(app,user,revision));return result;
        } finally {CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(payload);}
    }
    public static Dictionary<string,Field>? Decrypt(Stored stored,byte[] root)
    {
        var blob=stored.Ciphertext;if(blob.Length<30||blob.Length>32768||blob[0]!=1)return null;
        var key=Key(root);var plaintext=new byte[blob.Length-29];
        try {using var aes=new AesGcm(key,16);aes.Decrypt(blob.AsSpan(1,12),blob.AsSpan(13,plaintext.Length),blob.AsSpan(13+plaintext.Length,16),plaintext,Aad(stored.ApplicationId,stored.UserId,stored.Revision));
            var fields=JsonSerializer.Deserialize<Dictionary<string,Field>>(plaintext);return Valid(fields)?fields:null;
        } catch(CryptographicException){return null;} catch(JsonException){return null;}
        finally {CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(plaintext);}
    }
    // Server-issued revision is bound to the exact plan, trusted contract, and
    // external eligibility result. Reconciliation must compare it under lock.
    public static string BankRevision(Stored intake,CreditApplicationRow app,CreditEligibilityAssessmentRow eligibility,LeaseContractTermsRow terms,BankLoanPlanVersionRow plan)
    {
        var snapshot=new {intake.Revision,ApplicationId=app.Id,app.ApplicantUserId,app.BankLoanPlanId,app.BankLoanPlanVersion,EligibilityId=eligibility.Id,eligibility.Status,eligibility.ExternalSubGrade,eligibility.FullDepositEquivalentRial,eligibility.LoanRatio,eligibility.MaximumEligibleLoanRial,eligibility.UpdatedAtUtc,terms.ContractId,terms.CashDepositRial,terms.MonthlyRentRial,ContractDeposit=terms.FullDepositEquivalentRial,ContractTerm=terms.TermMonths,terms.CapturedAtUtc,PlanRowId=plan.Id,plan.BankId,plan.InterestTerms,PlanTerm=plan.TermMonths};
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));
    }
}
