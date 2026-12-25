using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class BridgeOptionsValidatorTests
{
    private readonly BridgeOptionsValidator _validator = new();

    [Fact]
    public void HomeAssistantUrlAndTokenMustBeConfiguredTogether()
    {
        var config = ValidConfig();
        config.HomeAssistant.ApiUrl = "http://homeassistant.local:8123";

        var result = _validator.Validate(Options.DefaultName, config);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "Bridge:HomeAssistant:ApiUrl and Bridge:HomeAssistant:Token must be configured together.",
            result.Failures ?? []);
    }

    [Fact]
    public void MusicAssistantUrlCannotContainCredentials()
    {
        var config = ValidConfig();
        config.MusicAssistant.ApiUrl = "http://user:password@musicassistant.local:8095";

        var result = _validator.Validate(Options.DefaultName, config);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "Bridge:MusicAssistant:ApiUrl must be an absolute HTTP(S) URL without credentials or a query string.",
            result.Failures ?? []);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3601)]
    public void DashboardRefreshIntervalMustBeBetweenOneAnd3600Seconds(int seconds)
    {
        var config = ValidConfig();
        config.Dashboard.RefreshIntervalSeconds = seconds;

        var result = _validator.Validate(Options.DefaultName, config);

        Assert.False(result.Succeeded);
        Assert.Contains(
            "Bridge:Dashboard:RefreshIntervalSeconds must be between 1 and 3600.",
            result.Failures ?? []);
    }

    [Fact]
    public void OptionsBindingReadsHierarchicalConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bridge:Alexa:SkillId"] = "test-skill",
                ["Bridge:Alexa:VerifySignature"] = "false",
                ["Bridge:Authentication:Username"] = "test-user",
                ["Bridge:Authentication:Password"] = "temporary-test-password",
                ["Bridge:Dashboard:RefreshIntervalSeconds"] = "45",
                ["Bridge:MusicAssistant:StreamHostname"] = "music.example.test"
            })
            .Build();
        var config = configuration.GetSection("Bridge").Get<BridgeOptions>();

        Assert.NotNull(config);

        Assert.Equal("test-skill", config.Alexa.SkillId);
        Assert.False(config.Alexa.VerifySignature);
        Assert.Equal("test-user", config.Authentication.Username);
        Assert.Equal(45, config.Dashboard.RefreshIntervalSeconds);
        Assert.Equal("music.example.test", config.MusicAssistant.StreamHostname);
    }

    private static BridgeOptions ValidConfig() => new()
    {
        Authentication = new()
        {
            Username = "test",
            Password = "temporary-test-password"
        }
    };
}
