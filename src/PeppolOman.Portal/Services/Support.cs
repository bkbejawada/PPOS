using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Services;

/// <summary>BCrypt (work factor 12) password hashing, as required by the brief.</summary>
public class BCryptPasswordHasher : IPasswordHasher<ApplicationUser>
{
    public string HashPassword(ApplicationUser user, string password) => BCrypt.Net.BCrypt.EnhancedHashPassword(password, 12);

    public PasswordVerificationResult VerifyHashedPassword(ApplicationUser user, string hashedPassword, string providedPassword)
    {
        try
        {
            return BCrypt.Net.BCrypt.EnhancedVerify(providedPassword, hashedPassword)
                ? PasswordVerificationResult.Success : PasswordVerificationResult.Failed;
        }
        catch { return PasswordVerificationResult.Failed; }
    }
}

/// <summary>Self-hosted arithmetic CAPTCHA (no third-party dependency, works offline / in-country hosting).</summary>
public class CaptchaService
{
    private readonly IDataProtector _p;
    public CaptchaService(IDataProtectionProvider dp) { _p = dp.CreateProtector("captcha"); }

    public (string Question, string Token) Create()
    {
        var a = RandomNumberGenerator.GetInt32(2, 10);
        var b = RandomNumberGenerator.GetInt32(1, 10);
        var token = _p.Protect($"{a + b}|{DateTime.UtcNow.AddMinutes(10):O}");
        return ($"What is {a} + {b}?", token);
    }

    public bool Verify(string? token, string? answer)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrWhiteSpace(answer)) return false;
        try
        {
            var parts = _p.Unprotect(token).Split('|');
            return DateTime.Parse(parts[1]).ToUniversalTime() > DateTime.UtcNow && parts[0] == answer.Trim();
        }
        catch { return false; }
    }
}

public class LookupService
{
    private readonly AppDbContext _db;
    public LookupService(AppDbContext db) { _db = db; }

    public static readonly string[] Categories =
    {
        "CompanyType", "IndustrySector", "Governorate", "IdentifierScheme", "PeppolRole", "ErpSystem",
        "ReadinessStatus", "ProductionEnvironment", "OnboardingStage", "RiskLevel", "Country"
    };

    public async Task<List<string>> GetAsync(string category) =>
        await _db.Lookups.AsNoTracking().Where(x => x.Category == category && x.IsActive)
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Value).Select(x => x.Value).ToListAsync();
}

