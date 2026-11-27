using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;
using PeppolOman.Portal.Services;

namespace PeppolOman.Portal.Pages.Account;

public static class AccountLinks
{
    public static async Task SendVerificationAsync(UserManager<ApplicationUser> users, EmailService email, SettingsService settings,
        ApplicationUser user, PageModel page)
    {
        var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await users.GenerateEmailConfirmationTokenAsync(user)));
        var link = page.Url.Page("/Account/ConfirmEmail", null, new { userId = user.Id, code = token }, page.Request.Scheme)!;
        await email.QueueAsync(EmailTemplateKeys.RegistrationVerification, new[] { user.Email! }, new Dictionary<string, string?>
        {
            ["FullName"] = user.FullName, ["CompanyName"] = user.Organization?.Name, ["VerificationLink"] = $"<a href=\"{link}\">Verify my email</a>"
        });
        if (await settings.GetBoolAsync(SettingKeys.DemoMode)) page.TempData["DemoLink"] = link;
    }
}

[EnableRateLimiting("auth")]
public class RegisterModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly CaptchaService _captcha;
    private readonly EmailService _email;
    private readonly SettingsService _settings;
    private readonly AuditService _audit;

    public RegisterModel(UserManager<ApplicationUser> users, AppDbContext db, CaptchaService captcha, EmailService email, SettingsService settings, AuditService audit)
    { _users = users; _db = db; _captcha = captcha; _email = email; _settings = settings; _audit = audit; }

    public class InputModel
    {
        [Required, StringLength(250), Display(Name = "Company name")] public string CompanyName { get; set; } = "";
        [Required, RegularExpression(@"^\d{5,10}$", ErrorMessage = "Enter a valid CR number (5 to 10 digits)."), Display(Name = "Commercial registration number")] public string CrNumber { get; set; } = "";
        [Required, StringLength(200), Display(Name = "Contact person name")] public string ContactName { get; set; } = "";
        [Required, EmailAddress, Display(Name = "Email address")] public string Email { get; set; } = "";
        [Required, RegularExpression(@"^\+?[0-9 ]{8,16}$", ErrorMessage = "Enter a valid mobile number, for example +968 9123 4567."), Display(Name = "Mobile number")] public string Mobile { get; set; } = "";
        [Required, StringLength(100, MinimumLength = 10), DataType(DataType.Password)] public string Password { get; set; } = "";
        [Required, DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Passwords do not match."), Display(Name = "Confirm password")] public string ConfirmPassword { get; set; } = "";
        [Range(typeof(bool), "true", "true", ErrorMessage = "Please accept the terms of use.")] public bool AcceptTerms { get; set; }
        public string? CaptchaToken { get; set; }
        [Required(ErrorMessage = "Please answer the security question."), Display(Name = "Security check")] public string? CaptchaAnswer { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();
    public string CaptchaQuestion { get; set; } = "";

    public void OnGet() => NewCaptcha();

    private void NewCaptcha()
    {
        var (q, t) = _captcha.Create();
        CaptchaQuestion = q; Input.CaptchaToken = t; Input.CaptchaAnswer = null;
        ModelState.Remove("Input.CaptchaToken"); ModelState.Remove("Input.CaptchaAnswer");
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (ModelState.IsValid && !_captcha.Verify(Input.CaptchaToken, Input.CaptchaAnswer))
            ModelState.AddModelError("Input.CaptchaAnswer", "The answer to the security question is not correct.");
        if (ModelState.IsValid && await _db.Organizations.AnyAsync(o => o.CrNumber == Input.CrNumber))
            ModelState.AddModelError("Input.CrNumber", "An organisation with this CR number is already registered. Ask your company's portal user or the onboarding team to add you.");
        if (!ModelState.IsValid) { NewCaptcha(); return Page(); }

        var org = new Organization { Name = Input.CompanyName.Trim(), CrNumber = Input.CrNumber.Trim() };
        var user = new ApplicationUser
        {
            UserName = Input.Email.Trim(), Email = Input.Email.Trim(), FullName = Input.ContactName.Trim(),
            PhoneNumber = Input.Mobile.Trim(), Organization = org
        };
        var res = await _users.CreateAsync(user, Input.Password);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors)
                ModelState.AddModelError(e.Code.Contains("Password") ? "Input.Password" : e.Code.Contains("Email") || e.Code.Contains("UserName") ? "Input.Email" : "", e.Description);
            NewCaptcha();
            return Page();
        }
        await _users.AddToRoleAsync(user, Roles.Participant);
        await _audit.LogAsync("User.Registered", "User", user.Id, null, new { user.Email, Company = org.Name, org.CrNumber }, user.Id, user.Email);
        await AccountLinks.SendVerificationAsync(_users, _email, _settings, user, this);
        return RedirectToPage("RegisterConfirmation", new { email = user.Email });
    }
}

