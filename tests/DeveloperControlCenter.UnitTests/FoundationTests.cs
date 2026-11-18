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
}
