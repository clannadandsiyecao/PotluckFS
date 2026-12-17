using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public static class Formatting
{
    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return index == 0 ? $"{value:0} {units[index]}" : $"{value:0.#} {units[index]}";
    }

    public static string Time(DateTimeOffset? time)
    {
        if (time is null) return "—";
        var local = time.Value.ToLocalTime();
        var now = DateTimeOffset.Now;
        if (local.Date == now.Date) return local.ToString("HH:mm");
        if (local.Date == now.Date.AddDays(-1)) return "昨天 " + local.ToString("HH:mm");
        return local.ToString("MM-dd HH:mm");
    }

    public static string FullTime(DateTimeOffset? time) =>
        time is null ? "—" : time.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    public static string Access(AccessLevel access) => access switch
    {
        AccessLevel.Manage => "管理",
        AccessLevel.Edit => "编辑",
        AccessLevel.ReadOnly => "只读",
        _ => "禁止"
    };

    public static string Role(Models.MemberRole role) => role switch
    {
        Models.MemberRole.Master => "主用户",
        Models.MemberRole.DeputyAdmin => "副管理员",
        _ => "成员"
    };

    public static string MigrationState(Models.MigrationState state) => state switch
    {
        Models.MigrationState.Draft => "草稿",
        Models.MigrationState.Preflight => "预检中",
        Models.MigrationState.Locking => "只读锁定",
        Models.MigrationState.Copying => "复制中",
        Models.MigrationState.Verifying => "校验中",
        Models.MigrationState.Copied => "已复制校验（未切换）",
        Models.MigrationState.Configuring => "配置目标",
        Models.MigrationState.Switching => "切换映射",
        Models.MigrationState.VerifyingAccess => "验证访问",
        Models.MigrationState.AwaitingRelease => "等待释放",
        Models.MigrationState.Completed => "已完成",
        Models.MigrationState.Failed => "失败",
        Models.MigrationState.RollingBack => "回滚中",
        Models.MigrationState.RolledBack => "已回滚",
        _ => state.ToString()
    };

    public static string Operation(int eventId, string? accessMask = null)
    {
        return eventId switch
        {
            4660 => "删除",
            4670 => "改权限",
            4663 => "修改",
            5145 => "访问",
            _ => "操作"
        };
    }
}