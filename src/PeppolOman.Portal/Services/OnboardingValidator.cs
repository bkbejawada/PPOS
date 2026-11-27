using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Services;

public static class WizardSteps
{
    public const int Company = 1, Vat = 2, Contacts = 3, Peppol = 4, Readiness = 5, Documents = 6, Review = 7;
    public static readonly (int No, string Title, string Hint)[] All =
    {
        (1, "Legal entity", "Company and registered address"),
        (2, "VAT", "VAT registration and group"),
        (3, "Contacts", "Service partner, primary and technical contacts"),
        (4, "Peppol & ERP", "Participant identifier, role, providers, ERP"),
        (5, "Readiness & scope", "E-invoicing readiness and document types"),
        (6, "Documents", "Upload supporting documents"),
        (7, "Review & submit", "Check everything and submit")
    };
}

public static class ScopeOptions
{
    public static readonly string[] Core = { "Invoice", "Credit Note", "Self-Billed Invoice", "Self-Billed Credit Note" };
    public static readonly string[] Future = { "Purchase Order", "Order Response", "Delivery Note", "Catalogue", "Application Response", "Other" };
}

public class ValidationResult
{
    public Dictionary<string, string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool IsValid => Errors.Count == 0;
    public void Add(string field, string message) { Errors.TryAdd(field, message); }
}

