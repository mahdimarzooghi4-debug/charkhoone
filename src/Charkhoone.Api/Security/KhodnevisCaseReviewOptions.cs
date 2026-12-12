using System.Security.Claims;

namespace Charkhoone.Api.Security;

public sealed class KhodnevisCaseReviewOptions(IConfiguration configuration)
{
    private readonly IConfigurationSection section = configuration.GetSection("KhodnevisCaseReview");

    public const string Analyst = "bank-credit-analyst";
    public const string Supervisor = "bank-credit-supervisor";
    public bool Enabled => section.GetValue<bool>("Enabled");

    public bool MayAct(ClaimsPrincipal principal, string bankId, string role)
    {
        if (principal.Identity?.IsAuthenticated != true) return false;
        var subject = principal.FindFirstValue("sub");
        return subject is not null
            && principal.HasClaim("role", role)
            && IsAllowed(subject, bankId, role);
    }

    public bool IsAllowed(string subject, string bankId, string role)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(bankId)) return false;
        return section.GetSection("Staff").GetChildren().Any(member =>
            string.Equals(member["Subject"], subject, StringComparison.Ordinal)
            && string.Equals(member["BankId"], bankId, StringComparison.Ordinal)
            && string.Equals(member["Role"], role, StringComparison.Ordinal));
    }
}
