using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ControlCenterDbContext>
{
    public ControlCenterDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ControlCenterDbContext>()
            // Design-time tooling must never create or migrate a persistent user database.
            .UseSqlite("Data Source=:memory:")
            .Options;
        return new ControlCenterDbContext(options);
    }
}
