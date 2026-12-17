using PotluckFS.Core.Models;

namespace PotluckFS.Windows;

public sealed record SecurityOperationResult(string Title, bool Success, string Detail);

public static class SecurityService
{
    public static SecurityOperationResult ConfigureSmbShare(string shareName, string path, string fullAccessAccount)
    {
        var script = $@"
$ErrorActionPreference = 'Stop'
$name = {WindowsProcess.PsQuote(shareName)}
$path = {WindowsProcess.PsQuote(path)}
$account = {WindowsProcess.PsQuote(fullAccessAccount)}
if (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) {{
    Remove-SmbShare -Name $name -Force | Out-Null
}}
New-SmbShare -Name $name -Path $path -FullAccess $account | Out-Null
Write-Output 'created'
";
        var result = WindowsProcess.RunPowerShell(script);
        return new SecurityOperationResult(
            $"SMB 共享“{shareName}”",
            result.Success,
            result.Success ? $"共享已建立并指向文件夹：{path}" : (string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限。" : result.Combined.Trim()));
    }

    public static SecurityOperationResult EnableAuditPolicy(bool enableRead = false)
    {
        // 以真实探测结果为准：/set 失败或 /get 未显示成功/失败均启用就返回失败，避免假成功。
        var script = @"
$ErrorActionPreference = 'Continue'
auditpol /set /subcategory:'{0CCE922B-69AE-11D9-BED3-505054503030}' /success:enable /failure:enable | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Output 'auditpol set failed'; exit 1 }
$out = auditpol /get /subcategory:'{0CCE922B-69AE-11D9-BED3-505054503030}' | Out-String
if ($out -notmatch 'Success|成功') { Write-Output $out; exit 1 }
Write-Output $out
";
        var result = WindowsProcess.RunPowerShell(script);
        return new SecurityOperationResult("高级审核策略（文件系统）", result.Success, result.Success ? result.StdOut.Trim() : (string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限。" : result.Combined.Trim()));
    }

    public static SecurityOperationResult ApplyFolderAcl(string path, ClusterManifest manifest, string unitId)
    {
        if (!Directory.Exists(path)) return new SecurityOperationResult("NTFS 权限", false, "目录不存在：" + path);
        var permission = manifest.Permissions.FirstOrDefault(p => p.UnitId == unitId);
        if (permission is null) return new SecurityOperationResult("NTFS 权限", true, "未设置显式权限，沿用上级目录。");

        var summary = new List<string>();
        bool allOk = true;
        foreach (var entry in permission.Entries)
        {
            var member = manifest.Members.FirstOrDefault(m => m.Id == entry.MemberId && m.IsActive);
            if (member is null) continue;
            var rights = entry.Access switch
            {
                AccessLevel.Manage => "(OI)(CI)(F)",
                AccessLevel.Edit => "(OI)(CI)(M)",
                AccessLevel.ReadOnly => "(OI)(CI)(RX)",
                _ => "(OI)(CI)(N)"
            };
            var result = WindowsProcess.Run("icacls.exe", new[] { path, "/grant:r", $"{member.WindowsAccount}:{rights}" });
            if (!result.Success) allOk = false;
            summary.Add($"{member.DisplayName}:{(result.Success ? "成功" : "失败")}");
        }
        return new SecurityOperationResult("NTFS 权限（按成员身份重建）", allOk, string.Join("；", summary));
    }

    public static SecurityOperationResult ApplyFolderAudit(string path)
    {
        if (!Directory.Exists(path)) return new SecurityOperationResult("文件夹 SACL", false, "目录不存在：" + path);
        var result = WindowsProcess.Run("icacls.exe", new[]
        {
            path, "/audit", "*S-1-1-0:(OI)(CI)(WD,AD,WEA,WA,DE,DC)"
        });
        return new SecurityOperationResult("文件夹 SACL（新建/写入/删除/改权限）", result.Success, result.Success ? "审核规则已写入。" : result.Combined.Trim());
    }

    public static SecurityOperationResult ApplyCredentialUsageNote()
    {
        return new SecurityOperationResult("凭据保存", true, "密码仅由 Windows 凭据管理器保存，PotluckFS 不落盘明文。");
    }
}

public static class NetworkProbe
{
    public static bool ProbeSmb(string host, int timeoutMs = 700)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            var task = client.ConnectAsync(host, 445);
            if (Task.WaitAny(new[] { task }, timeoutMs) != 0) return false;
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}