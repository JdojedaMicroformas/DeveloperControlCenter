namespace DeveloperControlCenter.UnitTests;

public sealed class FoundationTests
{
    [Theory]
    [InlineData(DeveloperControlCenter.Domain.DeploymentEnvironment.Test, 0)]
    [InlineData(DeveloperControlCenter.Domain.DeploymentEnvironment.Qa, 1)]
    [InlineData(DeveloperControlCenter.Domain.DeploymentEnvironment.Uat, 2)]
    [InlineData(DeveloperControlCenter.Domain.DeploymentEnvironment.Production, 3)]
    public void Deployment_environments_have_stable_order(DeveloperControlCenter.Domain.DeploymentEnvironment environment, int expectedValue)
        => Assert.Equal(expectedValue, (int)environment);

    [Theory]
    [InlineData(1, true)]
    [InlineData(20, true)]
    [InlineData(0, false)]
    [InlineData(21, false)]
    public void Scan_depth_obeys_configured_bounds(int depth, bool isValid)
        => Assert.Equal(isValid, DeveloperControlCenter.Domain.ScanLimits.IsValidDepth(depth));

    [Theory]
    [InlineData(1, true)]
    [InlineData(50000, true)]
    [InlineData(0, false)]
    [InlineData(50001, false)]
    public void Directory_limit_obeys_configured_bounds(int directories, bool isValid)
        => Assert.Equal(isValid, DeveloperControlCenter.Domain.ScanLimits.IsValidDirectoryLimit(directories));
}
