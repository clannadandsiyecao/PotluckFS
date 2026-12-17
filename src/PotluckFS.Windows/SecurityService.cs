using System.Security.AccessControl;
using System.Security.Principal;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record SecurityOperationResult(string Title, bool Success, string Detail);

public static class SecurityService
{
    public static SecurityOperationResult ConfigureSmbShare(string shareName, string path, string fullAccessAccount)
        => ConfigureSmbShare(shareName, path, new[] { fullAccessAccount }, Array.Empty<string>(), Array.Empty<string>());

    public static bool IsAccountResolvable(string? account)
    {
        if (string.IsNullOrWhiteSpace(account)) return false;
        try
        {
            new NTAccount(account.Trim()).Translate(typeof(SecurityIdentifier));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static SecurityOperationResult ConfigureSmbShareForUnit(ClusterManifest manifest, string shareName, string path, string unitId, string? fallbackMasterAccount = null)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var full = new List<string>();
        var change = new List<string>();
        var read = new List<string>();
        void Add(List<string> list, string? account)
        {
            if (string.IsNullOrWhiteSpace(account)) return;
            var value = account.Trim();
            if (!list.Contains(value, comparer)) list.Add(value);
        }

        var master = ManifestService.GetMaster(manifest);
        Add(full, fallbackMasterAccount);
        Add(full, master?.WindowsAccount);
        if (full.Count == 0) Add(full, WindowsProcess.CurrentUserAccount());

        var permission = manifest.Permissions.FirstOrDefault(p => p.UnitId == unitId);
        if (permission is not null)
        {
            foreach (var entry in permission.Entries)
            {
                var member = manifest.Members.FirstOrDefault(x => x.Id == entry.MemberId && x.IsActive);
                if (member is null) continue;
                switch (entry.Access)
                {
                    case AccessLevel.Manage: Add(full, member.WindowsAccount); break;
                    case AccessLevel.Edit: Add(change, member.WindowsAccount); break;
                    case AccessLevel.ReadOnly: Add(read, member.WindowsAccount); break;
                }
            }
        }
        change = change.Where(a => !full.Contains(a, comparer)).Distinct(comparer).ToList();
        read = read.Where(a => !full.Contains(a, comparer) && !change.Contains(a, comparer)).Distinct(comparer).ToList();
        return ConfigureSmbShare(shareName, path, full, change, read);
    }

    private static string PsArray(IEnumerable<string> values)
        => "@(" + string.Join(",", values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(WindowsProcess.PsQuote)) + ")";

    public static SecurityOperationResult ConfigureSmbShare(string shareName, string path, IEnumerable<string> fullAccessAccounts,
        IEnumerable<string> changeAccessAccounts, IEnumerable<string> readAccessAccounts)
    {
        var script = $@"
$ErrorActionPreference = 'Stop'
try {{ Set-Service LanmanServer -StartupType Automatic -ErrorAction SilentlyContinue }} catch {{}}
try {{ if ((Get-Service LanmanServer).Status -ne 'Running') {{ Start-Service LanmanServer }} }} catch {{}}
$name = {WindowsProcess.PsQuote(shareName)}
$path = {WindowsProcess.PsQuote(path)}
if (-not (Test-Path -LiteralPath $path -PathType Container)) {{ throw ""文件夹不存在：$path"" }}
function Resolve-Account([string]$a) {{
    try {{
        $nt = New-Object System.Security.Principal.NTAccount($a)
        $nt.Translate([System.Security.Principal.SecurityIdentifier]) | Out-Null
        return $true
    }} catch {{ return $false }}
}}
$full = @(); foreach ($a in {PsArray(fullAccessAccounts)}) {{ if ($a -and (Resolve-Account $a) -and ($full -notcontains $a)) {{ $full += $a }} else {{ Write-Output ""skip:$a"" }} }}
$change = @(); foreach ($a in {PsArray(changeAccessAccounts)}) {{ if ($a -and ($full -notcontains $a) -and (Resolve-Account $a) -and ($change -notcontains $a)) {{ $change += $a }} else {{ Write-Output ""skip:$a"" }} }}
$read = @(); foreach ($a in {PsArray(readAccessAccounts)}) {{ if ($a -and ($full -notcontains $a) -and ($change -notcontains $a) -and (Resolve-Account $a) -and ($read -notcontains $a)) {{ $read += $a }} else {{ Write-Output ""skip:$a"" }} }}
if (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) {{
    Remove-SmbShare -Name $name -Force | Out-Null
}}
$params = @{{ Name = $name; Path = $path }}
if ($full.Count -gt 0) {{ $params.FullAccess = $full }}
if ($change.Count -gt 0) {{ $params.ChangeAccess = $change }}
if ($read.Count -gt 0) {{ $params.ReadAccess = $read }}
New-SmbShare @params | Out-Null
$share = Get-SmbShare -Name $name -ErrorAction Stop
$actual = [System.IO.Path]::GetFullPath($share.Path).TrimEnd('\')
$expected = [System.IO.Path]::GetFullPath($path).TrimEnd('\')
if ($actual -ine $expected) {{ throw ""共享路径校验失败：实际 $actual，预期 $expected"" }}
Write-Output 'created'
";
        var result = WindowsProcess.RunPowerShell(script);
        var skipped = (result.StdOut ?? string.Empty)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith("skip:", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[5..].Trim())
            .Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var note = skipped.Count > 0 ? $"；本机无法解析以下跨电脑账号，已跳过（成员电脑需用本节点账号保存凭据）：{string.Join("、", skipped)}" : string.Empty;
        return new SecurityOperationResult(
            $"SMB 共享“{shareName}”",
            result.Success,
            result.Success
                ? $"共享已建立并核对指向文件夹：{path}{note}"
                : (string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限，或 LanmanServer（Server）服务未能启动。" : result.Combined.Trim()));
    }

    public static SecurityOperationResult RemoveSmbShare(string shareName)
    {
        if (string.IsNullOrWhiteSpace(shareName) || !shareName.StartsWith("PotluckFS-", StringComparison.OrdinalIgnoreCase))
            return new SecurityOperationResult("移除 SMB 共享", false, "只允许移除 PotluckFS 自己发布的共享，不会动其他共享。");
        var script = $@"
$ErrorActionPreference = 'Stop'
$name = {WindowsProcess.PsQuote(shareName)}
$existing = Get-SmbShare -Name $name -ErrorAction SilentlyContinue
if ($existing) {{
    Remove-SmbShare -Name $name -Force | Out-Null
    Write-Output 'removed'
}} else {{
    Write-Output 'missing'
}}
";
        var result = WindowsProcess.RunPowerShell(script);
        return new SecurityOperationResult(
            $"移除 SMB 共享“{shareName}”",
            result.Success,
            result.Success
                ? (result.StdOut.Trim() == "missing" ? "共享原本已不存在，无需重复移除。" : $"已停止发布共享：{shareName}")
                : (string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限。" : result.Combined.Trim()));
    }

    public static SecurityOperationResult EnableAuditPolicy(bool enableRead = false)
    {
        // 以真实探测结果为准：/set 失败或 /get 未显示成功/失败均启用就返回失败，避免假成功。
        var script = @"
$ErrorActionPreference = 'Continue'
auditpol /set /subcategory:'{0CCE921D-69AE-11D9-BED3-505054503030}' /success:enable /failure:enable | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Output 'auditpol set failed'; exit 1 }
$out = auditpol /get /subcategory:'{0CCE921D-69AE-11D9-BED3-505054503030}' | Out-String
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
            if (!IsAccountResolvable(member.WindowsAccount))
            {
                summary.Add($"{member.DisplayName}:账号 {member.WindowsAccount} 在本机无法解析（跨电脑本地账号，需在成员电脑凭据管理器保存本节点账号）");
                continue;
            }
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
        try
        {
            // icacls 没有 /audit 参数（会报“无效参数”），这里直接通过 Windows ACL API 写入目录 SACL 并回读验证。
            var dir = new DirectoryInfo(path);
            var security = dir.GetAccessControl(AccessControlSections.Audit);
            var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            var rights = FileSystemRights.WriteData
                | FileSystemRights.AppendData
                | FileSystemRights.WriteExtendedAttributes
                | FileSystemRights.WriteAttributes
                | FileSystemRights.DeleteSubdirectoriesAndFiles
                | FileSystemRights.Delete;
            var rule = new FileSystemAuditRule(
                everyone,
                rights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AuditFlags.Success | AuditFlags.Failure);
            security.SetAuditRule(rule);
            dir.SetAccessControl(security);

            var verify = dir.GetAccessControl(AccessControlSections.Audit);
            var rules = verify.GetAuditRules(includeExplicit: true, includeInherited: true, targetType: typeof(SecurityIdentifier))
                .Cast<FileSystemAuditRule>()
                .ToList();
            bool present = rules.Any(r => r.IdentityReference.Equals(everyone)
                && (r.FileSystemRights & rights) == rights
                && (r.AuditFlags & AuditFlags.Success) != 0
                && (r.AuditFlags & AuditFlags.Failure) != 0);
            return new SecurityOperationResult("文件夹 SACL（新建/写入/删除/改权限）", present,
                present ? "审核规则已写入并回读验证。" : "写入后回读未找到完整审核规则。");
        }
        catch (Exception ex)
        {
            return new SecurityOperationResult("文件夹 SACL（新建/写入/删除/改权限）", false,
                "写入 SACL 失败：" + ex.Message);
        }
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