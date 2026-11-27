using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;
using PeppolOman.Portal.Services;

namespace PeppolOman.Portal.Pages.Admin;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly StorageResolver _storage;
    private readonly UserManager<ApplicationUser> _users;
    public IndexModel(AppDbContext db, SettingsService settings, StorageResolver storage, UserManager<ApplicationUser> users) { _db = db; _settings = settings; _storage = storage; _users = users; }

    public int Total, Approved, Pending, Rejected, Clarification, Drafts, ThisMonth, Users, Participants, Staff, Orgs, ActiveLast30, Documents;
    public long StorageBytes; public string StorageProvider = "";
    public double? SlaCompliance; public int SlaDays; public double? AvgDecisionDays;
    public List<(string Label, int Count)> Monthly = new(), ByStage = new(), ByReadiness = new(), ByScheme = new();

    public async Task OnGetAsync()
    {
        var byStatus = await _db.Applications.GroupBy(a => a.Status).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
        int S(ApplicationStatus s) => byStatus.GetValueOrDefault(s);
        Approved = S(ApplicationStatus.Approved); Pending = S(ApplicationStatus.PendingApproval); Rejected = S(ApplicationStatus.Rejected);
        Clarification = S(ApplicationStatus.ReturnedForClarification); Drafts = S(ApplicationStatus.Draft); Total = byStatus.Values.Sum();

        var now = DateTime.UtcNow;
        var start = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-5);
        var created = await _db.Applications.Where(a => a.CreatedAt >= start).Select(a => a.CreatedAt).ToListAsync();
        for (var i = 0; i < 6; i++)
        {
            var m = start.AddMonths(i);
            Monthly.Add((m.ToString("MMM"), created.Count(c => c.Year == m.Year && c.Month == m.Month)));
        }
        ThisMonth = Monthly[^1].Count;

        ByStage = (await _db.Applications.Where(a => a.Status != ApplicationStatus.Draft).GroupBy(a => a.OnboardingStage).Select(g => new { g.Key, C = g.Count() }).ToListAsync())
            .OrderByDescending(x => x.C).Select(x => (x.Key, x.C)).ToList();
        ByReadiness = (await _db.Applications.Where(a => a.ReadinessStatus != null).GroupBy(a => a.ReadinessStatus!).Select(g => new { g.Key, C = g.Count() }).ToListAsync())
            .OrderByDescending(x => x.C).Select(x => (x.Key, x.C)).ToList();

        SlaDays = await _settings.GetIntAsync(SettingKeys.SlaDays, 5);
        var decided = await _db.Applications.Where(a => a.DecisionAt != null && a.FirstSubmittedAt != null).Select(a => new { a.FirstSubmittedAt, a.DecisionAt }).ToListAsync();
        if (decided.Count > 0)
        {
            SlaCompliance = decided.Count(d => (d.DecisionAt!.Value - d.FirstSubmittedAt!.Value).TotalDays <= SlaDays) * 100.0 / decided.Count;
            AvgDecisionDays = decided.Average(d => (d.DecisionAt!.Value - d.FirstSubmittedAt!.Value).TotalDays);
        }

        Users = await _users.Users.CountAsync();
        Participants = (await _users.GetUsersInRoleAsync(Roles.Participant)).Count;
        Staff = Users - Participants;
        Orgs = await _db.Organizations.CountAsync();
        ActiveLast30 = await _users.Users.CountAsync(u => u.LastLoginAt >= now.AddDays(-30));
        Documents = await _db.Documents.CountAsync(d => d.IsCurrent);

        var storage = await _storage.CurrentAsync();
        StorageProvider = storage.Name;
        StorageBytes = await _db.Documents.SumAsync(d => (long?)d.SizeBytes) ?? 0;
    }
}

