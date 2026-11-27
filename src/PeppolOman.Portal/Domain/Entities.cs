using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace PeppolOman.Portal.Domain;

public static class Roles
{
    public const string Participant = "Participant";
    public const string Approver = "Approver";
    public const string Admin = "Administrator";
    public static readonly string[] All = { Participant, Approver, Admin };
}

public enum ApplicationStatus
{
    Draft = 0,
    PendingApproval = 1,
    ReturnedForClarification = 2,
    Approved = 3,
    Rejected = 4
}

public enum ProvisioningStatus
{
    NotReady = 0,
    ReadyForProvisioning = 1,
    Provisioned = 2
}

public class Organization
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(250)] public string Name { get; set; } = "";
    [MaxLength(50)] public string CrNumber { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<ApplicationUser> Users { get; set; } = new();
}

public class ApplicationUser : IdentityUser
{
    [MaxLength(200)] public string FullName { get; set; } = "";
    public Guid? OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
}

public class OnboardingApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(30)] public string ApplicationNumber { get; set; } = "";
    public Guid OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public string CreatedById { get; set; } = "";
    public ApplicationUser? CreatedBy { get; set; }

    public ApplicationStatus Status { get; set; } = ApplicationStatus.Draft;
    [MaxLength(60)] public string OnboardingStage { get; set; } = "Registration Received";
    public ProvisioningStatus Provisioning { get; set; } = ProvisioningStatus.NotReady;
    public int LastCompletedStep { get; set; }

    // Section 1 - Legal entity
    [MaxLength(250)] public string? LegalEntityName { get; set; }
    [MaxLength(50)] public string? CrNumber { get; set; }
    public DateOnly? CrExpiryDate { get; set; }
    [MaxLength(80)] public string? CompanyType { get; set; }
    [MaxLength(80)] public string? IndustrySector { get; set; }
    [MaxLength(250)] public string? BusinessActivity { get; set; }
    public int? NumberOfEmployees { get; set; }
    [MaxLength(250)] public string? Website { get; set; }
    [MaxLength(500)] public string? RegisteredAddress { get; set; }
    [MaxLength(80)] public string? Governorate { get; set; }
    [MaxLength(80)] public string? City { get; set; }
    [MaxLength(20)] public string? PostalCode { get; set; }
    [MaxLength(80)] public string? Country { get; set; } = "Oman";

    // VAT
    public bool? VatRegistered { get; set; }
    [MaxLength(30)] public string? VatNumber { get; set; }
    public bool VatGroupMember { get; set; }
    [MaxLength(30)] public string? VatGroupNumber { get; set; }
    [MaxLength(250)] public string? VatGroupName { get; set; }

    // Section 2 - Partner
    [MaxLength(250)] public string? PartnerCompanyName { get; set; }
    [MaxLength(200)] public string? PartnerContactName { get; set; }
    [MaxLength(250)] public string? PartnerEmail { get; set; }
    [MaxLength(30)] public string? PartnerPhone { get; set; }

    // Section 3 - Primary contact
    [MaxLength(200)] public string? PrimaryContactName { get; set; }
    [MaxLength(120)] public string? PrimaryContactDesignation { get; set; }
    [MaxLength(250)] public string? PrimaryContactEmail { get; set; }
    [MaxLength(30)] public string? PrimaryContactMobile { get; set; }
    [MaxLength(30)] public string? PrimaryContactPhone { get; set; }

    // Section 4 - Technical contact
    [MaxLength(200)] public string? TechnicalContactName { get; set; }
    [MaxLength(250)] public string? TechnicalContactEmail { get; set; }
    [MaxLength(30)] public string? TechnicalContactMobile { get; set; }

    // Peppol
    [MaxLength(10)] public string? ParticipantIdScheme { get; set; }
    [MaxLength(100)] public string? ParticipantIdentifier { get; set; }
    [MaxLength(30)] public string? PeppolRole { get; set; }
    [MaxLength(200)] public string? CurrentAccessPointProvider { get; set; }
    [MaxLength(200)] public string? CurrentSmpProvider { get; set; }
    [MaxLength(200)] public string? CurrentEInvoicingProvider { get; set; }

    // ERP
    [MaxLength(100)] public string? ErpSystemName { get; set; }
    [MaxLength(100)] public string? ErpVendor { get; set; }
    [MaxLength(50)] public string? ErpVersion { get; set; }

    // Readiness
    [MaxLength(60)] public string? ReadinessStatus { get; set; }
    public bool ReadyForProductionOnboarding { get; set; }
    public DateOnly? TargetGoLiveDate { get; set; }
    [MaxLength(20)] public string? ProductionEnvironmentAvailable { get; set; }

    // Document scope
    public List<string> DocumentScope { get; set; } = new();
    [MaxLength(500)] public string? OtherDocumentTypeDescription { get; set; }

    // Declaration (recommended addition)
    public bool DeclarationAccepted { get; set; }
    [MaxLength(200)] public string? AuthorisedSignatoryName { get; set; }
    [MaxLength(120)] public string? AuthorisedSignatoryDesignation { get; set; }

    // Internal processing
    public string? AssignedOfficerId { get; set; }
    public ApplicationUser? AssignedOfficer { get; set; }
    public string? AssignedApproverId { get; set; }
    public ApplicationUser? AssignedApprover { get; set; }
    public string? InternalNotes { get; set; }
    [MaxLength(20)] public string? RiskAssessment { get; set; }
    public string? RejectionReason { get; set; }

    // Storage
    [MaxLength(500)] public string? StorageFolder { get; set; }
    [MaxLength(200)] public string? StorageFolderId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SubmittedAt { get; set; }
    public DateTime? FirstSubmittedAt { get; set; }
    public DateTime? DecisionAt { get; set; }
    public string? DecisionById { get; set; }

    public uint Version { get; set; } // xmin concurrency token

    public List<ApplicationDocument> Documents { get; set; } = new();
    public List<ApplicationComment> Comments { get; set; } = new();
    public List<StatusHistory> History { get; set; } = new();

    public bool IsEditableByParticipant =>
        Status is ApplicationStatus.Draft or ApplicationStatus.ReturnedForClarification;
}

