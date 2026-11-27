using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;
using PeppolOman.Portal.Services;

namespace PeppolOman.Portal.Pages.Applications;

/// <summary>Participant-editable fields only (prevents over-posting into internal fields).</summary>
public class ApplicationForm
{
    public string? LegalEntityName { get; set; }
    public string? CrNumber { get; set; }
    public DateOnly? CrExpiryDate { get; set; }
    public string? CompanyType { get; set; }
    public string? IndustrySector { get; set; }
    public string? BusinessActivity { get; set; }
    public int? NumberOfEmployees { get; set; }
    public string? Website { get; set; }
    public string? RegisteredAddress { get; set; }
    public string? Governorate { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Country { get; set; }
    public bool? VatRegistered { get; set; }
    public string? VatNumber { get; set; }
    public bool VatGroupMember { get; set; }
    public string? VatGroupNumber { get; set; }
    public string? VatGroupName { get; set; }
    public string? PartnerCompanyName { get; set; }
    public string? PartnerContactName { get; set; }
    public string? PartnerEmail { get; set; }
    public string? PartnerPhone { get; set; }
    public string? PrimaryContactName { get; set; }
    public string? PrimaryContactDesignation { get; set; }
    public string? PrimaryContactEmail { get; set; }
    public string? PrimaryContactMobile { get; set; }
    public string? PrimaryContactPhone { get; set; }
    public string? TechnicalContactName { get; set; }
    public string? TechnicalContactEmail { get; set; }
    public string? TechnicalContactMobile { get; set; }
    public string? ParticipantIdScheme { get; set; }
    public string? ParticipantIdentifier { get; set; }
    public string? PeppolRole { get; set; }
    public string? CurrentAccessPointProvider { get; set; }
    public string? CurrentSmpProvider { get; set; }
    public string? CurrentEInvoicingProvider { get; set; }
    public string? ErpSystemName { get; set; }
    public string? ErpVendor { get; set; }
    public string? ErpVersion { get; set; }
    public string? ReadinessStatus { get; set; }
    public bool ReadyForProductionOnboarding { get; set; }
    public DateOnly? TargetGoLiveDate { get; set; }
    public string? ProductionEnvironmentAvailable { get; set; }
    public List<string> DocumentScope { get; set; } = new();
    public string? OtherDocumentTypeDescription { get; set; }
    public bool DeclarationAccepted { get; set; }
    public string? AuthorisedSignatoryName { get; set; }
    public string? AuthorisedSignatoryDesignation { get; set; }

    public static readonly Dictionary<int, string[]> StepFields = new()
    {
        [1] = new[] { "LegalEntityName", "CrNumber", "CrExpiryDate", "CompanyType", "IndustrySector", "BusinessActivity", "NumberOfEmployees", "Website", "RegisteredAddress", "Governorate", "City", "PostalCode", "Country" },
        [2] = new[] { "VatRegistered", "VatNumber", "VatGroupMember", "VatGroupNumber", "VatGroupName" },
        [3] = new[] { "PartnerCompanyName", "PartnerContactName", "PartnerEmail", "PartnerPhone", "PrimaryContactName", "PrimaryContactDesignation", "PrimaryContactEmail", "PrimaryContactMobile", "PrimaryContactPhone", "TechnicalContactName", "TechnicalContactEmail", "TechnicalContactMobile" },
        [4] = new[] { "ParticipantIdScheme", "ParticipantIdentifier", "PeppolRole", "CurrentAccessPointProvider", "CurrentSmpProvider", "CurrentEInvoicingProvider", "ErpSystemName", "ErpVendor", "ErpVersion" },
        [5] = new[] { "ReadinessStatus", "ReadyForProductionOnboarding", "TargetGoLiveDate", "ProductionEnvironmentAvailable", "DocumentScope", "OtherDocumentTypeDescription" },
        [6] = Array.Empty<string>(),
        [7] = new[] { "DeclarationAccepted", "AuthorisedSignatoryName", "AuthorisedSignatoryDesignation" }
    };

    public static ApplicationForm From(OnboardingApplication a)
    {
        var f = new ApplicationForm();
        foreach (var p in typeof(ApplicationForm).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var src = typeof(OnboardingApplication).GetProperty(p.Name);
            if (src == null) continue;
            var v = src.GetValue(a);
            p.SetValue(f, v is List<string> l ? new List<string>(l) : v);
        }
        return f;
    }

    public void ApplyStep(OnboardingApplication a, int step)
    {
        foreach (var name in StepFields[step])
        {
            var v = typeof(ApplicationForm).GetProperty(name)!.GetValue(this);
            if (v is string s) v = string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            typeof(OnboardingApplication).GetProperty(name)!.SetValue(a, v is List<string> l ? new List<string>(l.Distinct()) : v);
        }
        // Clear dependent fields that are no longer applicable (keeps data consistent).
        if (step == 2)
        {
            if (a.VatRegistered != true) { a.VatNumber = null; a.VatGroupMember = false; }
            if (!a.VatGroupMember) { a.VatGroupNumber = null; a.VatGroupName = null; }
            if (a.VatNumber != null) a.VatNumber = a.VatNumber.ToUpperInvariant().Replace(" ", "");
        }
        if (step == 5)
        {
            if (!a.ReadyForProductionOnboarding) a.TargetGoLiveDate = null;
            if (!a.DocumentScope.Contains("Other")) a.OtherDocumentTypeDescription = null;
        }
    }
}

public abstract class ParticipantPageBase : PageModel
{
    protected readonly AppDbContext Db;
    protected ParticipantPageBase(AppDbContext db) { Db = db; }

