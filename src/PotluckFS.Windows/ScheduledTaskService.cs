namespace PotluckFS.Windows;

public sealed record ScheduledTaskResult(string TaskName, bool Success, string Detail);

public static class ScheduledTaskService
{
    public const string TaskRoot = "PotluckFS";

    public static ScheduledTaskResult RegisterLoginTask(string taskSuffix, string exePath, string arguments, bool highest = false)
    {
        var taskName = $"{TaskRoot}\\{taskSuffix}";
        var tr = $"\"{exePath}\" {arguments}";
        var args = new List<string> { "/Create", "/F", "/TN", taskName, "/TR", tr, "/SC", "ONLOGON", "/RL", highest ? "HIGHEST" : "LIMITED" };
        var result = WindowsProcess.Run("schtasks.exe", args);
        return new ScheduledTaskResult(taskName, result.Success, result.Success ? "登录触发任务已注册。" : result.Combined.Trim());
    }

    public static ScheduledTaskResult RegisterDailyTask(string taskSuffix, string exePath, string arguments, int hour, bool highest = true)
    {
        var taskName = $"{TaskRoot}\\{taskSuffix}";
        var tr = $"\"{exePath}\" {arguments}";
        var time = $"{Math.Clamp(hour, 0, 23):00}:00";
        var args = new List<string> { "/Create", "/F", "/TN", taskName, "/TR", tr, "/SC", "DAILY", "/ST", time, "/RL", highest ? "HIGHEST" : "LIMITED" };
        var result = WindowsProcess.Run("schtasks.exe", args);
        return new ScheduledTaskResult(taskName, result.Success, result.Success ? $"每日 {time} 任务已注册。" : result.Combined.Trim());
    }

    public static ScheduledTaskResult RegisterMinuteTask(string taskSuffix, string exePath, string arguments, int everyMinutes = 5, bool highest = true)
    {
        var taskName = $"{TaskRoot}\\{taskSuffix}";
        var tr = $"\"{exePath}\" {arguments}";
        var args = new List<string> { "/Create", "/F", "/TN", taskName, "/TR", tr, "/SC", "MINUTE", "/MO", Math.Max(1, everyMinutes).ToString(), "/RL", highest ? "HIGHEST" : "LIMITED" };
        var result = WindowsProcess.Run("schtasks.exe", args);
        return new ScheduledTaskResult(taskName, result.Success, result.Success ? $"每 {everyMinutes} 分钟任务已注册。" : result.Combined.Trim());
    }

    public static ScheduledTaskResult DeleteTask(string taskSuffix)
    {
        var taskName = $"{TaskRoot}\\{taskSuffix}";
        var result = WindowsProcess.Run("schtasks.exe", new[] { "/Delete", "/F", "/TN", taskName });
        return new ScheduledTaskResult(taskName, result.Success, result.Success ? "任务已删除。" : result.Combined.Trim());
    }

    public static bool TaskExists(string taskSuffix)
    {
        var result = WindowsProcess.Run("schtasks.exe", new[] { "/Query", "/TN", $"{TaskRoot}\\{taskSuffix}" });
        return result.Success;
    }

    public static bool IsTrayAutoStartEnabled() => TaskExists("Tray");

    public static List<ScheduledTaskResult> RegisterCoreTasks(string exePath, int backupHour = 2, int auditArchiveHour = 1,
        bool includeSync = true, bool includeBackup = true, bool includeArchive = true, bool includeCleanup = false)
    {
        var results = new List<ScheduledTaskResult>();
        if (includeSync) results.Add(RegisterMinuteTask("Sync", exePath, "--task sync", 5));
        if (includeBackup) results.Add(RegisterDailyTask("Backup", exePath, "--task backup", backupHour));
        if (includeArchive) results.Add(RegisterDailyTask("AuditArchive", exePath, "--task audit-archive", auditArchiveHour));
        if (includeCleanup) results.Add(RegisterDailyTask("Cleanup", exePath, "--task cleanup", 3));
        if (results.Count == 0) results.Add(new ScheduledTaskResult($"{TaskRoot}\\（未选择）", false, "未选择任何计划任务，未注册。"));
        return results;
    }
}