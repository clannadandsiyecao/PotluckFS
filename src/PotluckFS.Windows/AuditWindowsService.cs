using System.Text.Json;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public static class AuditWindowsService
{
    public static (List<AuditEvent> Events, string Message) QuerySecurityLog(int maxEvents = 100)
    {
        var script = $@"
$ErrorActionPreference = 'SilentlyContinue'
$events = Get-WinEvent -FilterHashtable @{{LogName='Security'; Id=4663,4660,4670,5145}} -MaxEvents {Math.Clamp(maxEvents, 1, 500)}
if (-not $events) {{ Write-Output '[]'; exit 0 }}
$result = foreach ($e in $events) {{
    try {{
        $xml = [xml]$e.ToXml()
        $data = @{{}}
        foreach ($item in $xml.Event.EventData.Data) {{
            if ($item.Name) {{ $data[[string]$item.Name] = [string]$item.'#text' }}
        }}
        [pscustomobject]@{{
            Time = $e.TimeCreated.ToString('o')
            Id = [int]$e.Id
            User = [string]$data['SubjectUserName']
            Path = [string]$data['ObjectName']
            Process = [string]$data['ProcessName']
            LogonId = [string]$data['SubjectLogonId']
            Ip = [string]$data['IpAddress']
            Access = if ($data.ContainsKey('AccessList')) {{ [string]$data['AccessList'] }} else {{ [string]$data['AccessMask'] }}
            Node = $env:COMPUTERNAME
            Raw = $e.ToXml()
        }}
    }} catch {{}}
}}
$result | ConvertTo-Json -Depth 3 -Compress
";
        var result = WindowsProcess.RunPowerShell(script, 30000);
        if (!result.Success && string.IsNullOrWhiteSpace(result.StdOut))
            return (new List<AuditEvent>(), "无法读取 Windows 安全日志：" + result.StdErr.Trim());

        var events = new List<AuditEvent>();
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(result.StdOut) ? "[]" : result.StdOut.Trim());
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in doc.RootElement.EnumerateArray()) events.Add(Parse(element));
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                events.Add(Parse(doc.RootElement));
            }
        }
        catch (JsonException ex)
        {
            return (events, "解析安全日志失败：" + ex.Message);
        }

        return events.Count == 0
            ? (events, "未读取到匹配事件：可能尚未开启审核策略、日志已轮转，或当前账号无权读取安全日志。")
            : (events, $"已读取 {events.Count} 条 Windows 安全日志原始事件。");
    }

    private static AuditEvent Parse(JsonElement e)
    {
        var timeText = e.TryGetProperty("Time", out var t) ? t.GetString() : null;
        DateTimeOffset.TryParse(timeText, out var time);
        var eventId = e.TryGetProperty("Id", out var idEl) && idEl.TryGetInt32(out var id) ? id : 4663;
        var access = e.TryGetProperty("Access", out var a) ? a.GetString() ?? string.Empty : string.Empty;
        var operation = eventId switch
        {
            4660 => "删除",
            4670 => "改权限",
            5145 => "访问",
            _ => access.Contains("0x2", StringComparison.OrdinalIgnoreCase) || access.Contains("0x4", StringComparison.OrdinalIgnoreCase) || access.Contains("Write", StringComparison.OrdinalIgnoreCase)
                ? "修改"
                : "读取"
        };
        var user = e.TryGetProperty("User", out var u) ? u.GetString() ?? string.Empty : string.Empty;
        return new AuditEvent
        {
            Timestamp = time == default ? DateTimeOffset.Now : time,
            MemberName = string.IsNullOrWhiteSpace(user) ? "未知" : user,
            Account = user,
            NodeId = e.TryGetProperty("Node", out var n) ? n.GetString() ?? "" : "",
            EventId = eventId,
            Operation = operation,
            Path = e.TryGetProperty("Path", out var p) ? p.GetString() ?? "" : "",
            Confidence = "确定",
            IsRead = operation is "读取" or "访问",
            ProcessName = e.TryGetProperty("Process", out var pr) ? pr.GetString() ?? "" : "",
            LogonId = e.TryGetProperty("LogonId", out var l) ? l.GetString() ?? "" : "",
            SourceIp = e.TryGetProperty("Ip", out var ip) ? ip.GetString() ?? "" : "",
            AccessMask = access,
            RawXml = e.TryGetProperty("Raw", out var raw) ? raw.GetString() : null,
            Note = "来自本机 Windows 安全日志原始事件（4663/4660/4670/5145）。"
        };
    }
}