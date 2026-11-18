using Microsoft.EntityFrameworkCore;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed class ControlCenterDbContext(DbContextOptions<ControlCenterDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<RepositoryTechnology> RepositoryTechnologies => Set<RepositoryTechnology>();
    public DbSet<ScanRoot> ScanRoots => Set<ScanRoot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasKey(project => project.Id);
            entity.Property(project => project.Name).HasMaxLength(160).IsRequired();
            entity.Property(project => project.Description).HasMaxLength(2000);
            entity.HasMany(project => project.Repositories).WithOne(repository => repository.Project)
                .HasForeignKey(repository => repository.ProjectId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Repository>(entity =>
        {
            entity.HasKey(repository => repository.Id);
            entity.Property(repository => repository.Path).UseCollation("NOCASE").HasMaxLength(2048).IsRequired();
            entity.Property(repository => repository.RemoteUrl).HasMaxLength(2048);
            entity.Property(repository => repository.CurrentBranch).HasMaxLength(512);
            entity.Property(repository => repository.LastCommitSha).HasMaxLength(128);
            entity.Property(repository => repository.LastCommitMessage).HasMaxLength(2048);
            entity.HasIndex(repository => repository.Path).IsUnique();
            entity.HasIndex(repository => repository.ProjectId);
            entity.HasMany(repository => repository.Technologies).WithOne(technology => technology.Repository)
                .HasForeignKey(technology => technology.RepositoryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RepositoryTechnology>(entity =>
        {
            entity.HasKey(technology => new { technology.RepositoryId, technology.Name });
            entity.Property(technology => technology.Name).HasMaxLength(80).UseCollation("NOCASE");
        });

        modelBuilder.Entity<ScanRoot>(entity =>
        {
            entity.HasKey(root => root.Id);
            entity.Property(root => root.Path).UseCollation("NOCASE").HasMaxLength(2048).IsRequired();
            entity.Property(root => root.Name).HasMaxLength(160);
            entity.Property(root => root.LastError).HasMaxLength(4000);
            entity.Property(root => root.MaxDirectories).HasDefaultValue(5000);
            entity.HasIndex(root => root.Path).IsUnique();
        });
    }
}