public class UsersModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public UsersModel(UserManager<ApplicationUser> users, AppDbContext db, AuditService audit) { _users = users; _db = db; _audit = audit; }

    public record Row(ApplicationUser User, string Role, bool Locked);
    public List<Row> Rows { get; set; } = new();
    public List<Organization> Orgs { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? Role { get; set; }

    public async Task OnGetAsync()
    {
        var q = _users.Users.Include(u => u.Organization).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(Q)) { var t = $"%{Q}%"; q = q.Where(u => EF.Functions.ILike(u.Email!, t) || EF.Functions.ILike(u.FullName, t) || EF.Functions.ILike(u.Organization!.Name, t)); }
        var list = await q.OrderBy(u => u.FullName).Take(500).ToListAsync();
        var roleMap = await (from ur in _db.UserRoles join r in _db.Roles on ur.RoleId equals r.Id select new { ur.UserId, r.Name }).ToListAsync();
        Rows = list.Select(u => new Row(u, roleMap.FirstOrDefault(r => r.UserId == u.Id)?.Name ?? "-", u.LockoutEnd > DateTimeOffset.UtcNow))
            .Where(r => string.IsNullOrEmpty(Role) || r.Role == Role).ToList();
        Orgs = await _db.Organizations.AsNoTracking().OrderBy(o => o.Name).ToListAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync(string fullName, string email, string role, string password, Guid? orgId)
    {
        if (!Roles.All.Contains(role)) return BadRequest();
        if (role == Roles.Participant && orgId == null) { TempData["Error"] = "Choose an organisation for a participant user."; return RedirectToPage(); }
        var u = new ApplicationUser { UserName = email.Trim(), Email = email.Trim(), FullName = fullName.Trim(), EmailConfirmed = true, OrganizationId = role == Roles.Participant ? orgId : null };
        var res = await _users.CreateAsync(u, password);
        if (!res.Succeeded) { TempData["Error"] = string.Join(" ", res.Errors.Select(e => e.Description)); return RedirectToPage(); }
        await _users.AddToRoleAsync(u, role);
        await _audit.LogAsync("Admin.UserCreated", "User", u.Id, null, new { u.Email, role, orgId });
        TempData["Success"] = $"User {u.Email} created with role {role}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRoleAsync(string id, string role)
    {
        var u = await _users.FindByIdAsync(id);
        if (u == null || !Roles.All.Contains(role)) return NotFound();
        if (u.Id == _users.GetUserId(User)) { TempData["Error"] = "You can't change your own role."; return RedirectToPage(); }
        var old = await _users.GetRolesAsync(u);
        await _users.RemoveFromRolesAsync(u, old);
        await _users.AddToRoleAsync(u, role);
        await _users.UpdateSecurityStampAsync(u); // forces re-login with new permissions
        await _audit.LogAsync("Admin.RoleChanged", "User", u.Id, new { Roles = old }, new { Roles = new[] { role } });
        TempData["Success"] = $"{u.Email} is now {role}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleAsync(string id)
    {
        var u = await _users.FindByIdAsync(id);
        if (u == null) return NotFound();
        if (u.Id == _users.GetUserId(User)) { TempData["Error"] = "You can't deactivate your own account."; return RedirectToPage(); }
        u.IsActive = !u.IsActive;
        await _users.UpdateAsync(u);
        await _users.UpdateSecurityStampAsync(u);
        await _audit.LogAsync(u.IsActive ? "Admin.UserActivated" : "Admin.UserDeactivated", "User", u.Id, null, new { u.Email });
        TempData["Success"] = $"{u.Email} {(u.IsActive ? "activated" : "deactivated")}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostUnlockAsync(string id)
    {
        var u = await _users.FindByIdAsync(id);
        if (u == null) return NotFound();
        await _users.SetLockoutEndDateAsync(u, null);
        await _users.ResetAccessFailedCountAsync(u);
        await _audit.LogAsync("Admin.UserUnlocked", "User", u.Id, null, new { u.Email });
        TempData["Success"] = $"{u.Email} unlocked.";
        return RedirectToPage();
    }
}

public class LookupsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public LookupsModel(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }
    [BindProperty(SupportsGet = true)] public string Category { get; set; } = "CompanyType";
    public List<LookupValue> Items { get; set; } = new();

    public async Task OnGetAsync()
    {
        if (!LookupService.Categories.Contains(Category)) Category = LookupService.Categories[0];
        Items = await _db.Lookups.AsNoTracking().Where(l => l.Category == Category).OrderBy(l => l.SortOrder).ThenBy(l => l.Value).ToListAsync();
    }

    public async Task<IActionResult> OnPostAddAsync(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && LookupService.Categories.Contains(Category) && !await _db.Lookups.AnyAsync(l => l.Category == Category && l.Value == value.Trim()))
        {
            var max = await _db.Lookups.Where(l => l.Category == Category).MaxAsync(l => (int?)l.SortOrder) ?? 0;
            _db.Lookups.Add(new LookupValue { Category = Category, Value = value.Trim(), SortOrder = max + 1 });
            _audit.Add("Admin.LookupAdded", "Lookup", Category, null, value.Trim());
            await _db.SaveChangesAsync();
        }
        return RedirectToPage(new { Category });
    }

    public async Task<IActionResult> OnPostUpdateAsync(int id, string value, int sortOrder, bool isActive)
    {
        var l = await _db.Lookups.FindAsync(id);
        if (l != null)
        {
            var before = new { l.Value, l.SortOrder, l.IsActive };
            l.Value = value.Trim(); l.SortOrder = sortOrder; l.IsActive = isActive;
            _audit.Add("Admin.LookupUpdated", "Lookup", l.Category, before, new { l.Value, l.SortOrder, l.IsActive });
            await _db.SaveChangesAsync();
            TempData["Success"] = "Saved.";
        }
        return RedirectToPage(new { Category });
    }
}

public class DocumentsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public DocumentsModel(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }
    public List<DocumentRequirement> Items { get; set; } = new();
    public async Task OnGetAsync() => Items = await _db.DocumentRequirements.AsNoTracking().OrderBy(d => d.SortOrder).ToListAsync();

    public async Task<IActionResult> OnPostSaveAsync(int id, string code, string name, string? description, string allowedExtensions, int maxSizeMb, DocumentRequirementRule rule, bool allowMultiple, int sortOrder, bool isActive)
    {
        var d = id == 0 ? new DocumentRequirement() : await _db.DocumentRequirements.FindAsync(id);
        if (d == null) return NotFound();
        if (id == 0)
        {
            d.Code = new string(code.ToUpperInvariant().Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            if (string.IsNullOrEmpty(d.Code) || await _db.DocumentRequirements.AnyAsync(x => x.Code == d.Code)) { TempData["Error"] = "Code must be unique."; return RedirectToPage(); }
            _db.DocumentRequirements.Add(d);
        }
        d.Name = name.Trim(); d.Description = description; d.MaxSizeMb = Math.Clamp(maxSizeMb, 1, 25);
        d.AllowedExtensions = string.Join(",", allowedExtensions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant()));
        d.Rule = rule; d.AllowMultiple = allowMultiple; d.SortOrder = sortOrder; d.IsActive = isActive;
        _audit.Add("Admin.DocumentRequirementSaved", "DocumentRequirement", d.Code, null, new { d.Name, d.Rule, d.AllowedExtensions, d.MaxSizeMb, d.IsActive });
        await _db.SaveChangesAsync();
        TempData["Success"] = $"{d.Name} saved.";
        return RedirectToPage();
    }
}

