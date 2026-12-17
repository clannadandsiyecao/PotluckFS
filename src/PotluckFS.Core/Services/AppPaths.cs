using System.Runtime.InteropServices;

namespace PotluckFS.Core.Services;

public static class AppPaths
{
    private static string? _dataRoot;

    public static string DataRoot
    {
        get
        {
            if (_dataRoot is not null) return _dataRoot;
            _dataRoot = ResolveDataRoot();
            return _dataRoot;
        }
    }

    public static string ManifestPath => Path.Combine(DataRoot, "cluster", "manifest.json");
    public static string LocalStatePath => Path.Combine(DataRoot, "local-state.json");
    public static string NodesRoot => Path.Combine(DataRoot, "nodes");
    public static string EntryRoot => Path.Combine(DataRoot, "entry");
    public static string LogsRoot => Path.Combine(DataRoot, "logs");
    public static string BackupRoot => Path.Combine(DataRoot, "backups");
    public static string AuditArchiveRoot => Path.Combine(DataRoot, "audit-archive");
    public static string ConfigExportsRoot => Path.Combine(DataRoot, "config-exports");

    public static string ResolveNodeRoot(string nodeId, string? configuredRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredRoot)) return configuredRoot;
        return Path.Combine(NodesRoot, nodeId);
    }

    public static void SetDataRootForTests(string root)
    {
        _dataRoot = root;
    }

    public static void EnsureBaseDirectories()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        Directory.CreateDirectory(NodesRoot);
        Directory.CreateDirectory(EntryRoot);
        Directory.CreateDirectory(LogsRoot);
        Directory.CreateDirectory(BackupRoot);
        Directory.CreateDirectory(AuditArchiveRoot);
        Directory.CreateDirectory(ConfigExportsRoot);
    }

    private static string ResolveDataRoot()
    {
        var env = Environment.GetEnvironmentVariable("POTLUCKFS_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        var candidates = new List<string>();
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData)) candidates.Add(Path.Combine(programData, "PotluckFS"));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local)) candidates.Add(Path.Combine(local, "PotluckFS"));

        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                var probe = Path.Combine(candidate, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return candidate;
            }
            catch
            {
                // try next candidate
            }
        }

        return Path.Combine(Path.GetTempPath(), "PotluckFS");
    }
}