public class ApplicationDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public OnboardingApplication? Application { get; set; }
    [MaxLength(50)] public string DocumentType { get; set; } = "";
    [MaxLength(260)] public string FileName { get; set; } = "";
    [MaxLength(120)] public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    [MaxLength(64)] public string Sha256 { get; set; } = "";
    [MaxLength(20)] public string StorageProvider { get; set; } = "Local";
    [MaxLength(1000)] public string StorageKey { get; set; } = "";
    [MaxLength(1000)] public string? StorageUrl { get; set; }
    public int VersionNo { get; set; } = 1;
    public bool IsCurrent { get; set; } = true;
    [MaxLength(30)] public string ScanResult { get; set; } = "Clean";
    public string UploadedById { get; set; } = "";
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

public enum CommentKind { Clarification = 0, ParticipantResponse = 1, Internal = 2, Rejection = 3, Approval = 4 }

public class ApplicationComment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ApplicationId { get; set; }
    public OnboardingApplication? Application { get; set; }
    public string AuthorId { get; set; } = "";
    public ApplicationUser? Author { get; set; }
    public CommentKind Kind { get; set; }
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class StatusHistory
{
    public long Id { get; set; }
    public Guid ApplicationId { get; set; }
    public ApplicationStatus? FromStatus { get; set; }
    public ApplicationStatus ToStatus { get; set; }
    [MaxLength(60)] public string? Stage { get; set; }
    public string? Note { get; set; }
    public string? ActorId { get; set; }
    [MaxLength(200)] public string? ActorName { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public string? UserId { get; set; }
    [MaxLength(256)] public string? UserEmail { get; set; }
    [MaxLength(60)] public string Action { get; set; } = "";
    [MaxLength(60)] public string? EntityType { get; set; }
    [MaxLength(60)] public string? EntityId { get; set; }
    public string? PreviousValue { get; set; }
    public string? NewValue { get; set; }
    [MaxLength(60)] public string? IpAddress { get; set; }
    [MaxLength(64)] public string? PreviousHash { get; set; }
    [MaxLength(64)] public string Hash { get; set; } = "";
}

public class LookupValue
{
    public int Id { get; set; }
    [MaxLength(60)] public string Category { get; set; } = "";
    [MaxLength(200)] public string Value { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum DocumentRequirementRule { Always = 0, WhenVatRegistered = 1, Optional = 2 }

public class DocumentRequirement
{
    public int Id { get; set; }
    [MaxLength(50)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(100)] public string AllowedExtensions { get; set; } = ".pdf";
    public int MaxSizeMb { get; set; } = 10;
    public DocumentRequirementRule Rule { get; set; }
    public bool AllowMultiple { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class EmailTemplate
{
    public int Id { get; set; }
    [MaxLength(60)] public string Key { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(300)] public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    [MaxLength(1000)] public string? AdditionalRecipients { get; set; }
}

public class EmailMessage
{
    public long Id { get; set; }
    [MaxLength(60)] public string? TemplateKey { get; set; }
    [MaxLength(1000)] public string To { get; set; } = "";
    [MaxLength(300)] public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    [MaxLength(20)] public string Status { get; set; } = "Queued";
    public string? Error { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
}

public class SystemSetting
{
    [Key, MaxLength(100)] public string Key { get; set; } = "";
    public string? Value { get; set; }
    public bool IsSecret { get; set; }
}