public class TemplatesModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    public TemplatesModel(AppDbContext db, AuditService audit) { _db = db; _audit = audit; }
    public List<EmailTemplate> Items { get; set; } = new();
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }
    public EmailTemplate? Current { get; set; }

    public static readonly string[] Placeholders = { "ApplicationNumber", "LegalEntityName", "CrNumber", "VatNumber", "ParticipantIdentifier", "Status", "SubmissionDate", "ApprovalDate", "ParticipantName", "SystemLink", "ReviewLink", "Comments", "Reason", "FullName", "CompanyName", "VerificationLink", "ResetLink" };

    public async Task OnGetAsync()
    {
        Items = await _db.EmailTemplates.AsNoTracking().OrderBy(t => t.Name).ToListAsync();
        Current = Items.FirstOrDefault(t => t.Id == Id) ?? Items.FirstOrDefault();
    }

    public async Task<IActionResult> OnPostAsync(int id, string subject, string body, bool isEnabled, string? additionalRecipients)
    {
        var t = await _db.EmailTemplates.FindAsync(id);
        if (t == null) return NotFound();
        var before = new { t.Subject, t.IsEnabled, t.AdditionalRecipients };
        t.Subject = subject; t.Body = body; t.IsEnabled = isEnabled; t.AdditionalRecipients = additionalRecipients;
        _audit.Add("Admin.EmailTemplateUpdated", "EmailTemplate", t.Key, before, new { t.Subject, t.IsEnabled, t.AdditionalRecipients });
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Template \"{t.Name}\" saved.";
        return RedirectToPage(new { Id = id });
    }
}

public class OutboxModel : PageModel
{
    private readonly AppDbContext _db;
    public OutboxModel(AppDbContext db) { _db = db; }
    public List<EmailMessage> Items { get; set; } = new();
    public EmailMessage? Current { get; set; }
    public async Task OnGetAsync(long? id)
    {
        Items = await _db.EmailMessages.AsNoTracking().OrderByDescending(m => m.Id).Take(200).ToListAsync();
        if (id.HasValue) Current = await _db.EmailMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id);
    }
}

public class SettingsModel : PageModel
{
    private readonly SettingsService _settings;
    private readonly AuditService _audit;
    private readonly SharePointStorage _sp;
    public SettingsModel(SettingsService settings, AuditService audit, SharePointStorage sp) { _settings = settings; _audit = audit; _sp = sp; }

