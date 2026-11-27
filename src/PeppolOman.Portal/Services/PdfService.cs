using ClosedXML.Excel;
using PeppolOman.Portal.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PeppolOman.Portal.Services;

/// <summary>PDF documents (onboarding package, report export) and Excel export.</summary>
public class PdfService
{

    public byte[] OnboardingPackage(OnboardingApplication a, string approvedBy, Brand brand)
    {
        var Brand = brand.Primary;
        var rows = new (string Section, (string, string?)[] Fields)[]
        {
            ("Legal entity", new (string, string?)[] {
                ("Legal entity name", a.LegalEntityName), ("CR number", a.CrNumber), ("CR expiry", a.CrExpiryDate?.ToString("dd MMM yyyy")),
                ("Company type", a.CompanyType), ("Industry sector", a.IndustrySector), ("Business activity", a.BusinessActivity),
                ("Address", $"{a.RegisteredAddress}, {a.City}, {a.Governorate} {a.PostalCode}, {a.Country}") }),
            ("VAT", new (string, string?)[] {
                ("VAT registered", a.VatRegistered == true ? "Yes" : "No"), ("VAT number", a.VatNumber),
                ("VAT group", a.VatGroupMember ? $"{a.VatGroupName} ({a.VatGroupNumber})" : "No") }),
            ("Peppol", new (string, string?)[] {
                ("Participant identifier", $"{a.ParticipantIdScheme}:{a.ParticipantIdentifier}"), ("Peppol role", a.PeppolRole),
                ("Access point provider", a.CurrentAccessPointProvider), ("SMP provider", a.CurrentSmpProvider),
                ("Document scope", string.Join(", ", a.DocumentScope)) }),
            ("Contacts", new (string, string?)[] {
                ("Primary contact", $"{a.PrimaryContactName}, {a.PrimaryContactDesignation}"), ("Email / mobile", $"{a.PrimaryContactEmail} / {a.PrimaryContactMobile}"),
                ("Technical contact", $"{a.TechnicalContactName} {a.TechnicalContactEmail}"), ("Service partner", a.PartnerCompanyName) }),
            ("Readiness", new (string, string?)[] {
                ("Readiness status", a.ReadinessStatus), ("ERP", $"{a.ErpSystemName} {a.ErpVersion}"),
                ("Target go-live", a.TargetGoLiveDate?.ToString("dd MMM yyyy")), ("Production environment", a.ProductionEnvironmentAvailable) })
        };

        return Document.Create(c => c.Page(p =>
        {
            p.Size(PageSizes.A4); p.Margin(36); p.DefaultTextStyle(t => t.FontSize(10));
            p.Header().Column(col =>
            {
                col.Item().Row(r => { r.RelativeItem().Text(brand.Product).FontSize(18).Bold().FontColor(Brand); r.AutoItem().AlignRight().Text(brand.Company).FontSize(14).Bold().FontColor(brand.Accent); });
                col.Item().Text($"Onboarding package · {a.ApplicationNumber}").FontSize(12);
                col.Item().PaddingTop(6).LineHorizontal(1).LineColor(Brand);
            });
            p.Content().PaddingTop(12).Column(col =>
            {
                col.Item().Background("#E8F1FB").Padding(10).Text(t =>
                {
                    t.Span("Status: ").Bold(); t.Span("APPROVED · Ready for provisioning");
                    t.Line($"Approved by {approvedBy} on {a.DecisionAt:dd MMM yyyy HH:mm} UTC");
                });
                foreach (var (section, fields) in rows)
                {
                    col.Item().PaddingTop(12).Text(section).FontSize(12).Bold().FontColor(Brand);
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.ConstantColumn(170); cd.RelativeColumn(); });
                        foreach (var (k, v) in fields)
                        {
                            t.Cell().BorderBottom(0.5f).BorderColor("#DDDDDD").Padding(4).Text(k).SemiBold();
                            t.Cell().BorderBottom(0.5f).BorderColor("#DDDDDD").Padding(4).Text(string.IsNullOrWhiteSpace(v) ? "-" : v);
                        }
                    });
                }
                col.Item().PaddingTop(12).Text("Documents on file").FontSize(12).Bold().FontColor(Brand);
                foreach (var d in a.Documents.Where(d => d.IsCurrent))
                    col.Item().Text($"• {d.DocumentType}: {d.FileName} (v{d.VersionNo}, SHA-256 {d.Sha256[..12]}…)");
                col.Item().PaddingTop(16).Text("Next steps: the participant identifier will be registered on the Peppol SMP/SML and published to the Peppol Directory by the onboarding operations team.").Italic();
            });
            p.Footer().AlignCenter().Text(t => { t.Span(brand.Footer + " · Generated "); t.Span(DateTime.UtcNow.ToString("dd MMM yyyy HH:mm 'UTC'")); t.Span(" · Page "); t.CurrentPageNumber(); });
        })).GeneratePdf();
    }

    public byte[] ReportPdf(string title, string filterSummary, string[] headers, IEnumerable<string?[]> data, Brand brand)
    {
        var Brand = brand.Primary;
        var rows = data.ToList();
        return Document.Create(c => c.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape()); p.Margin(24); p.DefaultTextStyle(t => t.FontSize(8));
            p.Header().Column(col =>
            {
                col.Item().Row(r => { r.RelativeItem().Text(title).FontSize(14).Bold().FontColor(Brand); r.AutoItem().Text(brand.Company).FontSize(12).Bold().FontColor(brand.Accent); });
                col.Item().Text($"{filterSummary} · {rows.Count} records · {DateTime.UtcNow:dd MMM yyyy HH:mm} UTC").FontSize(8).FontColor("#666666");
            });
            p.Content().PaddingTop(8).Table(t =>
            {
                t.ColumnsDefinition(cd => { foreach (var _ in headers) cd.RelativeColumn(); });
                t.Header(h => { foreach (var hd in headers) h.Cell().Background(Brand).Padding(3).Text(hd).FontColor(Colors.White).Bold(); });
                var i = 0;
                foreach (var r in rows)
                {
                    var bg = i++ % 2 == 0 ? "#FFFFFF" : "#F4F7FB";
                    foreach (var v in r) t.Cell().Background(bg).Padding(3).Text(v ?? "");
                }
            });
            p.Footer().AlignRight().Text(t => { t.Span(brand.Footer + " · Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages(); });
        })).GeneratePdf();
    }

    public byte[] ReportExcel(string sheet, string[] headers, IEnumerable<string?[]> data)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(sheet);
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        var r = 2;
        foreach (var row in data) { for (var c = 0; c < row.Length; c++) ws.Cell(r, c + 1).Value = row[c]; r++; }
        var range = ws.Range(1, 1, Math.Max(r - 1, 1), headers.Length);
        range.CreateTable();
        ws.Columns().AdjustToContents(1, 200, 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
