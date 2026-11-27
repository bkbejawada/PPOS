using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;
using PeppolOman.Portal.Services;

namespace PeppolOman.Portal.Pages.Files;

/// <summary>Authorised document download / inline preview. Files are never served from a public path.</summary>
public class GetModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly DocumentService _docs;
    private readonly AuditService _audit;
    public GetModel(AppDbContext db, DocumentService docs, AuditService audit) { _db = db; _docs = docs; _audit = audit; }

    public async Task<IActionResult> OnGetAsync(Guid id, bool inline = false)
    {
        var d = await _db.Documents.AsNoTracking().Include(x => x.Application).FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        var isStaff = User.IsInRole(Roles.Approver) || User.IsInRole(Roles.Admin);
        var orgId = User.FindFirstValue("org_id");
        if (!isStaff && d.Application!.OrganizationId.ToString() != orgId) return Forbid();

        var stream = await _docs.OpenAsync(d);
        if (!inline) await _audit.LogAsync("Document.Downloaded", "Application", d.Application!.ApplicationNumber, null, new { d.DocumentType, d.FileName });
        var previewable = d.ContentType is "application/pdf" or "image/png" or "image/jpeg";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; object-src 'self'; frame-ancestors 'self'";
        return inline && previewable ? File(stream, d.ContentType) : File(stream, "application/octet-stream", d.FileName);
    }
}
