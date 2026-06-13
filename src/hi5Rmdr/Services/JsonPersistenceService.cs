using System.IO;
using System.Text.Json;
using Hi5Rmdr.Models;

namespace Hi5Rmdr.Services;

/// <summary>
/// Persists timers and settings to JSON files in LocalAppData.
/// Uses atomic writes (temp file → move) and corruption recovery.
/// Thread-safe via SemaphoreSlim.
/// </summary>
public sealed class JsonPersistenceService : IPersistenceService, IDisposable
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _timersPath;
    private readonly string _settingsPath;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public JsonPersistenceService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "hi5rmdr");
        Directory.CreateDirectory(dir);

        _timersPath = Path.Combine(dir, "timers.json");
        _settingsPath = Path.Combine(dir, "settings.json");
    }

    public async Task<List<ServiceTimer>> LoadTimersAsync() =>
        await LoadAsync<List<ServiceTimer>>(_timersPath).ConfigureAwait(false) ?? new List<ServiceTimer>();

    public Task SaveTimersAsync(IEnumerable<ServiceTimer> timers) =>
        SaveAsync(_timersPath, timers.ToList());

    public async Task<AppSettings> LoadSettingsAsync() =>
        await LoadAsync<AppSettings>(_settingsPath).ConfigureAwait(false) ?? new AppSettings();

    public Task SaveSettingsAsync(AppSettings settings) =>
        SaveAsync(_settingsPath, settings);

    private async Task<T?> LoadAsync<T>(string path) where T : class
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = await File.ReadAllTextAsync(path).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, s_json);
        }
        catch (JsonException)
        {
            // Corrupt JSON: keep a .bak copy for forensics and fall back to defaults.
            var backup = path + ".bak";
            if (File.Exists(path))
            {
                File.Copy(path, backup, overwrite: true);
            }

            return null;
        }
        catch (IOException)
        {
            // Transient I/O problem (file locked, disk hiccup): fall back to defaults
            // rather than crashing at startup. Next save will recreate the file.
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // No permission to read the file: fall back to defaults.
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task SaveAsync<T>(string path, T data)
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            var json = JsonSerializer.Serialize(data, s_json);
            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, json).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