    public static readonly (string Group, (string Key, string Label, string? Help)[] Fields)[] Groups =
    {
        ("Branding", new (string, string, string?)[] {
            (BrandingService.Company, "Company name", "Shown in the header, sign-in page, PDFs and emails."),
            (BrandingService.Product, "Product name", null),
            (BrandingService.Tagline, "Tagline", null),
            (BrandingService.Primary, "Primary colour (hex)", "e.g. #0E2A47 — header, buttons, links"),
            (BrandingService.PrimaryDark, "Dark primary colour (hex)", "Top bar and hover states"),
            (BrandingService.Accent, "Accent colour (hex)", "Highlights and logo mark"),
            (BrandingService.Footer, "Footer text", null) }),
        ("General", new (string, string, string?)[] {
            (SettingKeys.PortalName, "Portal name", null),
            (SettingKeys.PortalBaseUrl, "Public base URL", "Used in email links, e.g. https://onboarding.peppol.om"),
            (SettingKeys.DemoMode, "Demo mode (true/false)", "Shows verification and reset links on screen when email is not configured. Turn off in production.") }),
        ("Workflow & notifications", new (string, string, string?)[] {
            (SettingKeys.SlaDays, "Review SLA (days)", "Target days from first submission to decision."),
            (SettingKeys.ApproverNotificationList, "Extra approver notification list", "Comma-separated emails notified on every submission, in addition to all approvers.") }),
        ("Document storage", new (string, string, string?)[] {
            (SettingKeys.StorageProvider, "Storage provider (Local / SharePoint)", null),
            (SettingKeys.StorageRootFolder, "Root storage folder", "e.g. Peppol Oman Participants"),
            (SettingKeys.StorageFolderPattern, "Folder naming format", "Fixed: [Application Number]_[Legal Entity Name]"),
            (SettingKeys.LocalRoot, "Local storage path", "Only for Local provider. Defaults to App_Data/documents."),
            (SettingKeys.SpSiteUrl, "SharePoint site URL", "e.g. https://contoso.sharepoint.com/sites/PeppolOnboarding"),
            (SettingKeys.SpLibrary, "Document library", "e.g. Documents"),
            (SettingKeys.SpTenantId, "Microsoft 365 tenant ID", "App registration used only for storage (Graph application permission)."),
            (SettingKeys.SpClientId, "App (client) ID", null),
            (SettingKeys.SpClientSecret, "Client secret", "Stored encrypted. Leave blank to keep the current value.") }),
        ("Email (SMTP)", new (string, string, string?)[] {
            (SettingKeys.SmtpHost, "SMTP host", "Leave blank to log emails to the outbox only."),
            (SettingKeys.SmtpPort, "SMTP port", null),
            (SettingKeys.SmtpUseSsl, "Use TLS (true/false)", null),
            (SettingKeys.SmtpUser, "SMTP user", null),
            (SettingKeys.SmtpPassword, "SMTP password", "Stored encrypted. Leave blank to keep the current value."),
            (SettingKeys.EmailFrom, "From address", null),
            (SettingKeys.EmailFromName, "From name", null) }),
        ("Security & validation", new (string, string, string?)[] {
            (SettingKeys.ClamAvHost, "ClamAV host", "Optional virus scanning via clamd. Leave blank to use content-signature checks only."),
            (SettingKeys.ClamAvPort, "ClamAV port", "Default 3310"),
            ("Validation.CrNumberPattern", "CR number pattern (regex)", null),
            ("Validation.VatNumberPattern", "VAT number pattern (regex)", null),
            ("Validation.PhonePattern", "Phone number pattern (regex)", null) })
    };

    public Dictionary<string, string?> Values { get; set; } = new();

    public async Task OnGetAsync()
    {
        foreach (var (_, fields) in Groups)
            foreach (var f in fields)
                Values[f.Key] = SettingKeys.Secrets.Contains(f.Key) ? (await _settings.HasValueAsync(f.Key) ? "••••••••" : "") : await _settings.GetAsync(f.Key);
    }

