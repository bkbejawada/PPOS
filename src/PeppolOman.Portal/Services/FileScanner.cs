using System.Net.Sockets;
using System.Text;

namespace PeppolOman.Portal.Services;

public record ScanOutcome(bool Ok, string Result, string? Message = null);

/// <summary>
/// Two layers: (1) content signature check so the bytes match the declared extension,
/// (2) optional ClamAV (clamd INSTREAM) virus scan when Security.ClamAv.Host is configured.
/// </summary>
public class FileScanner
{
    private readonly SettingsService _settings;
    private readonly ILogger<FileScanner> _log;
    public FileScanner(SettingsService settings, ILogger<FileScanner> log) { _settings = settings; _log = log; }

    private static readonly Dictionary<string, byte[][]> Signatures = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new[] { "%PDF"u8.ToArray() },
        [".png"] = new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47 } },
        [".jpg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
        [".jpeg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
        [".docx"] = new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } },
        [".xlsx"] = new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } },
    };

    public async Task<ScanOutcome> ScanAsync(byte[] data, string extension, CancellationToken ct = default)
    {
        if (Signatures.TryGetValue(extension, out var sigs) && !sigs.Any(s => data.Length >= s.Length && data.AsSpan(0, s.Length).SequenceEqual(s)))
            return new ScanOutcome(false, "Rejected", "The file content does not match its extension.");

        var host = await _settings.GetAsync(SettingKeys.ClamAvHost);
        if (string.IsNullOrWhiteSpace(host)) return new ScanOutcome(true, "SignatureChecked");

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, await _settings.GetIntAsync(SettingKeys.ClamAvPort, 3310), ct);
            await using var s = tcp.GetStream();
            await s.WriteAsync("zINSTREAM\0"u8.ToArray(), ct);
            const int chunk = 64 * 1024;
            for (var i = 0; i < data.Length; i += chunk)
            {
                var len = Math.Min(chunk, data.Length - i);
                var size = BitConverter.GetBytes(len); if (BitConverter.IsLittleEndian) Array.Reverse(size);
                await s.WriteAsync(size, ct);
                await s.WriteAsync(data.AsMemory(i, len), ct);
            }
            await s.WriteAsync(new byte[4], ct);
            var buf = new byte[512];
            var read = await s.ReadAsync(buf, ct);
            var reply = Encoding.ASCII.GetString(buf, 0, read).TrimEnd('\0', '\n');
            return reply.EndsWith("OK")
                ? new ScanOutcome(true, "Clean")
                : new ScanOutcome(false, "Infected", "The file failed the virus scan and was not stored.");
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "ClamAV scan failed");
            return new ScanOutcome(false, "ScanError", "Virus scanning is unavailable. Please try again later.");
        }
    }
}
