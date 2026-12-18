using Charkhoone.Infrastructure.Partners;
namespace Charkhoone.Api.Endpoints;
internal static class RuntimeIntakeGate
{
    internal static async Task<bool> IsAllowedAsync(HttpContext http,bool registration,CancellationToken ct)
    {
        if(!RuntimeSettingsEndpoints.Enabled(http.RequestServices.GetRequiredService<IConfiguration>()))return true;
        var settings=(await http.RequestServices.GetRequiredService<RuntimePlatformSettings>().ReadAsync<GeneralPlatformSettings>("general",ct)).Value;
        return !settings.Maintenance&&(registration?settings.AcceptNewRegistration:settings.AcceptNewCases);
    }
    internal static async ValueTask<object?> NewCaseFilter(EndpointFilterInvocationContext context,EndpointFilterDelegate next)=>
        await IsAllowedAsync(context.HttpContext,false,context.HttpContext.RequestAborted)?
            await next(context):Results.Problem(statusCode:503,title:"New case intake is paused.");
}
