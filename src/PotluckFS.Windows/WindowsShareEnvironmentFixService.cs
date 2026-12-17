using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

/// <summary>
/// 针对 Windows 原生共享前提的修复动作：只在用户确认并由管理员授权后执行，
/// 只修改当前公用网络位置、专用/域网络入站防火墙规则和共享相关服务，不关闭防火墙、不启用 Guest/SMB1。
/// </summary>
public static class WindowsShareEnvironmentFixService
{
    public static SecurityOperationResult SetConnectedNetworksPrivate()
    {
        var script = @"
$ErrorActionPreference = 'Stop'
$targets = @(Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -eq 'Public' })
if ($targets.Count -eq 0) { Write-Output 'noop'; exit 0 }
$done = New-Object System.Collections.Generic.List[string]
foreach ($p in $targets) {
    try {
        Set-NetConnectionProfile -InterfaceIndex $p.InterfaceIndex -NetworkCategory Private -ErrorAction Stop
        $done.Add($p.Name)
    } catch {
        Write-Output ('警告：' + $p.Name + ' 未修改：' + $_.Exception.Message)
    }
}
$left = @(Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -eq 'Public' })
if ($left.Count -gt 0) {
    Write-Output ('仍为公用网络：' + (($left | ForEach-Object { $_.Name }) -join '、'))
    exit 1
}
Write-Output ('已设为专用网络：' + ($done -join '、'))
";
        var result = WindowsProcess.RunPowerShell(script);
        var output = (result.StdOut ?? string.Empty).Trim();
        if (!result.Success)
        {
            var detail = string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限或系统不支持修改网络位置。" : result.Combined.Trim();
            return new SecurityOperationResult("Windows 网络位置", false, detail);
        }
        return new SecurityOperationResult("Windows 网络位置", true, output == "noop" ? "当前已没有处于公用网络的连接，无需修改。" : output);
    }

    public static SecurityOperationResult EnsureShareFirewallRules()
    {
        // 使用 netsh 以兼容 Win7/10/11，规则只对专用/域网络 + 本地子网放行，绝不对公用网络开放。
        var script = @"
$ErrorActionPreference = 'Stop'
function Set-FirewallPortRule([string]$name, [string]$proto, [string]$port) {
    & netsh advfirewall firewall delete rule ""name=$name"" | Out-Null
    & netsh advfirewall firewall add rule ""name=$name"" dir=in action=allow protocol=$proto localport=$port profile=private,domain remoteip=localsubnet | Out-Null
    if ($LASTEXITCODE -ne 0) { throw ('netsh 添加规则失败：' + $name) }
}
Set-FirewallPortRule 'PotluckFS SMB (TCP 445)' 'TCP' '445'
Set-FirewallPortRule 'PotluckFS LAN Discovery (UDP 45889)' 'UDP' '45889'
Write-Output '已配置防火墙入站规则：TCP 445（文件共享）与 UDP 45889（局域网发现），仅限专用/域网络和本地子网。'
";
        var result = WindowsProcess.RunPowerShell(script);
        return new SecurityOperationResult(
            "Windows 防火墙共享规则",
            result.Success,
            result.Success
                ? (result.StdOut ?? string.Empty).Trim()
                : (string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限添加防火墙规则。" : result.Combined.Trim()));
    }

    public static SecurityOperationResult EnsureShareServices(bool includeWorkstation)
    {
        var script = "$ErrorActionPreference = 'Stop'\n" +
                     "Set-Service -Name LanmanServer -StartupType Automatic\n" +
                     "Start-Service -Name LanmanServer\n" +
                     (includeWorkstation
                         ? "Set-Service -Name LanmanWorkstation -StartupType Automatic\nStart-Service -Name LanmanWorkstation\n"
                         : string.Empty) +
                     "Write-Output 'services-ok'\n";
        var result = WindowsProcess.RunPowerShell(script);
        var services = includeWorkstation ? "Server (LanmanServer) 与 Workstation (LanmanWorkstation)" : "Server (LanmanServer)";
        return new SecurityOperationResult(
            "Windows 共享服务",
            result.Success,
            result.Success
                ? $"已将 {services} 设为自动启动并启动。"
                : (string.IsNullOrWhiteSpace(result.Combined) ? "需要管理员权限启动共享服务。" : result.Combined.Trim()));
    }
}