    public async Task<IActionResult> OnPostAsync(Dictionary<string, string?> values)
    {
        var changed = new List<string>();
        foreach (var (_, fields) in Groups)
            foreach (var f in fields)
            {
                if (!values.TryGetValue(f.Key, out var v)) continue;
                if (SettingKeys.Secrets.Contains(f.Key) && (string.IsNullOrEmpty(v) || v == "••••••••")) continue;
                if (f.Key.StartsWith("Validation.") && !string.IsNullOrEmpty(v))
                    try { _ = new System.Text.RegularExpressions.Regex(v); } catch { TempData["Error"] = $"{f.Label} is not a valid regular expression."; return RedirectToPage(); }
                if (await _settings.GetAsync(f.Key) != v) { await _settings.SetAsync(f.Key, v?.Trim()); changed.Add(f.Key); }
            }
        if (changed.Count > 0) await _audit.LogAsync("Admin.SettingsChanged", "Settings", null, null, changed);
        TempData["Success"] = changed.Count == 0 ? "No changes." : $"Saved {changed.Count} setting(s).";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLogoAsync(IFormFile? logo, bool remove)
    {
        if (remove) { await _settings.SetAsync(BrandingService.Logo, null); await _audit.LogAsync("Admin.LogoRemoved"); TempData["Success"] = "Logo removed."; return RedirectToPage(); }
        var types = new Dictionary<string, string> { [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".svg"] = "image/svg+xml", [".webp"] = "image/webp" };
        var ext = Path.GetExtension(logo?.FileName ?? "").ToLowerInvariant();
        if (logo == null || !types.ContainsKey(ext) || logo.Length > 512 * 1024) { TempData["Error"] = "Upload a PNG, JPG, SVG or WEBP logo up to 512 KB."; return RedirectToPage(); }
        using var ms = new MemoryStream(); await logo.CopyToAsync(ms);
        await _settings.SetAsync(BrandingService.Logo, $"data:{types[ext]};base64,{Convert.ToBase64String(ms.ToArray())}");
        await _audit.LogAsync("Admin.LogoUpdated", "Settings", null, null, new { logo.FileName, logo.Length });
        TempData["Success"] = "Logo updated.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostTestSharePointAsync()
    {
        try { TempData["Success"] = await _sp.TestConnectionAsync(); }
        catch (Exception ex) { TempData["Error"] = "SharePoint connection failed: " + ex.Message; }
        return RedirectToPage();
    }
}

public class AuditModel : PageModel
{
    private readonly AppDbContext _db;
    public AuditModel(AppDbContext db) { _db = db; }
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    [BindProperty(SupportsGet = true)] public string? ActionFilter { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? To { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNo { get; set; } = 1;
    public List<AuditLog> Items { get; set; } = new();
    public int Total { get; set; }
    public string? VerifyResult { get; set; }
    public const int PageSize = 50;

    public async Task OnGetAsync(bool verify = false)
    {
        var q = _db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(Q)) { var t = $"%{Q}%"; q = q.Where(l => EF.Functions.ILike(l.UserEmail!, t) || EF.Functions.ILike(l.EntityId!, t) || EF.Functions.ILike(l.NewValue!, t)); }
        if (!string.IsNullOrWhiteSpace(ActionFilter)) q = q.Where(l => l.Action.StartsWith(ActionFilter));
        if (From.HasValue) { var d = From.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(l => l.Timestamp >= d); }
        if (To.HasValue) { var d = To.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(l => l.Timestamp < d); }
        Total = await q.CountAsync();
        PageNo = Math.Max(1, PageNo);
        Items = await q.OrderByDescending(l => l.Id).Skip((PageNo - 1) * PageSize).Take(PageSize).ToListAsync();
        if (verify) VerifyResult = await VerifyChainAsync();
    }

    /// <summary>Recomputes the SHA-256 chain in the database to prove no record was altered or removed.</summary>
    private async Task<string> VerifyChainAsync()
    {
        var broken = await _db.Database.SqlQueryRaw<long>(@"
            WITH c AS (
              SELECT id, hash, previous_hash, lag(hash) OVER (ORDER BY id) AS expected_prev,
                encode(sha256(convert_to(coalesce(previous_hash,'') || '|' || extract(epoch from timestamp)::text || '|' || coalesce(user_id,'') || '|' || action || '|' ||
                  coalesce(entity_type,'') || '|' || coalesce(entity_id,'') || '|' || coalesce(previous_value,'') || '|' || coalesce(new_value,'') || '|' ||
                  coalesce(ip_address,''), 'UTF8')), 'hex') AS recomputed
              FROM audit_logs)
            SELECT id AS ""Value"" FROM c WHERE hash <> recomputed OR coalesce(previous_hash,'') <> coalesce(expected_prev,'') ORDER BY id LIMIT 1").ToListAsync();
        var count = await _db.AuditLogs.CountAsync();
        return broken.Count == 0 ? $"Integrity verified: all {count:N0} audit records chain correctly." : $"Integrity check FAILED at record #{broken[0]}.";
    }
}
