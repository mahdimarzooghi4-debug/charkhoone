using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;

namespace Charkhoone.Infrastructure.Partners;
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GeneralPlatformSettings(string Name,string SupportEmail,string SupportPhone,
    [property:JsonRequired] bool AcceptNewCases,[property:JsonRequired] bool AcceptNewRegistration,
    [property:JsonRequired] bool Maintenance,string MaintenanceMessage)
{
    public bool IsValid() => RuntimePlatformSettings.ValidText(Name,120) &&
        RuntimePlatformSettings.ValidText(SupportEmail,160) && MailAddress.TryCreate(SupportEmail,out var mail) &&
        mail is not null && mail.Address==SupportEmail && SupportPhone is not null &&
        Regex.IsMatch(SupportPhone,@"^\+[1-9][0-9]{7,14}$") &&
        RuntimePlatformSettings.ValidText(MaintenanceMessage,500,true) && (!Maintenance||!string.IsNullOrWhiteSpace(MaintenanceMessage));
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WebsiteContentSettings(string HeroTitle,string HeroBody,string AudienceTitle,string ProcessTitle,string BenefitsTitle,string CtaTitle,string Address)
{
    public bool IsValid()=>RuntimePlatformSettings.ValidText(HeroTitle,120)&&RuntimePlatformSettings.ValidText(HeroBody,600)&&
        RuntimePlatformSettings.ValidText(AudienceTitle,120)&&RuntimePlatformSettings.ValidText(ProcessTitle,120)&&
        RuntimePlatformSettings.ValidText(BenefitsTitle,120)&&RuntimePlatformSettings.ValidText(CtaTitle,120)&&RuntimePlatformSettings.ValidText(Address,400);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CalculatorPlatformSettings(
    [property:JsonRequired] decimal MinDepositRial,[property:JsonRequired] decimal MaxDepositRial,
    [property:JsonRequired] decimal MinRentRial,[property:JsonRequired] decimal MaxRentRial,
    [property:JsonRequired] decimal ConversionRatio)
{
    public const decimal Limit=1000000000000000m;
    public bool IsValid()=>Whole(MinDepositRial)&&Whole(MaxDepositRial)&&Whole(MinRentRial)&&Whole(MaxRentRial)
        &&MinDepositRial<=MaxDepositRial&&MinRentRial<=MaxRentRial&&ConversionRatio>=0.000001m&&ConversionRatio<=1m;
    private static bool Whole(decimal value)=>value>=0&&value<=Limit&&decimal.Truncate(value)==value;
    public bool Allows(decimal cash,decimal rent)=>cash>=MinDepositRial&&cash<=MaxDepositRial&&rent>=MinRentRial&&rent<=MaxRentRial;
}
public sealed record SettingsSnapshot<T>(int Revision,T Value);
public sealed class SettingsDocumentRow
{
    public int Revision {get;set;}
    public string Json {get;set;}="";
}
public sealed class RuntimePlatformSettings(CharkhooneDbContext db)
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static bool ValidText(string? value,int max,bool allowEmpty=false)=>
        value is not null&&value.Length<=max&&!value.Any(char.IsControl)&&(allowEmpty||!string.IsNullOrWhiteSpace(value))&&value==value.Trim();

    public async Task<SettingsSnapshot<T>> ReadAsync<T>(string key,CancellationToken ct) where T:class
    {
        var row=await db.Database.SqlQuery<SettingsDocumentRow>($"""
            SELECT "Revision","Value"::text AS "Json" FROM admin_runtime_settings WHERE "Key"={key}
            """).SingleAsync(ct);
        return new(row.Revision,JsonSerializer.Deserialize<T>(row.Json,Json)??throw new InvalidOperationException("Missing settings document"));
    }
    public async Task<bool> WriteAsync<T>(string key,int revision,T value,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        var json=JsonSerializer.Serialize(value,Json);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE admin_runtime_settings SET "Value"=CAST({json} AS jsonb),"Revision"="Revision"+1
            WHERE "Key"={key} AND "Revision"={revision}
            """,ct);
        if(count!=1)return false;
        Audit(actor,now,key+"_saved");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
    public async Task<bool> PublishWebsiteAsync(int expectedDraft,int expectedLive,Guid actor,DateTimeOffset now,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var draft=await db.Database.SqlQuery<SettingsDocumentRow>($"""
            SELECT "Revision","Value"::text AS "Json" FROM admin_runtime_settings WHERE "Key"='website-draft' FOR UPDATE
            """).SingleAsync(ct);
        if(draft.Revision!=expectedDraft)return false;
        var count=await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE admin_runtime_settings SET "Value"=CAST({draft.Json} AS jsonb),"Revision"="Revision"+1
            WHERE "Key"='website-live' AND "Revision"={expectedLive}
            """,ct);
        if(count!=1)return false;
        Audit(actor,now,"website_published");
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
    private void Audit(Guid actor,DateTimeOffset now,string action)=>
        db.AuditEvents.Add(new AuditEventRow {Id=Guid.NewGuid(),AggregateId=Guid.Parse("ceb3f3c3-51f7-453d-9e03-5126be0fe090"),
            AggregateType="PlatformSettings",ActorId=$"user:{actor:D}",Action=action,Reason="admin_settings",OccurredAtUtc=now});
}
