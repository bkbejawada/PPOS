using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;
using PeppolOman.Portal.Services;

namespace PeppolOman.Portal.Pages.Reports;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly PdfService _pdf;
    private readonly LookupService _lookups;
    private readonly AuditService _audit;
    private readonly BrandingService _branding;
    public IndexModel(AppDbContext db, PdfService pdf, LookupService lookups, AuditService audit, BrandingService branding) { _branding = branding; _db = db; _pdf = pdf; _lookups = lookups; _audit = audit; }

    [BindProperty(SupportsGet = true)] public string? ApplicationNumber { get; set; }
    [BindProperty(SupportsGet = true)] public string? CompanyName { get; set; }
    [BindProperty(SupportsGet = true)] public string? CrNumber { get; set; }
    [BindProperty(SupportsGet = true)] public string? VatNumber { get; set; }
    [BindProperty(SupportsGet = true)] public string? ParticipantIdentifier { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReadinessStatus { get; set; }
    [BindProperty(SupportsGet = true)] public string? ApprovalStatus { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? SubmittedFrom { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? SubmittedTo { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? ApprovedFrom { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? ApprovedTo { get; set; }
    [BindProperty(SupportsGet = true, Name = "p")] public int PageNo { get; set; } = 1;

    public List<OnboardingApplication> Items { get; set; } = new();
    public int Total { get; set; }
    public List<string> ReadinessOptions { get; set; } = new();
    public const int PageSize = 50;

    public static readonly string[] Headers = { "Application No", "Legal Entity", "CR Number", "VAT Number", "Participant ID", "Peppol Role", "Readiness", "Status", "Stage", "Submitted", "Decision" };

    private IQueryable<OnboardingApplication> Query()
    {
        var q = _db.Applications.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(ApplicationNumber)) q = q.Where(a => EF.Functions.ILike(a.ApplicationNumber, "%" + ApplicationNumber.Trim() + "%"));
        if (!string.IsNullOrWhiteSpace(CompanyName)) q = q.Where(a => EF.Functions.ILike(a.LegalEntityName!, "%" + CompanyName.Trim() + "%"));
        if (!string.IsNullOrWhiteSpace(CrNumber)) q = q.Where(a => EF.Functions.ILike(a.CrNumber!, "%" + CrNumber.Trim() + "%"));
        if (!string.IsNullOrWhiteSpace(VatNumber)) q = q.Where(a => EF.Functions.ILike(a.VatNumber!, "%" + VatNumber.Trim() + "%"));
        if (!string.IsNullOrWhiteSpace(ParticipantIdentifier)) q = q.Where(a => EF.Functions.ILike(a.ParticipantIdentifier!, "%" + ParticipantIdentifier.Trim() + "%"));
        if (!string.IsNullOrWhiteSpace(ReadinessStatus)) q = q.Where(a => a.ReadinessStatus == ReadinessStatus);
        if (Enum.TryParse<ApplicationStatus>(ApprovalStatus, out var st)) q = q.Where(a => a.Status == st);
        if (SubmittedFrom.HasValue) { var d = SubmittedFrom.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(a => a.SubmittedAt >= d); }
        if (SubmittedTo.HasValue) { var d = SubmittedTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(a => a.SubmittedAt < d); }
        if (ApprovedFrom.HasValue) { var d = ApprovedFrom.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(a => a.Status == ApplicationStatus.Approved && a.DecisionAt >= d); }
        if (ApprovedTo.HasValue) { var d = ApprovedTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(a => a.Status == ApplicationStatus.Approved && a.DecisionAt < d); }
        return q.OrderByDescending(a => a.CreatedAt);
    }

    public static string?[] Row(OnboardingApplication a) => new[]
    {
        a.ApplicationNumber, a.LegalEntityName, a.CrNumber, a.VatNumber,
        a.ParticipantIdentifier == null ? null : $"{a.ParticipantIdScheme}:{a.ParticipantIdentifier}", a.PeppolRole,
        a.ReadinessStatus, a.Status.ToString(), a.OnboardingStage, a.SubmittedAt?.ToString("yyyy-MM-dd"), a.DecisionAt?.ToString("yyyy-MM-dd")
    };

    public async Task OnGetAsync()
    {
        ReadinessOptions = await _lookups.GetAsync("ReadinessStatus");
        var q = Query();
        Total = await q.CountAsync();
        PageNo = Math.Max(1, PageNo);
        Items = await q.Skip((PageNo - 1) * PageSize).Take(PageSize).ToListAsync();
    }

    private string FilterSummary()
    {
        var parts = new List<string>();
        void Add(string k, object? v) { if (v != null && v.ToString() != "") parts.Add($"{k}: {v}"); }
        Add("App", ApplicationNumber); Add("Company", CompanyName); Add("CR", CrNumber); Add("VAT", VatNumber); Add("Peppol ID", ParticipantIdentifier);
        Add("Readiness", ReadinessStatus); Add("Status", ApprovalStatus); Add("Submitted from", SubmittedFrom); Add("to", SubmittedTo); Add("Approved from", ApprovedFrom); Add("to", ApprovedTo);
        return parts.Count == 0 ? "All applications" : string.Join(" · ", parts);
    }

    public async Task<IActionResult> OnGetExcelAsync()
    {
        var rows = (await Query().Take(50000).ToListAsync()).Select(Row);
        await _audit.LogAsync("Report.Exported", "Report", "Applications", null, new { Format = "Excel", Filters = FilterSummary() });
        return File(_pdf.ReportExcel("Applications", Headers, rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"peppol-applications-{DateTime.UtcNow:yyyyMMdd-HHmm}.xlsx");
    }

    public async Task<IActionResult> OnGetPdfAsync()
    {
        var rows = (await Query().Take(5000).ToListAsync()).Select(Row);
        await _audit.LogAsync("Report.Exported", "Report", "Applications", null, new { Format = "PDF", Filters = FilterSummary() });
        return File(_pdf.ReportPdf("Peppol Oman onboarding applications", FilterSummary(), Headers, rows, await _branding.GetAsync()), "application/pdf", $"peppol-applications-{DateTime.UtcNow:yyyyMMdd-HHmm}.pdf");
    }
}