    protected string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    protected Guid? OrgId => Guid.TryParse(User.FindFirstValue("org_id"), out var g) ? g : null;

    protected async Task<OnboardingApplication?> LoadAsync(Guid id, bool tracking = true)
    {
        var q = Db.Applications.Include(a => a.Documents).Include(a => a.CreatedBy).Include(a => a.Organization).AsQueryable();
        if (!tracking) q = q.AsNoTracking();
        var app = await q.FirstOrDefaultAsync(a => a.Id == id);
        return app != null && app.OrganizationId == OrgId ? app : null;
    }
}

public class IndexModel : ParticipantPageBase
{
    public IndexModel(AppDbContext db) : base(db) { }
    public List<OnboardingApplication> Apps { get; set; } = new();
    public Dictionary<ApplicationStatus, int> Counts { get; set; } = new();

    public async Task OnGetAsync()
    {
        Apps = await Db.Applications.AsNoTracking().Where(a => a.OrganizationId == OrgId).OrderByDescending(a => a.UpdatedAt).ToListAsync();
        foreach (ApplicationStatus s in Enum.GetValues<ApplicationStatus>()) Counts[s] = Apps.Count(a => a.Status == s);
    }
}

public class EditModel : ParticipantPageBase
{
    private readonly OnboardingValidator _validator;
    private readonly DocumentService _docs;
    private readonly WorkflowService _workflow;
    private readonly AuditService _audit;
    private readonly LookupService _lookups;
    private readonly UserManager<ApplicationUser> _users;
    private readonly ILogger<EditModel> _log;

    public EditModel(AppDbContext db, OnboardingValidator validator, DocumentService docs, WorkflowService workflow, AuditService audit,
        LookupService lookups, UserManager<ApplicationUser> users, ILogger<EditModel> log) : base(db)
    { _validator = validator; _docs = docs; _workflow = workflow; _audit = audit; _lookups = lookups; _users = users; _log = log; }

