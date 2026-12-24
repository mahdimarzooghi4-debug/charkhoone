using System.Diagnostics;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Charkhoone.Api.Identity;

// Fixed reason codes scoped exclusively to the customer bootstrap endpoint.
// No bearer contents, claim values, user identifiers, cookies, or exceptions are logged.
public static class CustomerBootstrapAuthDiagnostics
{
    internal static readonly object BridgeCredentialRejected = new();

    public static bool IsBootstrap(HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method) &&
        string.Equals(context.Request.Path.Value, "/api/v1/mobile/bootstrap", StringComparison.Ordinal);

    public static string Classify(Exception? failure)
    {
        if (failure is null) return "no_valid_credential";
        for (var depth = 0; failure is not null && depth < 8; depth++, failure = failure.InnerException)
        {
            var reason = failure.GetType().Name switch
            {
                "SecurityTokenInvalidAudienceException" => "audience",
                "SecurityTokenInvalidIssuerException" => "issuer",
                "SecurityTokenExpiredException" or "SecurityTokenNotYetValidException" or
                    "SecurityTokenInvalidLifetimeException" or "SecurityTokenNoExpirationException" => "lifetime",
                "SecurityTokenSignatureKeyNotFoundException" or "SecurityTokenInvalidSignatureException" or
                    "SecurityTokenInvalidSigningKeyException" => "signature",
                "SecurityTokenInvalidAlgorithmException" => "algorithm",
                "SecurityTokenMalformedException" => "malformed",
                "IOException" or "HttpRequestException" => "metadata_or_transport",
                _ => null
            };
            if (reason is not null) return reason;
        }
        return "authentication_failed";
    }

    public static Task OnChallenge(JwtBearerChallengeContext context)
    {
        var http = context.HttpContext;
        if (!IsBootstrap(http)) return Task.CompletedTask;
        var bearer = http.Request.Headers.Authorization;
        var present = bearer.Count == 1 && bearer[0]?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true;
        var reason = http.Items.ContainsKey(BridgeCredentialRejected) ? "bridge_identity" : Classify(context.AuthenticateFailure);
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Charkhoone.CustomerBootstrap")
            .LogInformation("Customer bootstrap authorization denied: reason={Reason} bearer_present={BearerPresent} trace={Trace}",
                reason, present, Activity.Current?.TraceId.ToString() ?? "none");
        // Preserve the original challenge; do not HandleResponse or change status/headers.
        return Task.CompletedTask;
    }
}
