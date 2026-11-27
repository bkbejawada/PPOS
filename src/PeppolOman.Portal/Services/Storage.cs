using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace PeppolOman.Portal.Services;

public record StoredFolder(string Path, string? Id);
public record StoredFile(string Key, string? Url);

public interface IDocumentStorage
{
    string Name { get; }
    Task<StoredFolder> EnsureFolderAsync(string folderName, CancellationToken ct = default);
    Task<StoredFile> SaveAsync(StoredFolder folder, string fileName, Stream content, string contentType, CancellationToken ct = default);
    Task<Stream> OpenAsync(string key, CancellationToken ct = default);
    Task SetMetadataAsync(string key, IDictionary<string, object?> metadata, CancellationToken ct = default);
    Task<long> UsedBytesAsync(CancellationToken ct = default);
}

/// <summary>Resolves the provider configured by the administrator at runtime.</summary>
public class StorageResolver
{
    private readonly SettingsService _settings;
    private readonly IServiceProvider _sp;
    public StorageResolver(SettingsService settings, IServiceProvider sp) { _settings = settings; _sp = sp; }

    public async Task<IDocumentStorage> CurrentAsync()
        => (await _settings.GetAsync(SettingKeys.StorageProvider, "Local")) == "SharePoint"
            ? _sp.GetRequiredService<SharePointStorage>()
            : _sp.GetRequiredService<LocalStorage>();

    public IDocumentStorage ForProvider(string provider)
        => provider == "SharePoint" ? _sp.GetRequiredService<SharePointStorage>() : _sp.GetRequiredService<LocalStorage>();

    public static string SafeName(string s)
    {
        var cleaned = Regex.Replace(s, @"[\\/:*?""<>|#%~&{}]+", " ").Trim();
        cleaned = Regex.Replace(cleaned, @"\s+", " ").TrimEnd('.');
        return cleaned.Length > 120 ? cleaned[..120] : cleaned;
    }
}

public class LocalStorage : IDocumentStorage
{
    private readonly SettingsService _settings;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _cfg;
    public LocalStorage(SettingsService settings, IWebHostEnvironment env, IConfiguration cfg) { _settings = settings; _env = env; _cfg = cfg; }
    public string Name => "Local";

    private async Task<string> RootAsync()
    {
        var root = await _settings.GetAsync(SettingKeys.LocalRoot) ?? _cfg["Storage:Local:Root"] ?? Path.Combine(_env.ContentRootPath, "App_Data", "documents");
        var folder = await _settings.GetAsync(SettingKeys.StorageRootFolder, "Peppol Oman Participants")!;
        var full = Path.Combine(root, StorageResolver.SafeName(folder));
        Directory.CreateDirectory(full);
        return full;
    }

    public async Task<StoredFolder> EnsureFolderAsync(string folderName, CancellationToken ct = default)
    {
        var root = await RootAsync();
        var path = Path.Combine(root, StorageResolver.SafeName(folderName));
        Directory.CreateDirectory(path);
        return new StoredFolder(Path.GetRelativePath(root, path), null);
    }

    public async Task<StoredFile> SaveAsync(StoredFolder folder, string fileName, Stream content, string contentType, CancellationToken ct = default)
    {
        var root = await RootAsync();
        var dir = Path.Combine(root, folder.Path);
        Directory.CreateDirectory(dir);
        var name = UniqueName(dir, StorageResolver.SafeName(fileName));
        await using (var fs = File.Create(Path.Combine(dir, name))) await content.CopyToAsync(fs, ct);
        return new StoredFile(Path.Combine(folder.Path, name), null);
    }

    public async Task<Stream> OpenAsync(string key, CancellationToken ct = default)
    {
        var root = await RootAsync();
        var full = Path.GetFullPath(Path.Combine(root, key));
        if (!full.StartsWith(Path.GetFullPath(root))) throw new UnauthorizedAccessException();
        return File.OpenRead(full);
    }

    public async Task SetMetadataAsync(string key, IDictionary<string, object?> metadata, CancellationToken ct = default)
    {
        var root = await RootAsync();
        var full = Path.Combine(root, key) + ".metadata.json";
        await File.WriteAllTextAsync(full, JsonSerializer.Serialize(metadata), ct);
    }

    public async Task<long> UsedBytesAsync(CancellationToken ct = default)
    {
        var root = await RootAsync();
        return new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
    }

