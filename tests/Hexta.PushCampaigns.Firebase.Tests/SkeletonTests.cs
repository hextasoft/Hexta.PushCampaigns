using System.Reflection;

namespace Hexta.PushCampaigns.Firebase.Tests;

/// <summary>Phase 1 placeholder: proves the test project builds, references the provider and runs.</summary>
public sealed class SkeletonTests
{
    [Fact]
    public void Firebase_provider_assembly_loads_with_the_core()
    {
        var provider = Assembly.Load("Hexta.PushCampaigns.Firebase");
        var core = Assembly.Load("Hexta.PushCampaigns");

        Assert.Equal("Hexta.PushCampaigns.Firebase", provider.GetName().Name);
        Assert.Equal("Hexta.PushCampaigns", core.GetName().Name);
    }
}
