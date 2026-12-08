using AdminService.Entities;
using Microsoft.EntityFrameworkCore;

namespace AdminService.Data;

/// <summary>
/// admin-service's own data: system configuration and its audit log. Users, roles and
/// permissions live in auth-service (finding #20, phase 4b); migration
/// <c>RetireUserAndRoleTables</c> moved the old tables to the <c>admin_backup</c> schema.
/// </summary>
public class AdminDbContext(DbContextOptions<AdminDbContext> options) : DbContext(options)
{
    public DbSet<SystemConfiguration> SystemConfigurations => Set<SystemConfiguration>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SystemConfiguration>(b =>
        {
            b.HasKey(c => c.Id);
            b.HasIndex(c => c.Key).IsUnique();
            b.Property(c => c.Key).HasMaxLength(200);
            b.Property(c => c.Category).HasMaxLength(100);
        });

        modelBuilder.Entity<AuditLog>(b =>
        {
            b.HasKey(a => a.Id);
            b.HasIndex(a => a.UserId);
            b.HasIndex(a => a.OccurredAt);
            b.HasIndex(a => new { a.EntityType, a.EntityId });
            b.Property(a => a.Username).HasMaxLength(100);
            b.Property(a => a.Action).HasMaxLength(100);
            b.Property(a => a.EntityType).HasMaxLength(100);
            b.Property(a => a.EntityId).HasMaxLength(50);
            b.Property(a => a.IpAddress).HasMaxLength(50);
            // UserId is an auth-service user id (finding #20, phase 4b): no foreign key.
        });
    }
}
