using System.Text.Json;
using System.Text.Json.Serialization;
using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public sealed class ClusterStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _manifestPath;
    private readonly string _statePath;

    public ClusterStore(string? dataRoot = null)
    {
        if (string.IsNullOrWhiteSpace(dataRoot))
        {
            _manifestPath = AppPaths.ManifestPath;
            _statePath = AppPaths.LocalStatePath;
        }
        else
        {
            _manifestPath = Path.Combine(dataRoot, "cluster", "manifest.json");
            _statePath = Path.Combine(dataRoot, "local-state.json");
        }
    }

    public string ManifestPath => _manifestPath;
    public string StatePath => _statePath;

    public bool Exists => File.Exists(_manifestPath);

    public ClusterManifest? Load()
    {
        if (!File.Exists(_manifestPath)) return null;
        try
        {
            var json = File.ReadAllText(_manifestPath);
            return JsonSerializer.Deserialize<ClusterManifest>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            var corrupt = _manifestPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            try { File.Copy(_manifestPath, corrupt, true); } catch { }
            return null;
        }
    }

    public void Save(ClusterManifest manifest, bool bumpRevision = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_manifestPath)!);
        if (bumpRevision) manifest.Revision++;
        manifest.UpdatedAt = DateTimeOffset.Now;

        var json = JsonSerializer.Serialize(manifest, JsonOptions);
        var temp = _manifestPath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, _manifestPath, true);
    }

    public ClusterManifest LoadOrDemo(bool seedDemoFiles = true)
    {
        var existing = Load();
        if (existing is not null) return existing;
        var demo = DemoData.Create(AppPaths.DataRoot, seedDemoFiles);
        Save(demo, bumpRevision: false);
        return demo;
    }

    public string? ArchiveIncompleteManifest(string label = "incomplete")
    {
        if (!File.Exists(_manifestPath)) return null;
        var dir = Path.GetDirectoryName(_manifestPath)!;
        var archive = Path.Combine(dir, $"manifest.{label}-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".json");
        File.Move(_manifestPath, archive);
        return archive;
    }

    public void DeleteAll()
    {
        if (File.Exists(_manifestPath)) File.Delete(_manifestPath);
        if (File.Exists(_statePath)) File.Delete(_statePath);
    }

    public AppState LoadState()
    {
        if (!File.Exists(_statePath)) return new AppState();
        try
        {
            return JsonSerializer.Deserialize<AppState>(File.ReadAllText(_statePath), JsonOptions) ?? new AppState();
        }
        catch
        {
            return new AppState();
        }
    }

    public void SaveState(AppState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
        var temp = _statePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temp, _statePath, true);
    }

    public static string Serialize(ClusterManifest manifest) => JsonSerializer.Serialize(manifest, JsonOptions);
    public static ClusterManifest? Deserialize(string json) => JsonSerializer.Deserialize<ClusterManifest>(json, JsonOptions);
}