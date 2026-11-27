using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;
using PeppolOman.Portal.Services;

namespace PeppolOman.Portal.Pages.Review;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly LookupService _lookups;
    public IndexModel(AppDbContext db, SettingsService settings, LookupService lookups) { _db = db; _settings = settings; _lookups = lookups; }

    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; } = "Queue";
    [BindProperty(SupportsGet = true)] public string? Stage { get; set; }
    [BindProperty(SupportsGet = true)] public bool Mine { get; set; }
    [BindProperty(SupportsGet = true)] public bool Overdue { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNo { get; set; } = 1;
    public const int PageSize = 25;

    public List<OnboardingApplication> Items { get; set; } = new();
    public int Total { get; set; }
    public int SlaDays { get; set; }
    public Dictionary<string, int> Kpi { get; set; } = new();
    public List<string> Stages { get; set; } = new();

    public async Task OnGetAsync()
    {
        SlaDays = await _settings.GetIntAsync(SettingKeys.SlaDays, 5);
        Stages = await _lookups.GetAsync("OnboardingStage");
        var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var counts = await _db.Applications.GroupBy(a => a.Status).Select(g => new { g.Key, C = g.Count() }).ToListAsync();
        Kpi["Pending"] = counts.FirstOrDefault(c => c.Key == ApplicationStatus.PendingApproval)?.C ?? 0;
        Kpi["Clarification"] = counts.FirstOrDefault(c => c.Key == ApplicationStatus.ReturnedForClarification)?.C ?? 0;
        Kpi["ApprovedMonth"] = await _db.Applications.CountAsync(a => a.Status == ApplicationStatus.Approved && a.DecisionAt >= monthStart);
        Kpi["RejectedMonth"] = await _db.Applications.CountAsync(a => a.Status == ApplicationStatus.Rejected && a.DecisionAt >= monthStart);
        var cutoff = DateTime.UtcNow.AddDays(-SlaDays);
        Kpi["Overdue"] = await _db.Applications.CountAsync(a => a.Status == ApplicationStatus.PendingApproval && a.SubmittedAt < cutoff);

        var q = _db.Applications.AsNoTracking().Include(a => a.AssignedOfficer).Where(a => a.Status != ApplicationStatus.Draft);
        q = Status switch
        {
            "Queue" or null or "" => q.Where(a => a.Status == ApplicationStatus.PendingApproval || a.Status == ApplicationStatus.ReturnedForClarification),
            "All" => q,
            _ when Enum.TryParse<ApplicationStatus>(Status, out var s) => q.Where(a => a.Status == s),
            _ => q
        };
        if (!string.IsNullOrWhiteSpace(Q))
        {
            var t = $"%{Q.Trim()}%";
            q = q.Where(a => EF.Functions.ILike(a.ApplicationNumber, t) || EF.Functions.ILike(a.LegalEntityName!, t) || EF.Functions.ILike(a.CrNumber!, t)
                             || EF.Functions.ILike(a.VatNumber!, t) || EF.Functions.ILike(a.ParticipantIdentifier!, t));
        }
        if (!string.IsNullOrEmpty(Stage)) q = q.Where(a => a.OnboardingStage == Stage);
        if (Mine)
        {
            var me = User.FindFirstValue(ClaimTypes.NameIdentifier);
            q = q.Where(a => a.AssignedApproverId == me || a.AssignedOfficerId == me);
        }
        if (Overdue) q = q.Where(a => a.Status == ApplicationStatus.PendingApproval && a.SubmittedAt < cutoff);

        Total = await q.CountAsync();
        PageNo = Math.Max(1, PageNo);
        Items = await q.OrderBy(a => a.Status == ApplicationStatus.PendingApproval ? 0 : 1).ThenBy(a => a.SubmittedAt)
            .Skip((PageNo - 1) * PageSize).Take(PageSize).ToListAsync();
    }
}

