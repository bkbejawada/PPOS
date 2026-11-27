using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PeppolOman.Portal.Data;
using PeppolOman.Portal.Domain;

namespace PeppolOman.Portal.Services;

/// <summary>
/// Writes append-only audit records. Immutability and the SHA-256 hash chain are enforced
/// by PostgreSQL triggers (see migration AuditImmutability), so even direct SQL cannot alter history.
/// </summary>
public class AuditService
{
    private readonly AppDbContext _db;
    private readonly IHttpContextAccessor _http;

    public AuditService(AppDbContext db, IHttpContextAccessor http) { _db = db; _http = http; }

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Adds an audit entry to the current unit of work (saved with the caller's SaveChanges).</summary>
    public void Add(string action, string? entityType = null, string? entityId = null,
        object? previous = null, object? next = null, string? userId = null, string? userEmail = null)
    {
        var ctx = _http.HttpContext;
        var principal = ctx?.User;
        _db.AuditLogs.Add(new AuditLog
        {
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            PreviousValue = Serialize(previous),
            NewValue = Serialize(next),
            UserId = userId ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier),
            UserEmail = userEmail ?? principal?.FindFirstValue(ClaimTypes.Email) ?? principal?.Identity?.Name,
            IpAddress = ctx?.Connection.RemoteIpAddress?.ToString(),
            Timestamp = DateTime.UtcNow
        });
    }

    public async Task LogAsync(string action, string? entityType = null, string? entityId = null,
        object? previous = null, object? next = null, string? userId = null, string? userEmail = null)
    {
        Add(action, entityType, entityId, previous, next, userId, userEmail);
        await _db.SaveChangesAsync();
    }

    /// <summary>Captures field-level before/after values for a tracked entity.</summary>
    public void AddChanges(EntityEntry entry, string action, string entityType, string entityId)
    {
        var before = new Dictionary<string, object?>();
        var after = new Dictionary<string, object?>();
        foreach (var p in entry.Properties)
        {
            if (!p.IsModified || p.Metadata.Name is "UpdatedAt" or "Version") continue;
            if (Equals(p.OriginalValue, p.CurrentValue)) continue;
            if (p.OriginalValue is List<string> ol && p.CurrentValue is List<string> cl && ol.SequenceEqual(cl)) continue;
            before[p.Metadata.Name] = p.OriginalValue;
            after[p.Metadata.Name] = p.CurrentValue;
        }
        if (after.Count > 0) Add(action, entityType, entityId, before, after);
    }

    private static string? Serialize(object? o) => o switch
    {
        null => null,
        string s => s,
        _ => JsonSerializer.Serialize(o, Json)
    };
}
