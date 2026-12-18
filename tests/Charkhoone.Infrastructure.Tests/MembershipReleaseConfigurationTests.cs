using Charkhoone.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Charkhoone.Infrastructure.Tests;

public sealed class MembershipReleaseConfigurationTests
{
    [Fact]
    public void MembershipBindingCannotStartWithoutCatalog()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["MembershipUsage:Enabled"] = "true",
            ["AdminCatalog:Enabled"] = "false",
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddInfrastructure(config));
        Assert.Contains("MembershipUsage requires AdminCatalog:Enabled", error.Message);
    }
}
