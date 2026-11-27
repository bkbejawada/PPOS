using System.Text.RegularExpressions;

namespace PeppolOman.Portal.Services;

public record Brand(string Company, string Product, string Tagline, string Primary, string PrimaryDark, string Accent, string? LogoData, string Footer)
{
    public string Initials => string.Concat(Company.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    /// <summary>Inline CSS that re-themes the whole portal from admin settings.</summary>
    public string CssVariables => $":root{{--brand:{Primary};--brand-dark:{PrimaryDark};--accent:{Accent};--brand-soft:{Primary}17;--grad:linear-gradient(90deg,{Primary},{Accent});}}";
    public string LogoSrc => LogoData ?? "/img/advintek-logo.svg";
    public string FaviconSrc => LogoData ?? "/img/advintek-favicon.svg";
    /// <summary>Product name with its last word highlighted, e.g. "Peppol <span>Onboarding</span>".</summary>
    public (string Head, string Tail) ProductParts { get { var i = Product.LastIndexOf(' '); return i < 0 ? ("", Product) : (Product[..i] + " ", Product[(i + 1)..]); } }
}

/// <summary>White-label branding (company, logo, colours, tagline) configured in Admin › Settings › Branding.</summary>
public class BrandingService
{
    public const string Company = "Brand.CompanyName", Product = "Brand.ProductName", Tagline = "Brand.Tagline",
        Primary = "Brand.PrimaryColor", PrimaryDark = "Brand.PrimaryDarkColor", Accent = "Brand.AccentColor",
        Logo = "Brand.LogoData", Footer = "Brand.FooterText";

    private readonly SettingsService _settings;
    public BrandingService(SettingsService settings) { _settings = settings; }

    private static string Color(string? v, string fallback) => v != null && Regex.IsMatch(v, "^#[0-9A-Fa-f]{6}$") ? v : fallback;

    public async Task<Brand> GetAsync() => new(
        await _settings.GetAsync(Company, "Advintek")!,
        await _settings.GetAsync(Product, "Peppol Participant Onboarding")!,
        await _settings.GetAsync(Tagline, "OTA Approved Accredited Service Provider")!,
        Color(await _settings.GetAsync(Primary), "#185EA9"),
        Color(await _settings.GetAsync(PrimaryDark), "#0F2A4A"),
        Color(await _settings.GetAsync(Accent), "#9ECC46"),
        await _settings.GetAsync(Logo),
        await _settings.GetAsync(Footer, "Advintek · Oman e-Invoicing and Peppol services")!);
}
