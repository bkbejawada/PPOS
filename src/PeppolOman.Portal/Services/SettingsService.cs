using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Services;

public static class SettingKeys
{
    public const string PortalName = "Portal.Name";
    public const string PortalBaseUrl = "Portal.BaseUrl";
    public const string DemoMode = "Portal.DemoMode";
    public const string SlaDays = "Workflow.SlaDays";
    public const string ApproverNotificationList = "Workflow.ApproverNotificationList";

    public const string StorageProvider = "Storage.Provider"; // Local | SharePoint
    public const string LocalRoot = "Storage.Local.Root";
    public const string SpTenantId = "Storage.SharePoint.TenantId";
    public const string SpClientId = "Storage.SharePoint.ClientId";
    public const string SpClientSecret = "Storage.SharePoint.ClientSecret";
    public const string SpSiteUrl = "Storage.SharePoint.SiteUrl";
    public const string SpLibrary = "Storage.SharePoint.Library";
    public const string StorageRootFolder = "Storage.RootFolder";
    public const string StorageFolderPattern = "Storage.FolderPattern";

    public const string SmtpHost = "Email.Smtp.Host";
    public const string SmtpPort = "Email.Smtp.Port";
    public const string SmtpUser = "Email.Smtp.User";
    public const string SmtpPassword = "Email.Smtp.Password";
    public const string SmtpUseSsl = "Email.Smtp.UseSsl";
    public const string EmailFrom = "Email.From";
    public const string EmailFromName = "Email.FromName";

    public const string ClamAvHost = "Security.ClamAv.Host";
    public const string ClamAvPort = "Security.ClamAv.Port";

    public static readonly HashSet<string> Secrets = new() { SpClientSecret, SmtpPassword };
}

public class SettingsService
{
    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly IDataProtector _protector;
    private const string CacheKey = "settings:all";

    public SettingsService(AppDbContext db, IMemoryCache cache, IDataProtectionProvider dp)
    {
        _db = db; _cache = cache; _protector = dp.CreateProtector("settings.secrets");
    }

    private async Task<Dictionary<string, SystemSetting>> AllAsync()
    {
        return (await _cache.GetOrCreateAsync(CacheKey, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            return await _db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key);
        }))!;
    }

    public async Task<string?> GetAsync(string key, string? fallback = null)
    {
        var all = await AllAsync();
        if (!all.TryGetValue(key, out var s) || string.IsNullOrEmpty(s.Value)) return fallback;
        if (!s.IsSecret) return s.Value;
        try { return _protector.Unprotect(s.Value); } catch { return fallback; }
    }

    public async Task<bool> GetBoolAsync(string key, bool fallback = false)
        => bool.TryParse(await GetAsync(key), out var v) ? v : fallback;

    public async Task<int> GetIntAsync(string key, int fallback)
        => int.TryParse(await GetAsync(key), out var v) ? v : fallback;

    public async Task SetAsync(string key, string? value)
    {
        var secret = SettingKeys.Secrets.Contains(key);
        var s = await _db.Settings.FindAsync(key);
        if (s == null) { s = new SystemSetting { Key = key }; _db.Settings.Add(s); }
        s.IsSecret = secret;
        s.Value = secret && !string.IsNullOrEmpty(value) ? _protector.Protect(value) : value;
        await _db.SaveChangesAsync();
        _cache.Remove(CacheKey);
    }

    public async Task<bool> HasValueAsync(string key) => !string.IsNullOrEmpty(await GetAsync(key));
}
