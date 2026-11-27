using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Services;

public class WorkflowException : Exception { public WorkflowException(string m) : base(m) { } }

/// <summary>State machine: Draft → PendingApproval → (ReturnedForClarification ↔ PendingApproval) → Approved | Rejected.</summary>
public class WorkflowService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly EmailService _email;
    private readonly SettingsService _settings;
    private readonly UserManager<ApplicationUser> _users;
    private readonly DocumentService _docs;
    private readonly PdfService _pdf;
    private readonly BrandingService _branding;

    public WorkflowService(AppDbContext db, AuditService audit, EmailService email, SettingsService settings,
        UserManager<ApplicationUser> users, DocumentService docs, PdfService pdf, BrandingService branding)
    { _branding = branding; _db = db; _audit = audit; _email = email; _settings = settings; _users = users; _docs = docs; _pdf = pdf; }

    private static readonly Dictionary<ApplicationStatus, ApplicationStatus[]> Allowed = new()
    {
        [ApplicationStatus.Draft] = new[] { ApplicationStatus.PendingApproval },
        [ApplicationStatus.ReturnedForClarification] = new[] { ApplicationStatus.PendingApproval },
        [ApplicationStatus.PendingApproval] = new[] { ApplicationStatus.ReturnedForClarification, ApplicationStatus.Approved, ApplicationStatus.Rejected },
        [ApplicationStatus.Approved] = Array.Empty<ApplicationStatus>(),
        [ApplicationStatus.Rejected] = Array.Empty<ApplicationStatus>()
    };

    private void Transition(OnboardingApplication a, ApplicationStatus to, ApplicationUser actor, string? note, string? stage = null)
    {
        if (!Allowed[a.Status].Contains(to)) throw new WorkflowException($"Cannot move an application from {a.Status} to {to}.");
        var from = a.Status;
        a.Status = to;
        if (stage != null) a.OnboardingStage = stage;
        a.UpdatedAt = DateTime.UtcNow;
        _db.StatusHistory.Add(new StatusHistory
        {
            ApplicationId = a.Id, FromStatus = from, ToStatus = to, Stage = a.OnboardingStage, Note = note,
            ActorId = actor.Id, ActorName = actor.FullName
        });
        _audit.Add("Status." + to, "Application", a.ApplicationNumber, new { Status = from.ToString() }, new { Status = to.ToString(), Note = note });
    }

    public async Task SubmitAsync(OnboardingApplication a, ApplicationUser actor, string? responseNote)
    {
        var resubmission = a.Status == ApplicationStatus.ReturnedForClarification;
        if (resubmission && string.IsNullOrWhiteSpace(responseNote))
            throw new WorkflowException("Please add a response to the clarification request before resubmitting.");
        if (resubmission)
            _db.Comments.Add(new ApplicationComment { ApplicationId = a.Id, AuthorId = actor.Id, Kind = CommentKind.ParticipantResponse, Body = responseNote! });

        Transition(a, ApplicationStatus.PendingApproval, actor, resubmission ? "Resubmitted after clarification" : "Submitted",
            resubmission ? a.OnboardingStage : "Initial Review");
        a.SubmittedAt = DateTime.UtcNow;
        a.FirstSubmittedAt ??= a.SubmittedAt;
        await _db.SaveChangesAsync();
        await _docs.SyncMetadataAsync(a);

        var values = await ValuesAsync(a);
        await _email.QueueAsync(EmailTemplateKeys.ApplicationSubmitted, Recipients(a, actor), values);
        var approvers = (await _users.GetUsersInRoleAsync(Roles.Approver)).Where(u => u.IsActive).Select(u => u.Email!).ToList();
        var extra = (await _settings.GetAsync(SettingKeys.ApproverNotificationList) ?? "")
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await _email.QueueAsync(EmailTemplateKeys.ApplicationSubmittedApprover, approvers.Concat(extra), values);
    }

    public async Task RequestClarificationAsync(OnboardingApplication a, ApplicationUser actor, string comments)
    {
        if (string.IsNullOrWhiteSpace(comments)) throw new WorkflowException("Approver comments are mandatory when requesting clarification.");
        _db.Comments.Add(new ApplicationComment { ApplicationId = a.Id, AuthorId = actor.Id, Kind = CommentKind.Clarification, Body = comments });
        Transition(a, ApplicationStatus.ReturnedForClarification, actor, comments);
        await _db.SaveChangesAsync();
        var values = await ValuesAsync(a); values["Comments"] = comments;
        await _email.QueueAsync(EmailTemplateKeys.ClarificationRequested, Recipients(a, null), values);
    }

    public async Task RejectAsync(OnboardingApplication a, ApplicationUser actor, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("A rejection reason is mandatory.");
        a.RejectionReason = reason;
        a.DecisionAt = DateTime.UtcNow; a.DecisionById = actor.Id;
        _db.Comments.Add(new ApplicationComment { ApplicationId = a.Id, AuthorId = actor.Id, Kind = CommentKind.Rejection, Body = reason });
        Transition(a, ApplicationStatus.Rejected, actor, reason, "Rejected");
        await _db.SaveChangesAsync();
        await _docs.SyncMetadataAsync(a);
        var values = await ValuesAsync(a); values["Reason"] = reason;
        await _email.QueueAsync(EmailTemplateKeys.ApplicationRejected, Recipients(a, null), values);
    }

    public async Task ApproveAsync(OnboardingApplication a, ApplicationUser actor, string? comments)
    {
        // 1. lock (status Approved makes the record read-only), 2. audit, 3. email, 4. package, 5. provisioning flag
        a.DecisionAt = DateTime.UtcNow; a.DecisionById = actor.Id;
        a.Provisioning = ProvisioningStatus.ReadyForProvisioning;
        if (!string.IsNullOrWhiteSpace(comments))
            _db.Comments.Add(new ApplicationComment { ApplicationId = a.Id, AuthorId = actor.Id, Kind = CommentKind.Approval, Body = comments });
        Transition(a, ApplicationStatus.Approved, actor, comments ?? "Approved", "Production Approval");
        await _db.SaveChangesAsync();

        var package = _pdf.OnboardingPackage(a, actor.FullName, await _branding.GetAsync());
        await _docs.StoreGeneratedAsync(a, "OnboardingPackage", $"{a.ApplicationNumber}_Onboarding_Package.pdf", package, "application/pdf", actor.Id);
        await _docs.SyncMetadataAsync(a);

        await _email.QueueAsync(EmailTemplateKeys.ApplicationApproved, Recipients(a, null), await ValuesAsync(a));
    }

    public async Task UpdateInternalAsync(OnboardingApplication a, string? officerId, string? approverId, string? notes, string? risk, string? stage)
    {
        a.AssignedOfficerId = string.IsNullOrEmpty(officerId) ? null : officerId;
        a.AssignedApproverId = string.IsNullOrEmpty(approverId) ? null : approverId;
        a.InternalNotes = notes;
        a.RiskAssessment = risk;
        if (!string.IsNullOrEmpty(stage) && stage != a.OnboardingStage)
        {
            _db.StatusHistory.Add(new StatusHistory { ApplicationId = a.Id, FromStatus = a.Status, ToStatus = a.Status, Stage = stage, Note = "Stage changed" });
            a.OnboardingStage = stage;
        }
        _audit.AddChanges(_db.Entry(a), "Application.InternalUpdate", "Application", a.ApplicationNumber);
        a.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    private IEnumerable<string> Recipients(OnboardingApplication a, ApplicationUser? actor)
    {
        var list = new List<string?> { a.CreatedBy?.Email, a.PrimaryContactEmail, actor?.Email };
        return list.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!);
    }

    public async Task<Dictionary<string, string?>> ValuesAsync(OnboardingApplication a)
    {
        var baseUrl = (await _settings.GetAsync(SettingKeys.PortalBaseUrl, "http://localhost:8080"))!.TrimEnd('/');
        return new Dictionary<string, string?>
        {
            ["ApplicationNumber"] = a.ApplicationNumber,
            ["LegalEntityName"] = a.LegalEntityName,
            ["CrNumber"] = a.CrNumber,
            ["VatNumber"] = a.VatNumber ?? "N/A",
            ["ParticipantIdentifier"] = string.IsNullOrEmpty(a.ParticipantIdentifier) ? "" : $"{a.ParticipantIdScheme}:{a.ParticipantIdentifier}",
            ["Status"] = a.Status.ToString(),
            ["SubmissionDate"] = a.SubmittedAt?.ToString("dd MMM yyyy"),
            ["ApprovalDate"] = a.DecisionAt?.ToString("dd MMM yyyy"),
            ["ParticipantName"] = a.PrimaryContactName ?? a.CreatedBy?.FullName,
            ["SystemLink"] = $"<a href=\"{baseUrl}/Applications/View/{a.Id}\">{baseUrl}/Applications/View/{a.Id}</a>",
            ["ReviewLink"] = $"<a href=\"{baseUrl}/Review/Detail/{a.Id}\">Open in review console</a>"
        };
    }
}

