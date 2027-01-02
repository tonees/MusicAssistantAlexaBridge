using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class BridgeVersionTests
{
    [Fact]
    public void Current_ReturnsCleanSemanticVersion()
    {
        var current = BridgeVersion.Current;

        Assert.False(string.IsNullOrWhiteSpace(current));
        Assert.DoesNotContain('+', current);

        var coreVersion = current.Split('-')[0];
        Assert.True(Version.TryParse(coreVersion, out var parsed));
        Assert.True(parsed.Major >= 0);
        Assert.True(parsed.Minor >= 0);
        Assert.True(parsed.Build >= 0);
    }
}