/// <summary>Implements the brief's conditional rules 1-9 plus recommended integrity checks.</summary>
public class OnboardingValidator
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    public OnboardingValidator(AppDbContext db, SettingsService settings) { _db = db; _settings = settings; }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(4)); // Oman time (GST+4)

    public async Task<ValidationResult> ValidateStepAsync(OnboardingApplication a, int step)
    {
        var r = new ValidationResult();
        var crPattern = await _settings.GetAsync("Validation.CrNumberPattern", @"^\d{5,10}$")!;
        var vatPattern = await _settings.GetAsync("Validation.VatNumberPattern", @"^OM\d{10}$")!;
        var phonePattern = await _settings.GetAsync("Validation.PhonePattern", @"^\+?[0-9 ]{8,16}$")!;

        void Req(string field, object? value, string label)
        {
            if (value == null || (value is string s && string.IsNullOrWhiteSpace(s))) r.Add(field, $"{label} is required.");
        }
        void Email(string field, string? v)
        {
            if (!string.IsNullOrWhiteSpace(v) && !Regex.IsMatch(v, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) r.Add(field, "Enter a valid email address.");
        }
        void Phone(string field, string? v)
        {
            if (!string.IsNullOrWhiteSpace(v) && !Regex.IsMatch(v, phonePattern)) r.Add(field, "Enter a valid phone number, for example +968 9123 4567.");
        }

        switch (step)
        {
            case WizardSteps.Company:
                Req(nameof(a.LegalEntityName), a.LegalEntityName, "Legal entity name");
                Req(nameof(a.CrNumber), a.CrNumber, "Commercial registration number");
                if (!string.IsNullOrWhiteSpace(a.CrNumber) && !Regex.IsMatch(a.CrNumber, crPattern))
                    r.Add(nameof(a.CrNumber), "Commercial registration number format is not valid.");
                Req(nameof(a.CrExpiryDate), a.CrExpiryDate, "CR expiry date");
                if (a.CrExpiryDate.HasValue && a.CrExpiryDate.Value < Today) // Rule 8
                    r.Add(nameof(a.CrExpiryDate), "CR expiry date cannot be in the past. Please renew your CR first.");
                else if (a.CrExpiryDate.HasValue && a.CrExpiryDate.Value < Today.AddDays(30))
                    r.Warnings.Add("Your commercial registration expires within 30 days.");
                Req(nameof(a.CompanyType), a.CompanyType, "Company type");
                Req(nameof(a.IndustrySector), a.IndustrySector, "Industry sector");
                Req(nameof(a.BusinessActivity), a.BusinessActivity, "Business activity");
                Req(nameof(a.RegisteredAddress), a.RegisteredAddress, "Registered address");
                Req(nameof(a.Governorate), a.Governorate, "Governorate");
                Req(nameof(a.City), a.City, "City");
                Req(nameof(a.Country), a.Country, "Country");
                if (a.NumberOfEmployees is < 0) r.Add(nameof(a.NumberOfEmployees), "Number of employees cannot be negative.");
                if (!string.IsNullOrWhiteSpace(a.Website) && !Uri.TryCreate(a.Website.StartsWith("http") ? a.Website : "https://" + a.Website, UriKind.Absolute, out _))
                    r.Add(nameof(a.Website), "Enter a valid website address.");
                if (!string.IsNullOrWhiteSpace(a.PostalCode) && !Regex.IsMatch(a.PostalCode, @"^\d{3}$"))
                    r.Add(nameof(a.PostalCode), "Oman postal codes have 3 digits.");
                break;

            case WizardSteps.Vat:
                if (a.VatRegistered == null) r.Add(nameof(a.VatRegistered), "Tell us whether the company is VAT registered.");
                if (a.VatRegistered == true) // Rule 1
                {
                    Req(nameof(a.VatNumber), a.VatNumber, "VAT number");
                    if (!string.IsNullOrWhiteSpace(a.VatNumber) && !Regex.IsMatch(a.VatNumber, vatPattern))
                        r.Add(nameof(a.VatNumber), "Oman VAT numbers start with OM followed by 10 digits.");
                }
                if (a.VatGroupMember) // Rule 2
                {
                    Req(nameof(a.VatGroupNumber), a.VatGroupNumber, "VAT group number");
                    Req(nameof(a.VatGroupName), a.VatGroupName, "VAT group name");
                    if (a.VatRegistered != true) r.Add(nameof(a.VatGroupMember), "Only VAT registered companies can be VAT group members.");
                }
                break;

            case WizardSteps.Contacts:
                Email(nameof(a.PartnerEmail), a.PartnerEmail);
                Phone(nameof(a.PartnerPhone), a.PartnerPhone);
                Req(nameof(a.PrimaryContactName), a.PrimaryContactName, "Full name");
                Req(nameof(a.PrimaryContactDesignation), a.PrimaryContactDesignation, "Designation");
                Req(nameof(a.PrimaryContactEmail), a.PrimaryContactEmail, "Email address");
                Email(nameof(a.PrimaryContactEmail), a.PrimaryContactEmail);
                Req(nameof(a.PrimaryContactMobile), a.PrimaryContactMobile, "Mobile number");
                Phone(nameof(a.PrimaryContactMobile), a.PrimaryContactMobile);
                Phone(nameof(a.PrimaryContactPhone), a.PrimaryContactPhone);
                Email(nameof(a.TechnicalContactEmail), a.TechnicalContactEmail);
                Phone(nameof(a.TechnicalContactMobile), a.TechnicalContactMobile);
                break;

            case WizardSteps.Peppol:
                Req(nameof(a.ParticipantIdScheme), a.ParticipantIdScheme, "Identifier scheme");
                Req(nameof(a.ParticipantIdentifier), a.ParticipantIdentifier, "Participant identifier");
                Req(nameof(a.PeppolRole), a.PeppolRole, "Peppol role");
                if (!string.IsNullOrWhiteSpace(a.ParticipantIdentifier))
                {
                    var err = ValidateIdentifier(a.ParticipantIdScheme, a.ParticipantIdentifier.Trim());
                    if (err != null) r.Add(nameof(a.ParticipantIdentifier), err);
                    else
                    {
                        var dup = await _db.Applications.AsNoTracking().AnyAsync(x => x.Id != a.Id
                            && x.ParticipantIdScheme == a.ParticipantIdScheme && x.ParticipantIdentifier == a.ParticipantIdentifier
                            && x.Status != ApplicationStatus.Rejected && x.Status != ApplicationStatus.Draft);
                        if (dup) r.Add(nameof(a.ParticipantIdentifier), "This participant identifier is already registered in another application.");
                    }
                }
                break;

            case WizardSteps.Readiness:
                Req(nameof(a.ReadinessStatus), a.ReadinessStatus, "Readiness status");
                if (a.ReadyForProductionOnboarding) // Rule 3
                {
                    Req(nameof(a.TargetGoLiveDate), a.TargetGoLiveDate, "Target go-live date");
                    Req(nameof(a.ProductionEnvironmentAvailable), a.ProductionEnvironmentAvailable, "Production environment availability");
                }
                if (a.TargetGoLiveDate.HasValue && a.TargetGoLiveDate.Value < Today) // Rule 9
                    r.Add(nameof(a.TargetGoLiveDate), "Target go-live date cannot be earlier than today.");
                if (a.ReadinessStatus == "Production Live" && a.ProductionEnvironmentAvailable != "Yes") // Rule 4
                    r.Add(nameof(a.ProductionEnvironmentAvailable), "When readiness is Production Live, production environment must be Yes.");
                if (a.DocumentScope.Count == 0) // Rule 6 (scope)
                    r.Add(nameof(a.DocumentScope), "Select at least one document type.");
                if (a.DocumentScope.Contains("Other")) // Rule 5
                    Req(nameof(a.OtherDocumentTypeDescription), a.OtherDocumentTypeDescription, "Other document type description");
                break;

            case WizardSteps.Documents:
                foreach (var req in await RequiredDocumentsAsync(a)) // Rule 1 (VAT cert), Rule 7
                    if (!a.Documents.Any(d => d.IsCurrent && d.DocumentType == req.Code))
                        r.Add("doc_" + req.Code, $"{req.Name} is required.");
                break;

            case WizardSteps.Review:
                if (!a.DeclarationAccepted) r.Add(nameof(a.DeclarationAccepted), "Please confirm the declaration.");
                Req(nameof(a.AuthorisedSignatoryName), a.AuthorisedSignatoryName, "Authorised signatory name");
                Req(nameof(a.AuthorisedSignatoryDesignation), a.AuthorisedSignatoryDesignation, "Authorised signatory designation");
                break;
        }
        return r;
    }

    /// <summary>Full submission check (Rule 6): every step plus verified email.</summary>
    public async Task<(ValidationResult Result, Dictionary<int, bool> StepStatus)> ValidateForSubmitAsync(OnboardingApplication a, bool emailVerified)
    {
        var all = new ValidationResult();
        var status = new Dictionary<int, bool>();
        foreach (var (no, _, _) in WizardSteps.All)
        {
            var r = await ValidateStepAsync(a, no);
            status[no] = r.IsValid;
            foreach (var e in r.Errors) all.Add(e.Key, e.Value);
            all.Warnings.AddRange(r.Warnings);
        }
        if (!emailVerified) all.Add("Email", "Your email address must be verified before submitting.");
        return (all, status);
    }

    public async Task<Dictionary<int, bool>> StepCompletionAsync(OnboardingApplication a)
    {
        var d = new Dictionary<int, bool>();
        foreach (var (no, _, _) in WizardSteps.All) d[no] = (await ValidateStepAsync(a, no)).IsValid;
        return d;
    }

    public async Task<List<DocumentRequirement>> RequiredDocumentsAsync(OnboardingApplication a)
    {
        var reqs = await _db.DocumentRequirements.AsNoTracking().Where(x => x.IsActive).ToListAsync();
        return reqs.Where(x => x.Rule == DocumentRequirementRule.Always
                               || (x.Rule == DocumentRequirementRule.WhenVatRegistered && a.VatRegistered == true)).ToList();
    }

    public static string? ValidateIdentifier(string? scheme, string id)
    {
        switch (scheme)
        {
            case "0088": // GS1 GLN: 13 digits with mod-10 check digit
                if (!Regex.IsMatch(id, @"^\d{13}$")) return "A GLN (0088) has exactly 13 digits.";
                var sum = 0;
                for (var i = 0; i < 12; i++) sum += (id[i] - '0') * (i % 2 == 0 ? 1 : 3);
                return (10 - sum % 10) % 10 == id[12] - '0' ? null : "The GLN check digit is not valid.";
            case "9908": // Norwegian organisation number: 9 digits, mod-11
                if (!Regex.IsMatch(id, @"^\d{9}$")) return "A 9908 identifier has exactly 9 digits.";
                int[] w = { 3, 2, 7, 6, 5, 4, 3, 2 };
                var s = 0; for (var i = 0; i < 8; i++) s += (id[i] - '0') * w[i];
                var c = 11 - s % 11; if (c == 11) c = 0;
                return c != 10 && c == id[8] - '0' ? null : "The 9908 check digit is not valid.";
            case "0210": // Italian Codice Fiscale: 16 alphanumeric or 11 digits
                return Regex.IsMatch(id, @"^([A-Za-z0-9]{16}|\d{11})$") ? null : "A 0210 identifier has 16 characters or 11 digits.";
            default:
                return Regex.IsMatch(id, @"^[A-Za-z0-9\-\._]{2,50}$") ? null : "Use letters, digits, '-', '.' or '_' only (2 to 50 characters).";
        }
    }
}
