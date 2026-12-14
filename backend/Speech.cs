using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace NewcastleLive;

/// <summary>Optional server-side narration: turns a line of text into a WAV using a local Piper voice.</summary>
public class Speech(IOptions<LiveOptions> opt, ILogger<Speech> log)
{
    readonly SpeechOptions _o = opt.Value.Speech;
    readonly ConcurrentDictionary<string, byte[]> _cache = new();
    readonly SemaphoreSlim _one = new(1, 1);
    public string Engine => _o.Engine.ToLowerInvariant();

    public async Task<byte[]?> Render(string text, CancellationToken ct)
    {
        if (Engine != "piper" || string.IsNullOrWhiteSpace(text) || text.Length > 400) return null;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        if (_cache.TryGetValue(key, out var hit)) return hit;
        await _one.WaitAsync(ct);
        var file = Path.Combine(Path.GetTempPath(), $"nlive-{key}.wav");
        try
        {
            var psi = new ProcessStartInfo(_o.PiperPath) { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(_o.PiperModel);
            psi.ArgumentList.Add("--output_file"); psi.ArgumentList.Add(file);
            using var p = Process.Start(psi)!;
            await p.StandardInput.WriteLineAsync(text); p.StandardInput.Close();
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0 || !File.Exists(file)) { log.LogWarning("Piper failed: {Err}", await p.StandardError.ReadToEndAsync(ct)); return null; }
            var bytes = await File.ReadAllBytesAsync(file, ct);
            if (_cache.Count > 300) _cache.Clear();
            return _cache[key] = bytes;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning("Speech: {Msg}", ex.Message); return null; }
        finally { try { File.Delete(file); } catch { } _one.Release(); }
    }
}
