using System.Text.Json;
using System.Text.Json.Serialization;

namespace PotluckFS.Core.Services;

public sealed class WorkspaceInfo
{
    public string Id { get; set; } = string.Empty;
    /// <summary>相对基础数据目录的子目录；空字符串表示旧版单一共享，直接使用基础数据目录。</summary>
    public string Folder { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class WorkspaceRegistry
{
    public string? ActiveId { get; set; }
    public List<WorkspaceInfo> Items { get; set; } = new();
}

/// <summary>本机参与的所有共享工作区登记表；每套共享使用独立的配置、入口、日志和备份目录。</summary>
public sealed class WorkspaceRegistryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public string RegistryPath { get; }

    public WorkspaceRegistryStore(string? baseDataRoot = null)
    {
        var root = string.IsNullOrWhiteSpace(baseDataRoot) ? AppPaths.DataRoot : baseDataRoot;
        RegistryPath = Path.Combine(root, "workspaces.json");
    }

    public WorkspaceRegistry Load()
    {
        if (!File.Exists(RegistryPath)) return new WorkspaceRegistry();
        try
        {
            return JsonSerializer.Deserialize<WorkspaceRegistry>(File.ReadAllText(RegistryPath), JsonOptions) ?? new WorkspaceRegistry();
        }
        catch
        {
            return new WorkspaceRegistry();
        }
    }

    public void Save(WorkspaceRegistry registry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RegistryPath)!);
        var temp = RegistryPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(registry, JsonOptions));
        File.Move(temp, RegistryPath, true);
    }

    public static string ResolveRoot(string baseDataRoot, WorkspaceInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.Folder)) return baseDataRoot;
        return Path.GetFullPath(Path.Combine(baseDataRoot, info.Folder));
    }
}