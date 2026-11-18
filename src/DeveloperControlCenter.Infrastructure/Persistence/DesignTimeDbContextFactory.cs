using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ControlCenterDbContext>
{
    public ControlCenterDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ControlCenterDbContext>()
            .UseSqlite("Data Source=developer-control-center.db")
            .Options;
        return new ControlCenterDbContext(options);
    }
}