public class RegisterConfirmationModel : PageModel
{
    public string? Email { get; set; }
    public void OnGet(string? email) => Email = email;
}

public class ConfirmEmailModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AuditService _audit;
    public ConfirmEmailModel(UserManager<ApplicationUser> users, AuditService audit) { _users = users; _audit = audit; }
    public bool Success { get; set; }

    public async Task OnGetAsync(string? userId, string? code)
    {
        if (userId == null || code == null) return;
        var user = await _users.FindByIdAsync(userId);
        if (user == null) return;
        try
        {
            var res = await _users.ConfirmEmailAsync(user, Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code)));
            Success = res.Succeeded;
            if (Success) await _audit.LogAsync("User.EmailVerified", "User", user.Id, null, null, user.Id, user.Email);
        }
        catch (FormatException) { }
    }
}

[EnableRateLimiting("auth")]
public class ResendVerificationModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly EmailService _email;
    private readonly SettingsService _settings;
    public ResendVerificationModel(UserManager<ApplicationUser> users, EmailService email, SettingsService settings) { _users = users; _email = email; _settings = settings; }
    [BindProperty, Required, EmailAddress] public string Email { get; set; } = "";
    public void OnGet(string? email) => Email = email ?? "";

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = await _users.Users.Include(u => u.Organization).FirstOrDefaultAsync(u => u.NormalizedEmail == Email.ToUpperInvariant());
        if (user != null && !user.EmailConfirmed) await AccountLinks.SendVerificationAsync(_users, _email, _settings, user, this);
        return RedirectToPage("RegisterConfirmation", new { email = Email });
    }
}

[EnableRateLimiting("auth")]
public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly UserManager<ApplicationUser> _users;
    private readonly AuditService _audit;
    private readonly CaptchaService _captcha;
    private readonly AppDbContext _db;

    public LoginModel(SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users, AuditService audit, CaptchaService captcha, AppDbContext db)
    { _signIn = signIn; _users = users; _audit = audit; _captcha = captcha; _db = db; }

    public class InputModel
    {
        [Required, EmailAddress] public string Email { get; set; } = "";
        [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
        public bool RememberMe { get; set; }
        public string? CaptchaToken { get; set; }
        public string? CaptchaAnswer { get; set; }
    }

    [BindProperty] public InputModel Input { get; set; } = new();
    public string? ReturnUrl { get; set; }
    public string? CaptchaQuestion { get; set; }
    public bool ShowUnverified { get; set; }

    public async Task<IActionResult> OnGetAsync(string? returnUrl)
    {
        if (User.Identity?.IsAuthenticated == true) return LocalRedirect("/");
        ReturnUrl = returnUrl;
        await _signIn.SignOutAsync();
        return Page();
    }

    private async Task<bool> NeedsCaptcha(ApplicationUser? user) => user != null && await _users.GetAccessFailedCountAsync(user) >= 2;

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        ReturnUrl = returnUrl;
        if (!ModelState.IsValid) return Page();
        var user = await _users.FindByEmailAsync(Input.Email.Trim());

        // After repeated failures a CAPTCHA is required (bot / credential-stuffing protection).
        if (await NeedsCaptcha(user) && !_captcha.Verify(Input.CaptchaToken, Input.CaptchaAnswer))
        {
            if (!string.IsNullOrEmpty(Input.CaptchaToken)) ModelState.AddModelError("", "Please answer the security question correctly.");
            return WithCaptcha();
        }

        if (user != null && !user.IsActive)
        {
            ModelState.AddModelError("", "Your account has been deactivated. Please contact the onboarding team.");
            return Page();
        }

        var result = await _signIn.PasswordSignInAsync(Input.Email.Trim(), Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            user!.LastLoginAt = DateTime.UtcNow;
            await _users.UpdateAsync(user);
            await _audit.LogAsync("User.Login", "User", user.Id, null, null, user.Id, user.Email);
            return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/");
        }
        if (result.IsLockedOut)
        {
            await _audit.LogAsync("User.LockedOut", "User", user?.Id, null, null, user?.Id, Input.Email);
            ModelState.AddModelError("", "Your account is locked after too many failed attempts. Try again in 15 minutes or reset your password.");
            return Page();
        }
        if (result.IsNotAllowed && user != null && !user.EmailConfirmed)
        {
            ShowUnverified = true;
            ModelState.AddModelError("", "Please verify your email address before signing in.");
            return Page();
        }
        await _audit.LogAsync("User.LoginFailed", "User", user?.Id, null, null, user?.Id, Input.Email);
        ModelState.AddModelError("", "Invalid email or password.");
        return await NeedsCaptcha(user) ? WithCaptcha() : Page();
    }

    private IActionResult WithCaptcha()
    {
        var (q, t) = _captcha.Create();
        CaptchaQuestion = q; Input.CaptchaToken = t; Input.CaptchaAnswer = null;
        ModelState.Remove("Input.CaptchaToken"); ModelState.Remove("Input.CaptchaAnswer");
        return Page();
    }
}

