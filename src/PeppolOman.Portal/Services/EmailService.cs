using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Services;

public static class EmailTemplateKeys
{
    public const string RegistrationVerification = "RegistrationVerification";
    public const string PasswordReset = "PasswordReset";
    public const string ApplicationSubmitted = "ApplicationSubmitted";
    public const string ApplicationSubmittedApprover = "ApplicationSubmittedApprover";
    public const string ClarificationRequested = "ClarificationRequested";
    public const string ApplicationApproved = "ApplicationApproved";
    public const string ApplicationRejected = "ApplicationRejected";
}

/// <summary>Renders admin-configurable templates and queues messages in an outbox (reliable, retryable).</summary>
public class EmailService
{
    private readonly AppDbContext _db;
    private readonly ILogger<EmailService> _log;
    public EmailService(AppDbContext db, ILogger<EmailService> log) { _db = db; _log = log; }

    public async Task QueueAsync(string templateKey, IEnumerable<string> to, IDictionary<string, string?> values)
    {
        var t = await _db.EmailTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Key == templateKey);
        if (t == null || !t.IsEnabled) { _log.LogInformation("Template {Key} disabled or missing", templateKey); return; }

        var recipients = to.Concat((t.AdditionalRecipients ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (recipients.Count == 0) return;

        _db.EmailMessages.Add(new EmailMessage
        {
            TemplateKey = templateKey,
            To = string.Join(";", recipients),
            Subject = Render(t.Subject, values, false),
            Body = Render(t.Body, values, true)
        });
        await _db.SaveChangesAsync();
    }

    public static string Render(string template, IDictionary<string, string?> values, bool html)
        => Regex.Replace(template, @"\{\{\s*(\w+)\s*\}\}", m =>
        {
            var v = values.TryGetValue(m.Groups[1].Value, out var s) ? s ?? "" : "";
            // Links are injected as raw HTML; everything else is encoded.
            return html && !m.Groups[1].Value.EndsWith("Link") ? WebUtility.HtmlEncode(v) : v;
        });
}

/// <summary>Background dispatcher. Sends via SMTP when configured; otherwise marks messages as "Logged" (visible in Admin > Email Outbox).</summary>
public class EmailDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<EmailDispatcher> _log;
    public EmailDispatcher(IServiceScopeFactory scopes, ILogger<EmailDispatcher> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await ProcessBatch(ct); }
            catch (Exception ex) { _log.LogError(ex, "Email dispatch failed"); }
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
        }
    }

    private async Task ProcessBatch(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var settings = scope.ServiceProvider.GetRequiredService<SettingsService>();
        var batch = await db.EmailMessages.Where(m => m.Status == "Queued" || (m.Status == "Failed" && m.Attempts < 5))
            .OrderBy(m => m.Id).Take(20).ToListAsync(ct);
        if (batch.Count == 0) return;

        var host = await settings.GetAsync(SettingKeys.SmtpHost);
        foreach (var m in batch)
        {
            m.Attempts++;
            if (string.IsNullOrWhiteSpace(host))
            {
                m.Status = "Logged"; m.SentAt = DateTime.UtcNow;
                continue;
            }
            try
            {
                using var client = new SmtpClient(host, await settings.GetIntAsync(SettingKeys.SmtpPort, 587))
                {
                    EnableSsl = await settings.GetBoolAsync(SettingKeys.SmtpUseSsl, true)
                };
                var user = await settings.GetAsync(SettingKeys.SmtpUser);
                if (!string.IsNullOrEmpty(user))
                    client.Credentials = new NetworkCredential(user, await settings.GetAsync(SettingKeys.SmtpPassword));
                var from = new MailAddress(await settings.GetAsync(SettingKeys.EmailFrom, "no-reply@peppol.om")!,
                    await settings.GetAsync(SettingKeys.EmailFromName, "Peppol Oman Onboarding"));
                using var msg = new MailMessage { From = from, Subject = m.Subject, Body = m.Body, IsBodyHtml = true };
                foreach (var r in m.To.Split(';', StringSplitOptions.RemoveEmptyEntries)) msg.To.Add(r);
                await client.SendMailAsync(msg, ct);
                m.Status = "Sent"; m.SentAt = DateTime.UtcNow; m.Error = null;
            }
            catch (Exception ex)
            {
                m.Status = "Failed"; m.Error = ex.Message;
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
