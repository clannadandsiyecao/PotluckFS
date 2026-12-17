using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App;

/// <summary>
/// 按需提权：普通权限启动的界面只把需要管理员的单个操作交给以 runas 启动的子进程执行，
/// 子进程完成系统配置后写回清单，界面刷新即可，无需整个程序以管理员身份运行。
/// </summary>
internal sealed class ElevatedRequest
{
    public string Op { get; set; } = string.Empty;
    public List<string> CheckKeys { get; set; } = new();
    public bool AuditSelected { get; set; }
    public bool RegisterTasks { get; set; }
    public string ShareName { get; set; } = string.Empty;
    public List<string> ShareNames { get; set; } = new();
    public string WorkspaceRoot { get; set; } = string.Empty;
}

internal sealed class ElevatedResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Notes { get; set; } = new();
}

internal static class ElevatedHelper
{
    public const string Flag = "--elevated";

    public static bool TryRunFromArgs(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length < 3 || !string.Equals(args[0], Flag, StringComparison.OrdinalIgnoreCase)) return false;
        exitCode = RunChild(args[1], args[2]);
        return true;
    }

    public static bool RunElevated(ElevatedRequest request, out ElevatedResponse? response, out string error)
    {
        response = null;
        error = string.Empty;
        var id = Guid.NewGuid().ToString("N");
        var reqPath = Path.Combine(Path.GetTempPath(), $"potluckfs-elev-{id}.req.json");
        var respPath = Path.Combine(Path.GetTempPath(), $"potluckfs-elev-{id}.resp.json");
        try
        {
            File.WriteAllText(reqPath, JsonSerializer.Serialize(request), new UTF8Encoding(false));
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"{Flag} \"{reqPath}\" \"{respPath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                error = "无法启动管理员授权进程。";
                return false;
            }
            if (!process.WaitForExit(180000))
            {
                try { process.Kill(true); } catch { }
                error = "等待管理员操作超时。";
                return false;
            }
            if (!File.Exists(respPath))
            {
                error = $"管理员操作未返回结果（退出码 {process.ExitCode}）。";
                return false;
            }
            response = JsonSerializer.Deserialize<ElevatedResponse>(File.ReadAllText(respPath, Encoding.UTF8));
            if (response is null)
            {
                error = "管理员操作返回了无法解析的结果。";
                return false;
            }
            if (!response.Success && string.IsNullOrWhiteSpace(response.Message)) error = "管理员操作失败。";
            return response.Success;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员授权。";
            return false;
        }
        catch (Exception ex)
        {
            error = "请求管理员权限失败：" + ex.Message;
            return false;
        }
        finally
        {
            try { if (File.Exists(reqPath)) File.Delete(reqPath); } catch { }
            try { if (File.Exists(respPath)) File.Delete(respPath); } catch { }
        }
    }

    private static int RunChild(string reqPath, string respPath)
    {
        var response = new ElevatedResponse();
        try
        {
            var request = JsonSerializer.Deserialize<ElevatedRequest>(File.ReadAllText(reqPath, Encoding.UTF8));
            if (request is null) throw new InvalidOperationException("请求内容为空。");
            if (!string.IsNullOrWhiteSpace(request.WorkspaceRoot)) AppPaths.SetActiveRoot(request.WorkspaceRoot);
            var store = new ClusterStore();
            switch (request.Op.ToLowerInvariant())
            {
                case "apply-init":
                {
                    var manifest = store.Load() ?? throw new InvalidOperationException("找不到刚创建的共享配置。");
                    var master = ManifestService.GetMaster(manifest) ?? throw new InvalidOperationException("找不到主用户。");
                    response.Notes = PrivilegedSetupService.ApplyInit(manifest, master, request.AuditSelected, request.RegisterTasks);
                    manifest.LastChecks = HealthCheckService.Evaluate(manifest);
                    store.Save(manifest);
                    response.Success = true;
                    response.Message = string.Join("\n", response.Notes);
                    break;
                }
                case "fix":
                {
                    var manifest = store.Load() ?? throw new InvalidOperationException("找不到共享配置。");
                    var master = ManifestService.GetMaster(manifest) ?? throw new InvalidOperationException("找不到主用户。");
                    foreach (var key in request.CheckKeys.Distinct(StringComparer.OrdinalIgnoreCase))
                        RealFixService.Apply(manifest, key, master);
                    manifest.LastChecks = HealthCheckService.Evaluate(manifest);
                    store.Save(manifest);
                    response.Success = true;
                    response.Message = "已完成管理员修复操作，请在界面查看重新检测结果。";
                    break;
                }
                case "remove-share":
                {
                    var names = request.ShareNames.Count > 0
                        ? request.ShareNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                        : new List<string> { request.ShareName };
                    var details = new List<string>();
                    var allOk = true;
                    foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
                    {
                        var item = SecurityService.RemoveSmbShare(name);
                        if (!item.Success) allOk = false;
                        details.Add(item.Detail);
                    }
                    response.Success = allOk;
                    response.Message = string.Join("\n", details);
                    break;
                }
                case "discovery-firewall":
                {
                    var result = DiscoveryService.EnsureFirewallRule();
                    response.Success = result.Success;
                    response.Message = result.Detail;
                    break;
                }
                default:
                    throw new InvalidOperationException("未知的管理员操作：" + request.Op);
            }
        }
        catch (Exception ex)
        {
            response.Success = false;
            response.Message = ex.Message;
        }
        try
        {
            File.WriteAllText(respPath, JsonSerializer.Serialize(response), new UTF8Encoding(false));
        }
        catch { return 1; }
        return response.Success ? 0 : 1;
    }
}