public class LogoutModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly AuditService _audit;
    public LogoutModel(SignInManager<ApplicationUser> signIn, AuditService audit) { _signIn = signIn; _audit = audit; }
    public IActionResult OnGet() => RedirectToPage("Login");
    public async Task<IActionResult> OnPostAsync()
    {
        if (User.Identity?.IsAuthenticated == true) await _audit.LogAsync("User.Logout");
        await _signIn.SignOutAsync();
        TempData["Success"] = "You have signed out.";
        return RedirectToPage("Login");
    }
}

[EnableRateLimiting("auth")]
public class ForgotPasswordModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly EmailService _email;
    private readonly SettingsService _settings;
    private readonly AuditService _audit;
    private readonly CaptchaService _captcha;
    public ForgotPasswordModel(UserManager<ApplicationUser> users, EmailService email, SettingsService settings, AuditService audit, CaptchaService captcha)
    { _users = users; _email = email; _settings = settings; _audit = audit; _captcha = captcha; }

    [BindProperty, Required, EmailAddress] public string Email { get; set; } = "";
    [BindProperty] public string? CaptchaToken { get; set; }
    [BindProperty, Required(ErrorMessage = "Please answer the security question.")] public string? CaptchaAnswer { get; set; }
    public string CaptchaQuestion { get; set; } = "";
    public bool Sent { get; set; }

    public void OnGet() => NewCaptcha();
    private void NewCaptcha() { var (q, t) = _captcha.Create(); CaptchaQuestion = q; CaptchaToken = t; CaptchaAnswer = null; ModelState.Remove(nameof(CaptchaToken)); ModelState.Remove(nameof(CaptchaAnswer)); }

    public async Task<IActionResult> OnPostAsync()
    {
        if (ModelState.IsValid && !_captcha.Verify(CaptchaToken, CaptchaAnswer)) ModelState.AddModelError(nameof(CaptchaAnswer), "The answer is not correct.");
        if (!ModelState.IsValid) { NewCaptcha(); return Page(); }
        var user = await _users.FindByEmailAsync(Email.Trim());
        if (user != null && user.EmailConfirmed && user.IsActive)
        {
            var token = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await _users.GeneratePasswordResetTokenAsync(user)));
            var link = Url.Page("/Account/ResetPassword", null, new { email = user.Email, code = token }, Request.Scheme)!;
            await _email.QueueAsync(EmailTemplateKeys.PasswordReset, new[] { user.Email! }, new Dictionary<string, string?>
            { ["FullName"] = user.FullName, ["ResetLink"] = $"<a href=\"{link}\">Reset my password</a>" });
            await _audit.LogAsync("User.PasswordResetRequested", "User", user.Id, null, null, user.Id, user.Email);
            if (await _settings.GetBoolAsync(SettingKeys.DemoMode)) TempData["DemoLink"] = link;
        }
        Sent = true; // Same response whether or not the account exists (prevents account enumeration).
        return Page();
    }
}

[EnableRateLimiting("auth")]
public class ResetPasswordModel : PageModel
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AuditService _audit;
    public ResetPasswordModel(UserManager<ApplicationUser> users, AuditService audit) { _users = users; _audit = audit; }

    [BindProperty, Required, EmailAddress] public string Email { get; set; } = "";
    [BindProperty] public string Code { get; set; } = "";
    [BindProperty, Required, StringLength(100, MinimumLength = 10), DataType(DataType.Password)] public string Password { get; set; } = "";
    [BindProperty, Required, Compare(nameof(Password), ErrorMessage = "Passwords do not match."), DataType(DataType.Password)] public string ConfirmPassword { get; set; } = "";

    public IActionResult OnGet(string? email, string? code)
    {
        if (code == null) return RedirectToPage("ForgotPassword");
        Email = email ?? ""; Code = code;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = await _users.FindByEmailAsync(Email.Trim());
        if (user == null) { TempData["Success"] = "Your password has been reset. Please sign in."; return RedirectToPage("Login"); }
        string token;
        try { token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(Code)); }
        catch (FormatException) { ModelState.AddModelError("", "The reset link is not valid."); return Page(); }
        var res = await _users.ResetPasswordAsync(user, token, Password);
        if (!res.Succeeded)
        {
            foreach (var e in res.Errors) ModelState.AddModelError("", e.Code == "InvalidToken" ? "This reset link is invalid or has expired. Please request a new one." : e.Description);
            return Page();
        }
        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await _audit.LogAsync("User.PasswordReset", "User", user.Id, null, null, user.Id, user.Email);
        TempData["Success"] = "Your password has been reset. Please sign in.";
        return RedirectToPage("Login");
    }
}

public class AccessDeniedModel : PageModel { public void OnGet() { } }