public class DocumentService
{
    private readonly AppDbContext _db;
    private readonly StorageResolver _storage;
    private readonly FileScanner _scanner;
    private readonly AuditService _audit;
    private readonly ILogger<DocumentService> _log;

    public DocumentService(AppDbContext db, StorageResolver storage, FileScanner scanner, AuditService audit, ILogger<DocumentService> log)
    { _db = db; _storage = storage; _scanner = scanner; _audit = audit; _log = log; }

    public async Task<StoredFolder> EnsureFolderAsync(OnboardingApplication a)
    {
        var storage = await _storage.CurrentAsync();
        var folder = await storage.EnsureFolderAsync($"{a.ApplicationNumber}_{a.LegalEntityName ?? a.Organization?.Name ?? "Participant"}");
        a.StorageFolder = folder.Path; a.StorageFolderId = folder.Id;
        return folder;
    }

    public async Task<(ApplicationDocument? Doc, string? Error)> UploadAsync(OnboardingApplication a, DocumentRequirement req, IFormFile file, string userId)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = req.AllowedExtensions.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!allowed.Contains(ext)) return (null, $"Allowed file types: {req.AllowedExtensions}");
        if (file.Length == 0) return (null, "The file is empty.");
        if (file.Length > req.MaxSizeMb * 1024L * 1024L) return (null, $"Maximum file size is {req.MaxSizeMb} MB.");

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var scan = await _scanner.ScanAsync(bytes, ext);
        if (!scan.Ok)
        {
            _audit.Add("Document.Blocked", "Application", a.ApplicationNumber, null, new { file.FileName, scan.Result });
            await _db.SaveChangesAsync();
            return (null, scan.Message);
        }

        var storage = await _storage.CurrentAsync();
        var folder = a.StorageFolder == null || (storage.Name == "SharePoint" && a.StorageFolderId == null)
            ? await EnsureFolderAsync(a) : new StoredFolder(a.StorageFolder, a.StorageFolderId);
        var fileName = $"{req.Code}_{Path.GetFileNameWithoutExtension(file.FileName)}{ext}";
        var stored = await storage.SaveAsync(folder, fileName, new MemoryStream(bytes), file.ContentType);

        var previous = a.Documents.Where(d => d.DocumentType == req.Code && d.IsCurrent).ToList();
        var version = 1;
        if (!req.AllowMultiple)
        {
            foreach (var p in previous) p.IsCurrent = false;
            version = (a.Documents.Where(d => d.DocumentType == req.Code).Select(d => (int?)d.VersionNo).Max() ?? 0) + 1;
        }
        var doc = new ApplicationDocument
        {
            ApplicationId = a.Id, DocumentType = req.Code, FileName = Path.GetFileName(file.FileName), ContentType = file.ContentType,
            SizeBytes = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), StorageProvider = storage.Name,
            StorageKey = stored.Key, StorageUrl = stored.Url, VersionNo = version, ScanResult = scan.Result, UploadedById = userId
        };
        _db.Documents.Add(doc);
        a.Documents.Add(doc);
        _audit.Add("Document.Uploaded", "Application", a.ApplicationNumber, null, new { doc.DocumentType, doc.FileName, doc.SizeBytes, doc.VersionNo, doc.Sha256 });
        await _db.SaveChangesAsync();
        await storage.SetMetadataAsync(doc.StorageKey, Metadata(a));
        return (doc, null);
    }

    public async Task StoreGeneratedAsync(OnboardingApplication a, string type, string fileName, byte[] bytes, string contentType, string userId)
    {
        var storage = await _storage.CurrentAsync();
        var folder = a.StorageFolder == null ? await EnsureFolderAsync(a) : new StoredFolder(a.StorageFolder, a.StorageFolderId);
        var stored = await storage.SaveAsync(folder, fileName, new MemoryStream(bytes), contentType);
        _db.Documents.Add(new ApplicationDocument
        {
            ApplicationId = a.Id, DocumentType = type, FileName = fileName, ContentType = contentType, SizeBytes = bytes.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), StorageProvider = storage.Name, StorageKey = stored.Key,
            StorageUrl = stored.Url, ScanResult = "Generated", UploadedById = userId
        });
        _audit.Add("Document.Generated", "Application", a.ApplicationNumber, null, new { type, fileName });
        await _db.SaveChangesAsync();
    }

    public async Task RemoveAsync(OnboardingApplication a, ApplicationDocument d)
    {
        d.IsCurrent = false; // soft delete keeps version history
        _audit.Add("Document.Removed", "Application", a.ApplicationNumber, new { d.DocumentType, d.FileName, d.VersionNo }, null);
        await _db.SaveChangesAsync();
    }

    public async Task<Stream> OpenAsync(ApplicationDocument d) => await _storage.ForProvider(d.StorageProvider).OpenAsync(d.StorageKey);

    public async Task SyncMetadataAsync(OnboardingApplication a)
    {
        try
        {
            var docs = await _db.Documents.Where(d => d.ApplicationId == a.Id && d.IsCurrent).ToListAsync();
            foreach (var d in docs) await _storage.ForProvider(d.StorageProvider).SetMetadataAsync(d.StorageKey, Metadata(a));
        }
        catch (Exception ex) { _log.LogWarning(ex, "Metadata sync failed for {App}", a.ApplicationNumber); }
    }

    private static Dictionary<string, object?> Metadata(OnboardingApplication a) => new()
    {
        ["ApplicationNumber"] = a.ApplicationNumber,
        ["CompanyName"] = a.LegalEntityName,
        ["SubmissionDate"] = a.SubmittedAt?.ToString("yyyy-MM-dd"),
        ["ApplicationStatus"] = a.Status.ToString(),
        ["ParticipantName"] = a.PrimaryContactName
    };
}
