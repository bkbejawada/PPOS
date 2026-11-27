using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OnboardingApplication> Applications => Set<OnboardingApplication>();
    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();
    public DbSet<ApplicationComment> Comments => Set<ApplicationComment>();
    public DbSet<StatusHistory> StatusHistory => Set<StatusHistory>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<LookupValue> Lookups => Set<LookupValue>();
    public DbSet<DocumentRequirement> DocumentRequirements => Set<DocumentRequirement>();
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.HasSequence<long>("application_number_seq").StartsAt(1).IncrementsBy(1);

        b.Entity<Organization>(e =>
        {
            e.HasIndex(x => x.CrNumber);
        });

        b.Entity<ApplicationUser>(e =>
        {
            e.HasOne(x => x.Organization).WithMany(o => o.Users).HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<OnboardingApplication>(e =>
        {
            e.HasIndex(x => x.ApplicationNumber).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.CrNumber);
            e.HasIndex(x => x.VatNumber);
            e.HasIndex(x => new { x.ParticipantIdScheme, x.ParticipantIdentifier });
            e.HasIndex(x => x.SubmittedAt);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.Provisioning).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.Version).IsRowVersion(); // maps to xmin with Npgsql
            e.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId);
            e.HasOne(x => x.CreatedBy).WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AssignedOfficer).WithMany().HasForeignKey(x => x.AssignedOfficerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.AssignedApprover).WithMany().HasForeignKey(x => x.AssignedApproverId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Documents).WithOne(d => d.Application!).HasForeignKey(d => d.ApplicationId);
            e.HasMany(x => x.Comments).WithOne(d => d.Application!).HasForeignKey(d => d.ApplicationId);
            e.HasMany(x => x.History).WithOne().HasForeignKey(d => d.ApplicationId);
        });

        b.Entity<ApplicationDocument>(e => e.HasIndex(x => new { x.ApplicationId, x.DocumentType }));
        b.Entity<ApplicationComment>(e => e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30));
        b.Entity<StatusHistory>(e =>
        {
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(40);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(40);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.UserId);
        });

        b.Entity<LookupValue>(e => e.HasIndex(x => new { x.Category, x.Value }).IsUnique());
        b.Entity<DocumentRequirement>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Rule).HasConversion<string>().HasMaxLength(30);
        });
        b.Entity<EmailTemplate>(e => e.HasIndex(x => x.Key).IsUnique());
        b.Entity<EmailMessage>(e => e.HasIndex(x => x.Status));
    }

    public async Task<string> NextApplicationNumberAsync()
    {
        var next = await Database.SqlQueryRaw<long>("SELECT nextval('application_number_seq') AS \"Value\"").SingleAsync();
        return $"POM-{DateTime.UtcNow.Year}-{next:000000}";
    }
}
