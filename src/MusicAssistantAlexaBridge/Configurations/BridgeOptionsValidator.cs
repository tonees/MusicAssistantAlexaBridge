using Microsoft.Extensions.Options;

namespace MusicAssistantAlexaBridge.Configurations;

public sealed class BridgeOptionsValidator : IValidateOptions<BridgeOptions>
{
    public ValidateOptionsResult Validate(string? name, BridgeOptions options)
    {
        var failures = new List<string>();

        ValidateAuthentication(options.Authentication, failures);
        ValidateDashboard(options.Dashboard, failures);
        ValidateMusicAssistant(options.MusicAssistant, failures);
        ValidateHomeAssistant(options.HomeAssistant, failures);

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }

    private static void ValidateAuthentication(AuthenticationSettings auth, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(auth.Username) || auth.Username.Contains(':'))
            failures.Add("Bridge:Authentication:Username is required and must not contain ':'.");

        if (string.IsNullOrEmpty(auth.Password) || auth.Password.Length < 16)
            failures.Add("Bridge:Authentication:Password must be at least 16 characters long.");
    }

    private static void ValidateDashboard(DashboardSettings dashboard, List<string> failures)
    {
        if (dashboard.RefreshIntervalSeconds is < 1 or > 3600)
            failures.Add("Bridge:Dashboard:RefreshIntervalSeconds must be between 1 and 3600.");
    }

    private static void ValidateMusicAssistant(MusicAssistantSettings ma, List<string> failures)
    {
        if (!string.IsNullOrWhiteSpace(ma.ApiUrl) && !UriValidation.TryCreateHttpUri(ma.ApiUrl, out _))
            failures.Add("Bridge:MusicAssistant:ApiUrl must be an absolute HTTP(S) URL without credentials or a query string.");

        if (!string.IsNullOrWhiteSpace(ma.StreamHostname) && !UriValidation.IsValidHostname(ma.StreamHostname))
            failures.Add("Bridge:MusicAssistant:StreamHostname must contain a valid hostname only.");
    }

    private static void ValidateHomeAssistant(HomeAssistantSettings ha, List<string> failures)
    {
        if (!string.IsNullOrWhiteSpace(ha.ApiUrl) && !UriValidation.TryCreateHttpUri(ha.ApiUrl, out _))
            failures.Add("Bridge:HomeAssistant:ApiUrl must be an absolute HTTP(S) URL without credentials or a query string.");

        if (string.IsNullOrWhiteSpace(ha.ApiUrl) != string.IsNullOrWhiteSpace(ha.Token))
            failures.Add("Bridge:HomeAssistant:ApiUrl and Bridge:HomeAssistant:Token must be configured together.");
    }
}
