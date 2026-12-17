using System.Text;
using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public static class AuditQueryService
{
    public static List<AuditEvent> Query(
        IEnumerable<AuditEvent> events,
        string? member = null,
        string? node = null,
        string? operation = null,
        string? keyword = null,
        string? confidence = null,
        bool includeReads = true,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        var query = events.AsEnumerable();
        if (!includeReads) query = query.Where(e => !e.IsRead);
        if (!string.IsNullOrWhiteSpace(member) && member != "全部")
            query = query.Where(e => e.MemberName.Equals(member, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(node) && node != "全部")
            query = query.Where(e => e.NodeId.Equals(node, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(operation) && operation != "全部")
            query = query.Where(e => e.Operation == operation);
        if (!string.IsNullOrWhiteSpace(confidence) && confidence != "全部")
            query = query.Where(e => e.Confidence == confidence);
        if (!string.IsNullOrWhiteSpace(keyword))
            query = query.Where(e => e.Path.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                                     e.MemberName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                                     e.Operation.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        if (from is not null) query = query.Where(e => e.Timestamp >= from.Value);
        if (to is not null) query = query.Where(e => e.Timestamp <= to.Value);
        return query.OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id).ToList();
    }

    public static string ExportCsv(IEnumerable<AuditEvent> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine("时间,成员,账号,来源电脑,事件ID,操作,文件路径,可信度,是否读取,进程,登录ID,来源IP,访问掩码,说明");
        foreach (var e in events)
        {
            sb.AppendLine(string.Join(",", new[]
            {
                Csv(Formatting.FullTime(e.Timestamp)),
                Csv(e.MemberName),
                Csv(e.Account),
                Csv(e.NodeId),
                e.EventId.ToString(),
                Csv(e.Operation),
                Csv(e.Path),
                Csv(e.Confidence),
                e.IsRead ? "是" : "否",
                Csv(e.ProcessName),
                Csv(e.LogonId),
                Csv(e.SourceIp),
                Csv(e.AccessMask),
                Csv(e.Note ?? string.Empty)
            }));
        }
        return sb.ToString();
    }

    public static void ExportCsvToFile(IEnumerable<AuditEvent> events, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, ExportCsv(events), new UTF8Encoding(true));
    }

    private static string Csv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }
}