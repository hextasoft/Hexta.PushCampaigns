using System.Reflection;

namespace Hexta.PushCampaigns.Tests;

/// <summary>Phase 1 placeholder: proves the test project builds, references the core and runs.</summary>
public sealed class SkeletonTests
{
    [Fact]
    public void Core_assembly_loads()
    {
        var assembly = Assembly.Load("Hexta.PushCampaigns");

        Assert.Equal("Hexta.PushCampaigns", assembly.GetName().Name);
    }
}