    public OnboardingApplication? App { get; set; }
    [BindProperty] public ApplicationForm Form { get; set; } = new();
    [BindProperty] public string? ResponseNote { get; set; }
    public int Step { get; set; } = 1;
    public Dictionary<int, bool> Completion { get; set; } = new();
    public Dictionary<string, List<string>> Lookups { get; set; } = new();
    public List<DocumentRequirement> Requirements { get; set; } = new();
    public HashSet<string> RequiredDocCodes { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public ApplicationComment? LatestClarification { get; set; }
    public bool HasPrevious { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid? id, int step = 1)
    {
        if (id == null)
        {
            HasPrevious = await Db.Applications.AnyAsync(a => a.OrganizationId == OrgId);
            return Page(); // start screen
        }
        App = await LoadAsync(id.Value);
        if (App == null) return NotFound();
        if (!App.IsEditableByParticipant) return RedirectToPage("View", new { id });
        Step = Math.Clamp(step, 1, 7);
        Form = ApplicationForm.From(App);
        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostCreateAsync(bool copyPrevious)
    {
        var user = await _users.Users.Include(u => u.Organization).FirstAsync(u => u.Id == UserId);
        if (user.OrganizationId == null) { TempData["Error"] = "Your account is not linked to an organisation."; return RedirectToPage("Index"); }

        var open = await Db.Applications.AnyAsync(a => a.OrganizationId == user.OrganizationId &&
            (a.Status == ApplicationStatus.PendingApproval || a.Status == ApplicationStatus.ReturnedForClarification));
        if (open) { TempData["Error"] = "Your organisation already has an application in review. Please wait for a decision before starting another."; return RedirectToPage("Index"); }

        var app = new OnboardingApplication
        {
            ApplicationNumber = await Db.NextApplicationNumberAsync(),
            OrganizationId = user.OrganizationId.Value,
            CreatedById = user.Id,
            LegalEntityName = user.Organization!.Name,
            CrNumber = user.Organization.CrNumber,
            PrimaryContactName = user.FullName,
            PrimaryContactEmail = user.Email,
            PrimaryContactMobile = user.PhoneNumber
        };
        if (copyPrevious)
        {
            var prev = await Db.Applications.AsNoTracking().Where(a => a.OrganizationId == user.OrganizationId).OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync();
            if (prev != null)
                foreach (var step in new[] { 1, 2, 3, 4, 5 }) ApplicationForm.From(prev).ApplyStep(app, step);
        }
        Db.Applications.Add(app);
        Db.StatusHistory.Add(new StatusHistory { ApplicationId = app.Id, ToStatus = ApplicationStatus.Draft, Stage = app.OnboardingStage, Note = "Application created", ActorId = user.Id, ActorName = user.FullName });
        _audit.Add("Application.Created", "Application", app.ApplicationNumber, null, new { app.LegalEntityName, app.CrNumber, CopiedFromPrevious = copyPrevious });
        await Db.SaveChangesAsync();

        try { await _docs.EnsureFolderAsync(app); await Db.SaveChangesAsync(); }
        catch (Exception ex) { _log.LogWarning(ex, "Folder creation deferred for {App}", app.ApplicationNumber); }

        TempData["Success"] = $"Application {app.ApplicationNumber} created. Your progress is saved automatically as you go.";
        return RedirectToPage("Edit", new { id = app.Id, step = 1 });
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid id, int step, string nav)
    {
        App = await LoadAsync(id);
        if (App == null) return NotFound();
        if (!App.IsEditableByParticipant) return RedirectToPage("View", new { id });
        Step = Math.Clamp(step, 1, 7);

        // Values that fail type conversion (e.g. bad dates) are surfaced as inline errors.
        var typeErrors = ModelState.Where(kv => kv.Key.StartsWith("Form.") && kv.Value!.Errors.Count > 0)
            .ToDictionary(kv => kv.Key.Replace("Form.", ""), kv => kv.Value!.Errors[0].ErrorMessage);
        Form.ApplyStep(App, Step);
        _audit.AddChanges(Db.Entry(App), "Application.Updated", "Application", App.ApplicationNumber);
        App.UpdatedAt = DateTime.UtcNow;

        var result = await _validator.ValidateStepAsync(App, Step);
        foreach (var e in typeErrors) result.Add(e.Key, "Enter a valid value.");
        if (result.IsValid) App.LastCompletedStep = Math.Max(App.LastCompletedStep, Step);

        try { await Db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = "This application was changed in another window. Your latest changes were not saved; please review and try again.";
            return RedirectToPage("Edit", new { id, step = Step });
        }

        int target = nav switch
        {
            "next" => result.IsValid ? Math.Min(Step + 1, 7) : Step,
            "prev" => Math.Max(Step - 1, 1),
            _ when nav?.StartsWith("goto:") == true && int.TryParse(nav[5..], out var g) => Math.Clamp(g, 1, 7),
            _ => Step
        };

        if (target == Step && !result.IsValid)
        {
            ModelState.Clear();
            foreach (var e in result.Errors) ModelState.AddModelError(e.Key.StartsWith("doc_") ? e.Key : "Form." + e.Key, e.Value);
            Warnings = result.Warnings;
            Form = ApplicationForm.From(App);
            await PrepareAsync();
            return Page();
        }
        if (nav == "save") TempData["Success"] = "Draft saved. You can come back and continue any time.";
        else if (result.Warnings.Count > 0) TempData["Error"] = string.Join(" ", result.Warnings);
        return RedirectToPage("Edit", new { id, step = target });
    }

    public async Task<IActionResult> OnPostUploadAsync(Guid id, string docType, IFormFile? file)
    {
        App = await LoadAsync(id);
        if (App == null || !App.IsEditableByParticipant) return new JsonResult(new { ok = false, error = "This application cannot be changed." }) { StatusCode = 400 };
        var req = await Db.DocumentRequirements.AsNoTracking().FirstOrDefaultAsync(r => r.Code == docType && r.IsActive);
        if (req == null || file == null) return new JsonResult(new { ok = false, error = "Choose a file to upload." }) { StatusCode = 400 };
        try
        {
            var (doc, error) = await _docs.UploadAsync(App, req, file, UserId);
            return doc == null
                ? new JsonResult(new { ok = false, error }) { StatusCode = 400 }
                : new JsonResult(new { ok = true, id = doc.Id, name = doc.FileName });
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Upload failed for {App}", App.ApplicationNumber);
            return new JsonResult(new { ok = false, error = "The document store is unavailable. Please try again shortly." }) { StatusCode = 500 };
        }
    }

    public async Task<IActionResult> OnPostRemoveDocAsync(Guid id, Guid docId)
    {
        App = await LoadAsync(id);
        if (App == null || !App.IsEditableByParticipant) return NotFound();
        var d = App.Documents.FirstOrDefault(x => x.Id == docId && x.IsCurrent);
        if (d != null) await _docs.RemoveAsync(App, d);
        return RedirectToPage("Edit", new { id, step = WizardSteps.Documents });
    }

    public async Task<IActionResult> OnPostSubmitAsync(Guid id)
    {
        App = await LoadAsync(id);
        if (App == null) return NotFound();
        if (!App.IsEditableByParticipant) return RedirectToPage("View", new { id });
        Step = WizardSteps.Review;
        Form.ApplyStep(App, Step);
        await Db.SaveChangesAsync();

        var user = await _users.FindByIdAsync(UserId);
        var (result, _) = await _validator.ValidateForSubmitAsync(App, user!.EmailConfirmed);
        if (App.Status == ApplicationStatus.ReturnedForClarification && string.IsNullOrWhiteSpace(ResponseNote))
            result.Add("ResponseNote", "Please describe what you changed in response to the clarification request.");
        if (!result.IsValid)
        {
            ModelState.Clear();
            foreach (var e in result.Errors) ModelState.AddModelError(e.Key is "ResponseNote" or "Email" || e.Key.StartsWith("doc_") ? e.Key : "Form." + e.Key, e.Value);
            Form = ApplicationForm.From(App);
            await PrepareAsync();
            TempData["Error"] = "Some information is missing or invalid. Check the steps marked as incomplete.";
            return Page();
        }
        try
        {
            await _workflow.SubmitAsync(App, user, ResponseNote);
        }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; return RedirectToPage("Edit", new { id, step = 7 }); }
        TempData["Success"] = $"Application {App.ApplicationNumber} submitted. We'll email you when there's an update.";
        return RedirectToPage("View", new { id });
    }

    private async Task PrepareAsync()
    {
        foreach (var c in new[] { "CompanyType", "IndustrySector", "Governorate", "Country", "IdentifierScheme", "PeppolRole", "ErpSystem", "ReadinessStatus", "ProductionEnvironment" })
            Lookups[c] = await _lookups.GetAsync(c);
        Completion = await _validator.StepCompletionAsync(App!);
        Requirements = await Db.DocumentRequirements.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ToListAsync();
        RequiredDocCodes = (await _validator.RequiredDocumentsAsync(App!)).Select(r => r.Code).ToHashSet();
        if (App!.Status == ApplicationStatus.ReturnedForClarification)
            LatestClarification = await Db.Comments.AsNoTracking().Include(c => c.Author)
                .Where(c => c.ApplicationId == App.Id && c.Kind == CommentKind.Clarification).OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync();
    }

    public List<string> L(string category) => Lookups.TryGetValue(category, out var v) ? v : new();
}

public class ViewModel : ParticipantPageBase
{
    public ViewModel(AppDbContext db) : base(db) { }
    public OnboardingApplication App { get; set; } = null!;
    public List<StatusHistory> History { get; set; } = new();
    public List<ApplicationComment> Comments { get; set; } = new();
    public List<string> Stages { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var app = await LoadAsync(id, tracking: false);
        if (app == null) return NotFound();
        App = app;
        History = await Db.StatusHistory.AsNoTracking().Where(h => h.ApplicationId == id).OrderByDescending(h => h.At).ToListAsync();
        Comments = await Db.Comments.AsNoTracking().Include(c => c.Author)
            .Where(c => c.ApplicationId == id && c.Kind != CommentKind.Internal).OrderByDescending(c => c.CreatedAt).ToListAsync();
        Stages = await Db.Lookups.AsNoTracking().Where(l => l.Category == "OnboardingStage" && l.IsActive && l.Value != "On Hold" && l.Value != "Rejected")
            .OrderBy(l => l.SortOrder).Select(l => l.Value).ToListAsync();
        return Page();
    }
}