public static class Seeder
{
    public static async Task SeedAsync(IServiceProvider sp, IConfiguration cfg)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var r in Roles.All)
            if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole(r));

        async Task EnsureUser(string email, string password, string name, string role)
        {
            if (await users.FindByEmailAsync(email) != null) return;
            var u = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = name };
            var res = await users.CreateAsync(u, password);
            if (res.Succeeded) await users.AddToRoleAsync(u, role);
        }
        await EnsureUser(cfg["Seed:AdminEmail"] ?? "admin@peppol.om", cfg["Seed:AdminPassword"] ?? "Admin@12345!", "System Administrator", Roles.Admin);
        if (cfg.GetValue("Seed:DemoUsers", true))
            await EnsureUser("approver@peppol.om", cfg["Seed:DemoPassword"] ?? "Demo@12345!", "Aisha Al Balushi", Roles.Approver);

        if (!await db.Lookups.AnyAsync())
        {
            var data = new Dictionary<string, string[]>
            {
                ["CompanyType"] = new[] { "Limited Liability Company (LLC)", "Joint Stock Company (SAOC)", "Public Joint Stock Company (SAOG)", "Sole Proprietorship", "Partnership", "Branch of Foreign Company", "Government Entity", "Other" },
                ["IndustrySector"] = new[] { "Oil & Gas", "Construction", "Manufacturing", "Retail & Wholesale", "Logistics & Transport", "Banking & Finance", "Healthcare", "Information Technology", "Telecommunications", "Hospitality & Tourism", "Education", "Government", "Other" },
                ["Governorate"] = new[] { "Muscat", "Dhofar", "Musandam", "Al Buraimi", "Ad Dakhiliyah", "North Al Batinah", "South Al Batinah", "South Ash Sharqiyah", "North Ash Sharqiyah", "Ad Dhahirah", "Al Wusta" },
                ["IdentifierScheme"] = new[] { "0210", "0088", "9908", "Other" },
                ["PeppolRole"] = new[] { "Sender", "Receiver", "Sender & Receiver" },
                ["ErpSystem"] = new[] { "SAP", "Oracle", "Microsoft Dynamics 365", "NetSuite", "Odoo", "Sage", "In-House Application", "Other" },
                ["ReadinessStatus"] = new[] { "Not Started", "Planning Phase", "Requirements Gathering", "Solution Selection", "Development in Progress", "Integration Testing", "User Acceptance Testing (UAT)", "Ready for Pilot", "Pilot Completed", "Ready for Production", "Production Live" },
                ["ProductionEnvironment"] = new[] { "Yes", "No", "In Progress" },
                ["OnboardingStage"] = new[] { "Registration Received", "Initial Review", "Documentation Validation", "VAT Validation", "Technical Review", "Connectivity Testing", "Pilot Execution", "Pilot Completion", "Production Approval", "Go Live", "On Hold", "Rejected" },
                ["RiskLevel"] = new[] { "Low", "Medium", "High" },
                ["Country"] = new[] { "Oman", "United Arab Emirates", "Saudi Arabia", "Qatar", "Bahrain", "Kuwait", "India", "Other" }
            };
            foreach (var (cat, values) in data)
                for (var i = 0; i < values.Length; i++)
                    db.Lookups.Add(new LookupValue { Category = cat, Value = values[i], SortOrder = i });
        }

        if (!await db.DocumentRequirements.AnyAsync())
        {
            db.DocumentRequirements.AddRange(
                new DocumentRequirement { Code = "CR_CERT", Name = "Commercial Registration Certificate", AllowedExtensions = ".pdf,.jpg,.jpeg,.png", Rule = DocumentRequirementRule.Always, SortOrder = 1, Description = "Valid CR certificate issued by MOCIIP." },
                new DocumentRequirement { Code = "VAT_CERT", Name = "VAT Certificate", AllowedExtensions = ".pdf,.jpg,.jpeg,.png", Rule = DocumentRequirementRule.WhenVatRegistered, SortOrder = 2, Description = "VAT registration certificate from the Oman Tax Authority." },
                new DocumentRequirement { Code = "REG_FORM", Name = "Participant Registration Form", AllowedExtensions = ".pdf,.docx", Rule = DocumentRequirementRule.Always, SortOrder = 3, Description = "Signed and stamped participant registration form." },
                new DocumentRequirement { Code = "AUTH_LETTER", Name = "Letter of Authorisation", AllowedExtensions = ".pdf", Rule = DocumentRequirementRule.Optional, SortOrder = 4, Description = "Recommended: authorises the signatory or service partner to act for the company." },
                new DocumentRequirement { Code = "TRADE_LICENSE", Name = "Trade License", AllowedExtensions = ".pdf,.jpg,.jpeg,.png", Rule = DocumentRequirementRule.Optional, SortOrder = 5 },
                new DocumentRequirement { Code = "COMPANY_PROFILE", Name = "Company Profile", AllowedExtensions = ".pdf,.docx", Rule = DocumentRequirementRule.Optional, SortOrder = 6 },
                new DocumentRequirement { Code = "SUPPORTING", Name = "Additional Supporting Documents", AllowedExtensions = ".pdf,.jpg,.jpeg,.png,.docx,.xlsx", Rule = DocumentRequirementRule.Optional, AllowMultiple = true, SortOrder = 7 });
        }

        if (!await db.EmailTemplates.AnyAsync())
        {
            const string sig = "<p>Regards,<br/>Advintek Peppol Onboarding Team</p>";
            db.EmailTemplates.AddRange(
                new EmailTemplate { Key = EmailTemplateKeys.RegistrationVerification, Name = "Registration verification", Subject = "Verify your email for the Peppol Oman Onboarding Portal", Body = "<p>Dear {{FullName}},</p><p>Thank you for registering {{CompanyName}}. Please verify your email address to activate your account:</p><p>{{VerificationLink}}</p><p>This link expires in 24 hours.</p>" + sig },
                new EmailTemplate { Key = EmailTemplateKeys.PasswordReset, Name = "Password reset", Subject = "Reset your Peppol Oman portal password", Body = "<p>Dear {{FullName}},</p><p>We received a request to reset your password. Use the link below to choose a new one:</p><p>{{ResetLink}}</p><p>If you did not request this, you can ignore this email.</p>" + sig },
                new EmailTemplate { Key = EmailTemplateKeys.ApplicationSubmitted, Name = "Application submitted (participant)", Subject = "Application {{ApplicationNumber}} received - {{LegalEntityName}}", Body = "<p>Dear {{ParticipantName}},</p><p>Your Peppol onboarding application <b>{{ApplicationNumber}}</b> for {{LegalEntityName}} has been submitted and is pending approval.</p><p>Track it here: {{SystemLink}}</p>" + sig },
                new EmailTemplate { Key = EmailTemplateKeys.ApplicationSubmittedApprover, Name = "Application submitted (approvers)", Subject = "New application for review: {{ApplicationNumber}} - {{LegalEntityName}}", Body = "<p>A new Peppol onboarding application is waiting for review.</p><ul><li>Application: {{ApplicationNumber}}</li><li>Company: {{LegalEntityName}}</li><li>CR number: {{CrNumber}}</li><li>VAT number: {{VatNumber}}</li></ul><p>{{ReviewLink}}</p>" },
                new EmailTemplate { Key = EmailTemplateKeys.ClarificationRequested, Name = "Clarification requested", Subject = "Action required: clarification on {{ApplicationNumber}}", Body = "<p>Dear {{ParticipantName}},</p><p>The onboarding team needs more information on application <b>{{ApplicationNumber}}</b>:</p><blockquote>{{Comments}}</blockquote><p>Please update your application and resubmit: {{SystemLink}}</p>" + sig },
                new EmailTemplate { Key = EmailTemplateKeys.ApplicationApproved, Name = "Application approved", Subject = "Peppol Participant Approved - {{LegalEntityName}}", Body = "<p>Dear {{ParticipantName}},</p><p>Congratulations. Your Peppol participant application has been approved.</p><ul><li>Application Number: {{ApplicationNumber}}</li><li>Legal Entity Name: {{LegalEntityName}}</li><li>CR Number: {{CrNumber}}</li><li>VAT Number: {{VatNumber}}</li><li>Participant Identifier: {{ParticipantIdentifier}}</li><li>Approval Date: {{ApprovalDate}}</li></ul><p>{{SystemLink}}</p>" + sig },
                new EmailTemplate { Key = EmailTemplateKeys.ApplicationRejected, Name = "Application rejected", Subject = "Application {{ApplicationNumber}} was not approved", Body = "<p>Dear {{ParticipantName}},</p><p>We regret that application <b>{{ApplicationNumber}}</b> for {{LegalEntityName}} was not approved.</p><p><b>Reason:</b> {{Reason}}</p><p>You may submit a new application once the issue is resolved: {{SystemLink}}</p>" + sig });
        }

        async Task Default(string key, string value)
        {
            if (!await db.Settings.AnyAsync(s => s.Key == key)) db.Settings.Add(new SystemSetting { Key = key, Value = value });
        }
        await Default(SettingKeys.PortalName, "Peppol Oman Participant Onboarding Portal");
        await Default(SettingKeys.PortalBaseUrl, cfg["Portal:BaseUrl"] ?? "http://localhost:8080");
        await Default(SettingKeys.DemoMode, cfg["Portal:DemoMode"] ?? "true");
        await Default(BrandingService.Company, "Advintek");
        await Default(BrandingService.Product, "Peppol Participant Onboarding");
        await Default(BrandingService.Tagline, "OTA Approved Accredited Service Provider");
        await Default(BrandingService.Primary, "#185EA9");
        await Default(BrandingService.PrimaryDark, "#0F2A4A");
        await Default(BrandingService.Accent, "#9ECC46");
        await Default(BrandingService.Footer, "Advintek · Oman e-Invoicing and Peppol services");
        await Default(SettingKeys.SlaDays, "5");
        await Default(SettingKeys.StorageProvider, "Local");
        await Default(SettingKeys.StorageRootFolder, "Peppol Oman Participants");
        await Default(SettingKeys.StorageFolderPattern, "[Application Number]_[Legal Entity Name]");
        await Default(SettingKeys.SpLibrary, "Documents");
        await Default(SettingKeys.SmtpPort, "587");
        await Default(SettingKeys.SmtpUseSsl, "true");
        await Default(SettingKeys.EmailFrom, "no-reply@peppol.om");
        await Default(SettingKeys.EmailFromName, "Peppol Oman Onboarding");
        await Default("Validation.CrNumberPattern", @"^\d{5,10}$");
        await Default("Validation.VatNumberPattern", @"^OM\d{10}$");
        await Default("Validation.PhonePattern", @"^\+?[0-9 ]{8,16}$");

        await db.SaveChangesAsync();
    }
}

public class AppClaimsFactory : Microsoft.AspNetCore.Identity.UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>
{
    public AppClaimsFactory(UserManager<ApplicationUser> u, RoleManager<IdentityRole> r, Microsoft.Extensions.Options.IOptions<IdentityOptions> o) : base(u, r, o) { }
    protected override async Task<System.Security.Claims.ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var id = await base.GenerateClaimsAsync(user);
        id.AddClaim(new System.Security.Claims.Claim("full_name", user.FullName ?? user.Email ?? ""));
        if (user.OrganizationId.HasValue) id.AddClaim(new System.Security.Claims.Claim("org_id", user.OrganizationId.Value.ToString()));
        return id;
    }
}
