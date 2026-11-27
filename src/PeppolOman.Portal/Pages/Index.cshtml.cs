using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Pages;

public class IndexModel : PageModel
{
    public IActionResult OnGet()
    {
        if (User.IsInRole(Roles.Admin)) return Redirect("/Admin");
        if (User.IsInRole(Roles.Approver)) return Redirect("/Review");
        return Redirect("/Applications");
    }
}
