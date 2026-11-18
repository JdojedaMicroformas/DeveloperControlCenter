using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed class ControlCenterDbContext(DbContextOptions<ControlCenterDbContext> options) : DbContext(options);