public class DetailModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _workflow;
    private readonly UserManager<ApplicationUser> _users;
    private readonly LookupService _lookups;
    private readonly AuditService _audit;
    private readonly OnboardingValidator _validator;

    public DetailModel(AppDbContext db, WorkflowService workflow, UserManager<ApplicationUser> users, LookupService lookups, AuditService audit, OnboardingValidator validator)
    { _db = db; _workflow = workflow; _users = users; _lookups = lookups; _audit = audit; _validator = validator; }

    public OnboardingApplication App { get; set; } = null!;
    public List<StatusHistory> History { get; set; } = new();
    public List<ApplicationComment> Comments { get; set; } = new();
    public List<AuditLog> Audit { get; set; } = new();
    public List<ApplicationUser> Staff { get; set; } = new();
    public List<string> Stages { get; set; } = new();
    public List<string> Risks { get; set; } = new();
    public List<string> Checks { get; set; } = new();
    public List<OnboardingApplication> RelatedApps { get; set; } = new();

    private async Task<OnboardingApplication?> Load(Guid id) =>
        await _db.Applications.Include(a => a.Documents).Include(a => a.CreatedBy).Include(a => a.Organization).FirstOrDefaultAsync(a => a.Id == id);

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var app = await Load(id);
        if (app == null) return NotFound();
        App = app;
        History = await _db.StatusHistory.AsNoTracking().Where(h => h.ApplicationId == id).OrderByDescending(h => h.At).ToListAsync();
        Comments = await _db.Comments.AsNoTracking().Include(c => c.Author).Where(c => c.ApplicationId == id).OrderByDescending(c => c.CreatedAt).ToListAsync();
        Audit = await _db.AuditLogs.AsNoTracking().Where(l => l.EntityType == "Application" && l.EntityId == app.ApplicationNumber).OrderByDescending(l => l.Id).Take(100).ToListAsync();
        var approvers = await _users.GetUsersInRoleAsync(Roles.Approver);
        var admins = await _users.GetUsersInRoleAsync(Roles.Admin);
        Staff = approvers.Concat(admins).Where(u => u.IsActive).DistinctBy(u => u.Id).OrderBy(u => u.FullName).ToList();
        Stages = await _lookups.GetAsync("OnboardingStage");
        Risks = await _lookups.GetAsync("RiskLevel");
        RelatedApps = await _db.Applications.AsNoTracking().Where(a => a.Id != id && (a.OrganizationId == app.OrganizationId || (app.CrNumber != null && a.CrNumber == app.CrNumber))).OrderByDescending(a => a.CreatedAt).ToListAsync();

        // Automated reviewer checklist
        var (result, _) = await _validator.ValidateForSubmitAsync(app, true);
        Checks = result.Errors.Values.ToList();
        Checks.AddRange(result.Warnings);
        return Page();
    }

    private async Task<ApplicationUser> Me() => (await _users.GetUserAsync(User))!;

    public async Task<IActionResult> OnPostDecisionAsync(Guid id, string decision, string? comments)
    {
        var app = await Load(id);
        if (app == null) return NotFound();
        try
        {
            var me = await Me();
            switch (decision)
            {
                case "approve": await _workflow.ApproveAsync(app, me, comments); TempData["Success"] = $"{app.ApplicationNumber} approved. Onboarding package generated and participant notified."; break;
                case "reject": await _workflow.RejectAsync(app, me, comments ?? ""); TempData["Success"] = $"{app.ApplicationNumber} rejected. Participant notified."; break;
                case "clarify": await _workflow.RequestClarificationAsync(app, me, comments ?? ""); TempData["Success"] = $"Clarification requested for {app.ApplicationNumber}."; break;
            }
        }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        catch (DbUpdateConcurrencyException) { TempData["Error"] = "Another reviewer updated this application at the same time. Please review the latest version."; }
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostInternalAsync(Guid id, string? officerId, string? approverId, string? notes, string? risk, string? stage)
    {
        var app = await Load(id);
        if (app == null) return NotFound();
        await _workflow.UpdateInternalAsync(app, officerId, approverId, notes, risk, stage);
        TempData["Success"] = "Internal processing details saved.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostCommentAsync(Guid id, string body)
    {
        var app = await Load(id);
        if (app == null || string.IsNullOrWhiteSpace(body)) return RedirectToPage(new { id });
        var me = await Me();
        _db.Comments.Add(new ApplicationComment { ApplicationId = id, AuthorId = me.Id, Kind = CommentKind.Internal, Body = body.Trim() });
        _audit.Add("Application.InternalNote", "Application", app.ApplicationNumber, null, body.Trim());
        await _db.SaveChangesAsync();
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostProvisionedAsync(Guid id)
    {
        var app = await Load(id);
        if (app == null || app.Status != ApplicationStatus.Approved) return RedirectToPage(new { id });
        app.Provisioning = ProvisioningStatus.Provisioned;
        app.OnboardingStage = "Go Live";
        var me = await Me();
        _db.StatusHistory.Add(new StatusHistory { ApplicationId = id, FromStatus = app.Status, ToStatus = app.Status, Stage = "Go Live", Note = "Provisioned on Peppol SMP / Directory", ActorId = me.Id, ActorName = me.FullName });
        _audit.Add("Application.Provisioned", "Application", app.ApplicationNumber, new { Provisioning = "ReadyForProvisioning" }, new { Provisioning = "Provisioned" });
        await _db.SaveChangesAsync();
        TempData["Success"] = "Marked as provisioned and live.";
        return RedirectToPage(new { id });
    }
}