    private static string UniqueName(string dir, string name)
    {
        var candidate = name; var i = 1;
        while (File.Exists(Path.Combine(dir, candidate)))
            candidate = $"{Path.GetFileNameWithoutExtension(name)} (v{++i}){Path.GetExtension(name)}";
        return candidate;
    }
}

/// <summary>
/// SharePoint Online / OneDrive storage through Microsoft Graph using app-only (client credentials) auth.
/// Requires an app registration with Sites.Selected (recommended) or Sites.ReadWrite.All application permission.
/// Note: this is the storage back end only; portal users still sign in with native accounts (no Entra ID login).
/// </summary>
public class SharePointStorage : IDocumentStorage
{
    private readonly SettingsService _settings;
    private readonly IHttpClientFactory _http;
    private readonly IMemoryCache _cache;
    private readonly ILogger<SharePointStorage> _log;
    private const string Graph = "https://graph.microsoft.com/v1.0";

    public SharePointStorage(SettingsService settings, IHttpClientFactory http, IMemoryCache cache, ILogger<SharePointStorage> log)
    { _settings = settings; _http = http; _cache = cache; _log = log; }

    public string Name => "SharePoint";

    private async Task<HttpClient> ClientAsync(CancellationToken ct)
    {
        var tenant = await _settings.GetAsync(SettingKeys.SpTenantId) ?? throw new InvalidOperationException("SharePoint tenant not configured");
        var clientId = await _settings.GetAsync(SettingKeys.SpClientId) ?? throw new InvalidOperationException("SharePoint client id not configured");
        var token = await _cache.GetOrCreateAsync($"graph-token:{tenant}:{clientId}", async e =>
        {
            var secret = await _settings.GetAsync(SettingKeys.SpClientSecret);
            using var c = _http.CreateClient();
            var resp = await c.PostAsync($"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId, ["client_secret"] = secret ?? "",
                    ["scope"] = "https://graph.microsoft.com/.default", ["grant_type"] = "client_credentials"
                }), ct);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds((json!["expires_in"]?.GetValue<int>() ?? 3600) - 300);
            return json["access_token"]!.GetValue<string>();
        });
        var client = _http.CreateClient("graph");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<string> DriveIdAsync(HttpClient c, CancellationToken ct)
    {
        var siteUrl = await _settings.GetAsync(SettingKeys.SpSiteUrl) ?? throw new InvalidOperationException("SharePoint site URL not configured");
        var library = await _settings.GetAsync(SettingKeys.SpLibrary, "Documents")!;
        return (await _cache.GetOrCreateAsync($"graph-drive:{siteUrl}:{library}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6);
            var u = new Uri(siteUrl);
            var site = await GetJson(c, $"{Graph}/sites/{u.Host}:{u.AbsolutePath.TrimEnd('/')}", ct);
            var drives = await GetJson(c, $"{Graph}/sites/{site["id"]}/drives", ct);
            var drive = drives["value"]!.AsArray().FirstOrDefault(d => string.Equals((string?)d!["name"], library, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException($"Document library '{library}' not found");
            return (string)drive!["id"]!;
        }))!;
    }

    public async Task<StoredFolder> EnsureFolderAsync(string folderName, CancellationToken ct = default)
    {
        var c = await ClientAsync(ct);
        var drive = await DriveIdAsync(c, ct);
        var root = StorageResolver.SafeName(await _settings.GetAsync(SettingKeys.StorageRootFolder, "Peppol Oman Participants")!);
        var name = StorageResolver.SafeName(folderName);
        var rootItem = await EnsureChild(c, drive, "root", root, ct);
        var folder = await EnsureChild(c, drive, (string)rootItem["id"]!, name, ct);
        return new StoredFolder($"{root}/{name}", $"{drive}|{folder["id"]}");
    }

    private async Task<JsonObject> EnsureChild(HttpClient c, string drive, string parentId, string name, CancellationToken ct)
    {
        var parent = parentId == "root" ? $"{Graph}/drives/{drive}/root" : $"{Graph}/drives/{drive}/items/{parentId}";
        var existing = await c.GetAsync($"{parent}:/{Uri.EscapeDataString(name)}", ct);
        if (existing.IsSuccessStatusCode) return (await existing.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct))!;
        var resp = await c.PostAsJsonAsync($"{parent}/children", new JsonObject
        {
            ["name"] = name, ["folder"] = new JsonObject(), ["@microsoft.graph.conflictBehavior"] = "fail"
        }, ct);
        await EnsureOk(resp);
        return (await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct))!;
    }

    public async Task<StoredFile> SaveAsync(StoredFolder folder, string fileName, Stream content, string contentType, CancellationToken ct = default)
    {
        var c = await ClientAsync(ct);
        var parts = folder.Id!.Split('|');
        var (drive, folderId) = (parts[0], parts[1]);
        var name = Uri.EscapeDataString(StorageResolver.SafeName(fileName));
        JsonObject item;
        if (content.CanSeek && content.Length <= 4 * 1024 * 1024)
        {
            var body = new StreamContent(content);
            body.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            var resp = await c.PutAsync($"{Graph}/drives/{drive}/items/{folderId}:/{name}:/content", body, ct);
            await EnsureOk(resp);
            item = (await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct))!;
        }
        else
        {
            // Large file: resumable upload session in 5 MB chunks (versioning handled by SharePoint).
            var sess = await c.PostAsJsonAsync($"{Graph}/drives/{drive}/items/{folderId}:/{name}:/createUploadSession",
                new JsonObject { ["item"] = new JsonObject { ["@microsoft.graph.conflictBehavior"] = "replace" } }, ct);
            await EnsureOk(sess);
            var uploadUrl = (string)(await sess.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct))!["uploadUrl"]!;
            using var ms = new MemoryStream(); await content.CopyToAsync(ms, ct);
            var bytes = ms.ToArray(); const int chunk = 5 * 1024 * 1024 - (5 * 1024 * 1024 % 327680);
            using var raw = _http.CreateClient();
            HttpResponseMessage? last = null;
            for (var offset = 0; offset < bytes.Length; offset += chunk)
            {
                var len = Math.Min(chunk, bytes.Length - offset);
                var part = new ByteArrayContent(bytes, offset, len);
                part.Headers.ContentRange = new ContentRangeHeaderValue(offset, offset + len - 1, bytes.Length);
                last = await raw.PutAsync(uploadUrl, part, ct);
                await EnsureOk(last);
            }
            item = (await last!.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct))!;
        }
        return new StoredFile($"{drive}|{item["id"]}", (string?)item["webUrl"]);
    }

    public async Task<Stream> OpenAsync(string key, CancellationToken ct = default)
    {
        var c = await ClientAsync(ct);
        var parts = key.Split('|');
        var resp = await c.GetAsync($"{Graph}/drives/{parts[0]}/items/{parts[1]}/content", ct);
        await EnsureOk(resp);
        var ms = new MemoryStream();
        await resp.Content.CopyToAsync(ms, ct);
        ms.Position = 0;
        return ms;
    }

    public async Task SetMetadataAsync(string key, IDictionary<string, object?> metadata, CancellationToken ct = default)
    {
        // Columns must exist in the library (ApplicationNumber, CompanyName, SubmissionDate, ApplicationStatus, ParticipantName).
        try
        {
            var c = await ClientAsync(ct);
            var parts = key.Split('|');
            var fields = new JsonObject();
            foreach (var kv in metadata) fields[kv.Key] = kv.Value == null ? null : JsonValue.Create(kv.Value.ToString());
            var req = new HttpRequestMessage(HttpMethod.Patch, $"{Graph}/drives/{parts[0]}/items/{parts[1]}/listItem/fields")
            { Content = JsonContent.Create(fields) };
            var resp = await c.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) _log.LogWarning("SharePoint metadata update failed: {Body}", await resp.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) { _log.LogWarning(ex, "SharePoint metadata update failed"); }
    }

    public async Task<long> UsedBytesAsync(CancellationToken ct = default)
    {
        try
        {
            var c = await ClientAsync(ct);
            var drive = await DriveIdAsync(c, ct);
            var d = await GetJson(c, $"{Graph}/drives/{drive}?$select=quota", ct);
            return (long?)d["quota"]?["used"] ?? 0;
        }
        catch { return 0; }
    }

    public async Task<string> TestConnectionAsync(CancellationToken ct = default)
    {
        var c = await ClientAsync(ct);
        var drive = await DriveIdAsync(c, ct);
        return $"Connected. Drive id: {drive}";
    }

    private static async Task<JsonObject> GetJson(HttpClient c, string url, CancellationToken ct)
    {
        var resp = await c.GetAsync(url, ct);
        await EnsureOk(resp);
        return (await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct))!;
    }

    private static async Task EnsureOk(HttpResponseMessage resp)
    {
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Graph call failed ({(int)resp.StatusCode}): {await resp.Content.ReadAsStringAsync()}");
    }
}
