using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TaskFlow.Domain.Projects;
using TaskFlow.Domain.Users;
using TaskFlow.Infrastructure.Identity;

namespace TaskFlow.Infrastructure.Persistence;

public sealed class TaskFlowDbContext(DbContextOptions<TaskFlowDbContext> options) : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Project> Projects => Set<Project>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ApplicationUser>().HasIndex(x => x.NormalizedEmail)
            .HasDatabaseName("EmailIndex").IsUnique();
        modelBuilder.Entity<UserProfile>(profile =>
        {
            profile.ToTable("UserProfiles");
            profile.HasKey(x => x.UserId);
            profile.Property(x => x.DisplayName).HasMaxLength(100);
            profile.Property(x => x.Department).HasMaxLength(100);
            profile.HasOne<ApplicationUser>().WithOne().HasForeignKey<UserProfile>(x => x.UserId);
        });
        string[] roles = ["SuperAdmin", "Admin", "ProjectManager", "TeamLeader", "Employee", "Viewer"];
        for (var i = 0; i < roles.Length; i++)
        {
            var id = new Guid(i + 1, 0, 0, new byte[8]);
            modelBuilder.Entity<IdentityRole<Guid>>().HasData(new IdentityRole<Guid>
            {
                Id = id,
                Name = roles[i],
                NormalizedName = roles[i].ToUpperInvariant(),
                ConcurrencyStamp = id.ToString(),
            });
        }
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TaskFlowDbContext).Assembly);
    }
}
