using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Charkhoone.Infrastructure.Persistence;
using Charkhoone.Domain.Finance;

namespace Charkhoone.Infrastructure.Partners;

// Exact bank-authored proposed conditions. These remain draft-only until the
// application, eligibility, contract schedule, and funding gates enforce them.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BankPlanDraftDetails(string Scope, int TermMonths, string AnnualRatePercent,
    string MinFinanceToman, string MaxFinanceToman, string TotalResourcesToman,
    string StartsOn, string EndsOn, string[] Grades, Guid[] OrganizationIds)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    { "scope","termMonths","annualRatePercent","minFinanceToman","maxFinanceToman","totalResourcesToman",
      "startsOn","endsOn","grades","organizationIds" };

    public static BankPlanDraftDetails? Parse(string? json)
    {
        if (json is null || json.Length is < 2 or > 8192) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject())
                if (!Fields.Contains(p.Name) || !seen.Add(p.Name)) return null;
            if (!seen.SetEquals(Fields)) return null;
            var v = doc.RootElement.Deserialize<BankPlanDraftDetails>(JsonOptions);
            if (v is null || v.Scope is not ("Public" or "Organizational") || v.TermMonths is < 1 or > BankLoanPlanVersion.MaximumTermMonths ||
                !TryAmount(v.MinFinanceToman,out var min) || !TryAmount(v.MaxFinanceToman,out var max) ||
                !TryAmount(v.TotalResourcesToman,out var total) || min > max || max > total ||
                !TryRate(v.AnnualRatePercent,out var rate) ||
                !DateOnly.TryParseExact(v.StartsOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start) ||
                !DateOnly.TryParseExact(v.EndsOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end) ||
                start > end ||
                v.Grades is null || v.Grades.Length is < 1 or > 15 ||
                v.Grades.Any(g=>g is null || g.Length!=2 || g[0] is < 'A' or > 'E' || g[1] is < '1' or > '3') ||
                v.Grades.Distinct(StringComparer.Ordinal).Count()!=v.Grades.Length ||
                v.OrganizationIds is null || v.OrganizationIds.Length>100 ||
                v.OrganizationIds.Any(x=>x==Guid.Empty) || v.OrganizationIds.Distinct().Count()!=v.OrganizationIds.Length ||
                (v.Scope=="Public"?v.OrganizationIds.Length!=0:v.OrganizationIds.Length==0))return null;
            return v with {
                AnnualRatePercent = rate.ToString("0.####",CultureInfo.InvariantCulture),
                MinFinanceToman = min.ToString(CultureInfo.InvariantCulture),
                MaxFinanceToman = max.ToString(CultureInfo.InvariantCulture),
                TotalResourcesToman = total.ToString(CultureInfo.InvariantCulture),
                Grades = v.Grades.Order(StringComparer.Ordinal).ToArray(),
                OrganizationIds = v.OrganizationIds.Order().ToArray()
            };
        }
        catch (JsonException) { return null; }
    }

    private static bool TryAmount(string? value,out decimal amount)
    {
        amount=0;
        return value is {Length:>0 and <=18} && value.All(char.IsAsciiDigit) &&
            decimal.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out amount) && amount>0;
    }
    private static bool TryRate(string? value,out decimal rate)
    {
        rate=0;
        return value is {Length:>0 and <=8} && value.All(c=>char.IsAsciiDigit(c)||c=='.') &&
            decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out rate) &&
            rate is >=0 and <=100 && rate==decimal.Round(rate,4);
    }
    public string CanonicalJson()=>JsonSerializer.Serialize(this,JsonOptions);
    public async Task<bool> OrganizationsExistAsync(CharkhooneDbContext db,CancellationToken ct)
    {
        if(OrganizationIds.Length==0)return true;
        var count=await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM central_organization_directory
            WHERE "Id" = ANY({OrganizationIds})
            """).SingleAsync(ct);
        return count==OrganizationIds.Length;
    }
}
