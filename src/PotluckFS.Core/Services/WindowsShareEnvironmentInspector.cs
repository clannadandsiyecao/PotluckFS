#pragma warning disable CA1416 // 调用前已检查 OperatingSystem.IsWindows()
using System.Runtime.InteropServices;
using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

/// <summary>
/// 检查 PotluckFS 依赖的 Windows 原生共享前提：网络位置、SMB 服务、防火墙入站规则、
/// SMB2/3 状态、密码保护共享/Guest 与局域网发现入站规则。结果会合并进“检查与修复”，
/// 并遵循用户已有的忽略设置。所有探测均为只读；修复由 Windows 项目中的提权操作执行。
/// </summary>
public static class WindowsShareEnvironmentInspector
{
    public sealed record NetworkProfileInfo(string Name, string Category);

    private sealed class Snapshot
    {
        public bool Available;
        public string Error = string.Empty;
        public List<NetworkProfileInfo> Networks = new();
        public ServiceInfo Server = new();
        public ServiceInfo Workstation = new();
        public bool FirewallKnown;
        public bool FirewallPrivateOn;
        public bool FirewallDomainOn;
        public bool FirewallPublicOn;
        public bool SmbRulePrivate;
        public bool SmbRuleDomain;
        public bool DiscoveryRulePrivate;
        public bool DiscoveryRuleDomain;
        public bool GuestEnabled;
        public bool ForceGuest;
        public bool Smb2Disabled;
        public bool Smb1Enabled;
    }

    private sealed class ServiceInfo
    {
        public bool Exists;
        public bool Running;
        public int StartType;
    }

    private sealed class RuleInfo
    {
        public bool Enabled;
        public int Direction;
        public int Action;
        public int Protocol;
        public int Profiles;
        public string LocalPorts = string.Empty;
        public string RemoteAddresses = string.Empty;
    }

    private static readonly object CacheLock = new();
    private static Snapshot? _cached;
    private static DateTimeOffset _cachedAt;

    private static readonly Guid NetworkListManagerClsid = new("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStatusRunning = 4;
    private const uint UserAccountDisable = 0x0002;
    private const int RrfRtRegDword = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct UserInfo1
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Password;
        public uint PasswordAge;
        public uint Priv;
        [MarshalAs(UnmanagedType.LPWStr)] public string HomeDir;
        [MarshalAs(UnmanagedType.LPWStr)] public string Comment;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)] public string ScriptPath;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW")]
    private static extern int RegGetValue(IntPtr hkey, string subKey, string valueName, uint flags, out uint type, out uint data, ref uint dataSize);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserGetInfo(string? servername, string username, int level, out IntPtr bufptr);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    private static readonly IntPtr HKeyLocalMachine = new(unchecked((int)0x80000002));

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _cached = null;
            _cachedAt = default;
        }
    }

    public static List<CheckResult> Inspect(ClusterManifest manifest, DateTimeOffset now, bool forceRefresh = false)
    {
        var checks = new List<CheckResult>();
        if (!OperatingSystem.IsWindows()) return checks;

        Snapshot snapshot;
        lock (CacheLock)
        {
            if (forceRefresh || _cached is null || now - _cachedAt > TimeSpan.FromSeconds(8))
            {
                _cached = Collect();
                _cachedAt = now;
            }
            snapshot = _cached;
        }
        if (!snapshot.Available) return checks;

        var localNode = manifest.Nodes.FirstOrDefault(AppPaths.IsLocalNode);
        var localUnits = localNode is null
            ? new List<StorageUnit>()
            : manifest.Units.Where(u => u.OwnerNodeId == localNode.Id).ToList();
        var remoteUnits = localNode is null
            ? new List<StorageUnit>()
            : manifest.Units.Where(u => u.OwnerNodeId != localNode.Id).ToList();

        // 1. 网络位置：公用网络下 Windows 防火墙会拦截文件共享。
        var publicNets = snapshot.Networks.Where(n => n.Category == "公用网络").Select(n => n.Name).ToList();
        var privateNets = snapshot.Networks.Where(n => n.Category != "公用网络").Select(n => n.Name).ToList();
        if (snapshot.Networks.Count == 0)
        {
            checks.Add(new CheckResult
            {
                Key = "win-profile",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Warning,
                Title = "Windows 网络位置",
                Detail = "未检测到已连接的网络；请确认电脑已连接局域网或可信 VPN 后再共享。",
                Fixable = false,
                Suggestion = "共享依赖局域网连接；连接后点击“重新检查”。",
                CheckedAt = now
            });
        }
        else if (publicNets.Count > 0)
        {
            var allPublic = privateNets.Count == 0;
            // Get-NetConnectionProfile / Set-NetConnectionProfile 从 Windows 8 才提供；Windows 7 只能提示手动改网络位置。
            var canAutoSetNetwork = OperatingSystem.IsWindowsVersionAtLeast(6, 2);
            checks.Add(new CheckResult
            {
                Key = "win-profile",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Warning,
                Title = "Windows 网络位置为“公用网络”（可选优化）",
                Detail = $"已连接网络处于公用网络：{string.Join("、", publicNets)}。Windows 默认按公用网络限制文件共享；如果其他电脑已经能正常打开共享，可忽略此项" +
                         (allPublic ? string.Empty : $"；专用/域网络：{string.Join("、", privateNets)}"),
                Fixable = canAutoSetNetwork,
                FixAction = canAutoSetNetwork ? "fix-win-profile" : string.Empty,
                Suggestion = canAutoSetNetwork
                    ? "仅在家/办公室/可信 VPN 点击“修复”，把当前公用网络改为专用网络；在公共 Wi-Fi 请点“忽略”，不要修改。"
                    : "Windows 7 无法自动修改网络位置：请在“控制面板 → 网络和共享中心”把当前网络设为家庭/工作网络，并允许文件和打印机共享；公共 Wi-Fi 请保持公用。",
                CheckedAt = now
            });
        }
        else
        {
            checks.Add(new CheckResult
            {
                Key = "win-profile",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Ok,
                Title = "Windows 网络位置",
                Detail = $"当前网络均为专用/域网络：{string.Join("、", privateNets)}，Windows 允许文件共享",
                CheckedAt = now
            });
        }

        // 2. 共享服务端：只有本机存放了共享文件夹才需要 Server 服务。
        if (localUnits.Count > 0)
        {
            var serverOk = snapshot.Server.Exists && snapshot.Server.Running && snapshot.Server.StartType != 4;
            checks.Add(new CheckResult
            {
                Key = "win-server",
                Category = "Windows 共享环境",
                Severity = serverOk ? CheckSeverity.Ok : CheckSeverity.Error,
                Title = "Windows Server 服务（共享服务端）",
                Detail = serverOk
                    ? "Server (LanmanServer) 正在运行并随系统自动启动；关闭 PotluckFS 或重启电脑后，Windows 仍会继续提供已发布的共享"
                    : snapshot.Server.Exists
                        ? $"Server (LanmanServer) 未正常运行或启动类型为“禁用”（当前：{(snapshot.Server.Running ? "运行中" : "未运行")}，启动类型：{DescribeStartType(snapshot.Server.StartType)}）；其他电脑无法访问本机共享"
                        : "找不到 Windows Server (LanmanServer) 服务；文件共享组件可能被精简或禁用",
                Fixable = !serverOk && snapshot.Server.Exists,
                FixAction = !serverOk && snapshot.Server.Exists ? "fix-win-services" : string.Empty,
                Suggestion = !serverOk && snapshot.Server.Exists ? "修复会把 Server 服务设为自动启动并立即启动（需要管理员权限）。" : (!serverOk ? "请在 Windows“启用或关闭 Windows 功能”中启用 SMB 文件共享支持。" : string.Empty),
                CheckedAt = now
            });
        }

        // 3. 客户端服务：本机需要访问其他电脑上的目录时才需要 Workstation 服务。
        if (remoteUnits.Count > 0)
        {
            var wsOk = snapshot.Workstation.Exists && snapshot.Workstation.Running && snapshot.Workstation.StartType != 4;
            checks.Add(new CheckResult
            {
                Key = "win-workstation",
                Category = "Windows 共享环境",
                Severity = wsOk ? CheckSeverity.Ok : CheckSeverity.Error,
                Title = "Windows Workstation 服务（共享客户端）",
                Detail = wsOk
                    ? "Workstation (LanmanWorkstation) 正在运行；可以访问其他电脑上的共享目录"
                    : snapshot.Workstation.Exists
                        ? $"Workstation (LanmanWorkstation) 未正常运行或启动类型为“禁用”（当前：{(snapshot.Workstation.Running ? "运行中" : "未运行")}，启动类型：{DescribeStartType(snapshot.Workstation.StartType)}）；本机无法打开其他电脑的共享"
                        : "找不到 Windows Workstation (LanmanWorkstation) 服务",
                Fixable = !wsOk && snapshot.Workstation.Exists,
                FixAction = !wsOk && snapshot.Workstation.Exists ? "fix-win-services" : string.Empty,
                Suggestion = !wsOk && snapshot.Workstation.Exists ? "修复会把 Workstation 服务设为自动启动并立即启动（需要管理员权限）。" : (!wsOk ? "请检查系统 SMB 客户端组件是否被禁用。" : string.Empty),
                CheckedAt = now
            });
        }

        // 4. 防火墙：只要求专用/域网络存在允许 TCP 445 的入站规则。
        if (snapshot.FirewallKnown)
        {
            var missingProfiles = new List<string>();
            if (snapshot.FirewallPrivateOn && !snapshot.SmbRulePrivate) missingProfiles.Add("专用网络");
            if (snapshot.FirewallDomainOn && !snapshot.SmbRuleDomain) missingProfiles.Add("域网络");
            var discoveryMissing = manifest.Settings.DiscoveryEnabled
                && ((snapshot.FirewallPrivateOn && !snapshot.DiscoveryRulePrivate)
                    || (snapshot.FirewallDomainOn && !snapshot.DiscoveryRuleDomain));
            if (!snapshot.FirewallPrivateOn && !snapshot.FirewallDomainOn)
            {
                checks.Add(new CheckResult
                {
                    Key = "win-firewall",
                    Category = "Windows 共享环境",
                    Severity = CheckSeverity.Warning,
                    Title = "Windows 防火墙在专用/域网络下已关闭",
                    Detail = "专用/域网络的 Windows 防火墙已关闭；共享虽然能访问，但电脑防护明显降低，不建议关闭防火墙。",
                    Fixable = false,
                    Suggestion = "请在 Windows 安全中心重新开启防火墙；本软件不会替你关闭防火墙，也不会自动修改全局防火墙开关。",
                    CheckedAt = now
                });
            }
            else if (missingProfiles.Count > 0)
            {
                bool currentPrivate = snapshot.Networks.Any(n => n.Category != "公用网络");
                checks.Add(new CheckResult
                {
                    Key = "win-firewall",
                    Category = "Windows 共享环境",
                    Severity = currentPrivate ? CheckSeverity.Error : CheckSeverity.Warning,
                    Title = "Windows 防火墙未放行文件共享（TCP 445）",
                    Detail = $"防火墙已开启，但{string.Join("、", missingProfiles)}缺少允许 TCP 445 入站的规则；其他电脑的 SMB 连接可能被拦截",
                    Fixable = true,
                    FixAction = "fix-win-firewall",
                    Suggestion = "修复只添加专用/域网络、本地子网的入站规则（TCP 445；开启发现时同时放行 UDP 45889），不对公用网络开放。",
                    CheckedAt = now
                });
            }
            else if (discoveryMissing)
            {
                checks.Add(new CheckResult
                {
                    Key = "win-firewall",
                    Category = "Windows 共享环境",
                    Severity = CheckSeverity.Warning,
                    Title = "局域网发现端口未放行（可选）",
                    Detail = "文件共享 TCP 445 已放行；但已开启局域网发现，专用/域网络缺少 UDP 45889 入站规则，其他电脑可能搜不到本机共享（直接访问共享不受影响）",
                    Fixable = true,
                    FixAction = "fix-win-firewall",
                    Suggestion = "修复只添加仅限专用/域网络、本地子网的 UDP 45889 入站规则（同时确保 TCP 445 存在）；不需要加入码搜索时也可忽略。",
                    CheckedAt = now
                });
            }
            else
            {
                checks.Add(new CheckResult
                {
                    Key = "win-firewall",
                    Category = "Windows 共享环境",
                    Severity = CheckSeverity.Ok,
                    Title = "Windows 防火墙",
                    Detail = "已开启的专用/域网络均已放行 TCP 445 文件共享" + (manifest.Settings.DiscoveryEnabled ? "与 UDP 45889 发现" : string.Empty) + "，防火墙保持开启",
                    CheckedAt = now
                });
            }
        }
        else
        {
            checks.Add(new CheckResult
            {
                Key = "win-firewall",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Warning,
                Title = "无法读取 Windows 防火墙状态",
                Detail = "当前环境无法读取 Windows 防火墙规则；如果其他电脑无法访问共享，请手动确认“文件和打印机共享”在专用网络已允许。",
                Fixable = false,
                Suggestion = "可在 Windows 安全中心 → 防火墙和网络保护中检查；或在本机管理员 PowerShell 检查规则。",
                CheckedAt = now
            });
        }

        // 6. SMB 协议：SMB2/3 是 Win7/10/11 互访基础；不引导开启不安全的 SMB1/Guest。
        if (snapshot.Smb2Disabled)
        {
            checks.Add(new CheckResult
            {
                Key = "win-smb",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Error,
                Title = "SMB2/3 协议被禁用",
                Detail = "Windows 的 SMB2 服务端被禁用，Win10/11（以及多数 Win7）无法正常访问共享",
                Fixable = false,
                Suggestion = "以管理员启动 PowerShell 执行：Set-SmbServerConfiguration -EnableSMB2Protocol $true，然后重启 Server 服务。",
                CheckedAt = now
            });
        }
        else if (snapshot.Smb1Enabled)
        {
            checks.Add(new CheckResult
            {
                Key = "win-smb",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Warning,
                Title = "检测到不安全的 SMB1 已启用",
                Detail = "SMB1 协议已启用（老旧且不安全）；PotluckFS 与 Win7/10/11 使用 SMB2/3，不需要开启 SMB1",
                Fixable = false,
                Suggestion = "如无老旧 NAS/打印机依赖，建议在“启用或关闭 Windows 功能”中关闭 SMB 1.0/CIFS 文件共享支持。",
                CheckedAt = now
            });
        }
        else
        {
            checks.Add(new CheckResult
            {
                Key = "win-smb",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Ok,
                Title = "SMB 协议",
                Detail = "SMB2/3 默认可用，未检测到用于兼容的 SMB1 开启（更安全；Win7/10/11 通过账号密码访问）",
                CheckedAt = now
            });
        }

        // 7. 密码保护共享 / Guest：不启用匿名访问。
        if (snapshot.GuestEnabled || snapshot.ForceGuest)
        {
            checks.Add(new CheckResult
            {
                Key = "win-guest",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Warning,
                Title = "来宾（Guest）共享设置已启用",
                Detail = snapshot.GuestEnabled
                    ? "Windows 的 Guest 账号处于启用状态；局域网设备可能以来宾身份访问共享，安全性降低"
                    : "Windows 设置为“仅来宾”共享验证模式（forceguest=1）；局域网设备可能以来宾身份访问共享",
                Fixable = false,
                Suggestion = "建议在“计算机管理 → 本地用户和组”中禁用 Guest，并保持“密码保护的共享”开启；如其他老设备依赖 Guest，可忽略此提醒。",
                CheckedAt = now
            });
        }
        else
        {
            checks.Add(new CheckResult
            {
                Key = "win-guest",
                Category = "Windows 共享环境",
                Severity = CheckSeverity.Ok,
                Title = "密码保护的共享",
                Detail = "Guest 账号未启用、未设置“仅来宾”验证；其他电脑必须提供 Windows 账号密码才能访问共享",
                CheckedAt = now
            });
        }

        return checks;
    }

    private static string DescribeStartType(int startType) => startType switch
    {
        2 => "自动",
        3 => "手动",
        4 => "禁用",
        0 => "引导启动",
        1 => "系统启动",
        _ => "未知"
    };

    private static Snapshot Collect()
    {
        var snapshot = new Snapshot();
        try
        {
            snapshot.Networks = ReadConnectedNetworks();
            snapshot.Server = ReadService("LanmanServer");
            snapshot.Workstation = ReadService("LanmanWorkstation");
            snapshot.FirewallKnown = ReadFirewall(snapshot);
            snapshot.GuestEnabled = ReadGuestEnabled();
            snapshot.ForceGuest = ReadRegDword(@"SYSTEM\CurrentControlSet\Control\Lsa", "forceguest") == 1;
            snapshot.Smb2Disabled = ReadRegDword(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB2") == 0;
            snapshot.Smb1Enabled = ReadRegDword(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1") == 1
                                   || ReadRegDword(@"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "SMB1") == 1;
            snapshot.Available = true;
        }
        catch (Exception ex)
        {
            snapshot.Available = false;
            snapshot.Error = ex.Message;
        }
        return snapshot;
    }

    private static List<NetworkProfileInfo> ReadConnectedNetworks()
    {
        var list = new List<NetworkProfileInfo>();
        object? nlm = null;
        object? collection = null;
        try
        {
            var type = Type.GetTypeFromCLSID(NetworkListManagerClsid);
            if (type is null) return list;
            nlm = Activator.CreateInstance(type);
            if (nlm is null) return list;
            dynamic manager = nlm;
            // NLM_ENUM_NETWORK_CONNECTED = 1
            collection = manager.GetNetworks(1);
            if (collection is System.Collections.IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    try
                    {
                        dynamic net = item;
                        string name = net.GetName();
                        int category = net.GetCategory();
                        string label = category switch
                        {
                            1 => "专用网络",
                            2 => "域网络",
                            _ => "公用网络"
                        };
                        list.Add(new NetworkProfileInfo(name, label));
                        if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
                    }
                    catch
                    {
                        // 单个网络读取失败不影响其余网络判断。
                    }
                }
            }
        }
        catch
        {
            // 无法读取网络位置时返回空，界面会提示未检测到网络。
        }
        finally
        {
            if (collection is not null && Marshal.IsComObject(collection))
            {
                try { Marshal.ReleaseComObject(collection); } catch { }
            }
            if (nlm is not null && Marshal.IsComObject(nlm))
            {
                try { Marshal.ReleaseComObject(nlm); } catch { }
            }
        }
        return list;
    }

    private static ServiceInfo ReadService(string name)
    {
        var info = new ServiceInfo();
        info.StartType = ReadRegDword($@"SYSTEM\CurrentControlSet\Services\{name}", "Start");
        var scm = OpenSCManager(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero) return info;
        try
        {
            var service = OpenService(scm, name, ServiceQueryStatus);
            if (service == IntPtr.Zero) return info;
            try
            {
                info.Exists = true;
                if (QueryServiceStatus(service, out var status))
                    info.Running = status.CurrentState == ServiceStatusRunning;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
        return info;
    }

    private static bool ReadFirewall(Snapshot snapshot)
    {
        object? policy = null;
        object? rules = null;
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type is null) return false;
            policy = Activator.CreateInstance(type);
            if (policy is null) return false;
            dynamic fw = policy;
            snapshot.FirewallPrivateOn = fw.FirewallEnabled(2);
            snapshot.FirewallDomainOn = fw.FirewallEnabled(1);
            snapshot.FirewallPublicOn = fw.FirewallEnabled(4);
            rules = fw.Rules;
            if (rules is not System.Collections.IEnumerable enumerable) return true;
            var interesting = new List<RuleInfo>();
            foreach (var item in enumerable)
            {
                try
                {
                    dynamic rule = item;
                    bool enabled = rule.Enabled;
                    int direction = rule.Direction;
                    if (!enabled || direction != 1) continue; // 只看启用的入站规则
                    int action = rule.Action;
                    if (action != 1) continue; // 只看允许规则
                    int protocol = rule.Protocol;
                    if (protocol != 6 && protocol != 17) continue;
                    string localPorts = rule.LocalPorts ?? string.Empty;
                    if (!IsRelevantPort(protocol, localPorts)) continue;
                    interesting.Add(new RuleInfo
                    {
                        Enabled = enabled,
                        Direction = direction,
                        Action = action,
                        Protocol = protocol,
                        Profiles = rule.Profiles,
                        LocalPorts = localPorts,
                        RemoteAddresses = rule.RemoteAddresses ?? string.Empty
                    });
                }
                catch
                {
                    // 个别规则属性不可读时跳过。
                }
            }
            const int domainBit = 1;
            const int privateBit = 2;
            foreach (var rule in interesting)
            {
                if (!IsLanScoped(rule.RemoteAddresses)) continue;
                if (rule.Protocol == 6 && PortListContains(rule.LocalPorts, 445))
                {
                    if ((rule.Profiles & privateBit) != 0) snapshot.SmbRulePrivate = true;
                    if ((rule.Profiles & domainBit) != 0) snapshot.SmbRuleDomain = true;
                }
                else if (rule.Protocol == 17 && PortListContains(rule.LocalPorts, 45889))
                {
                    if ((rule.Profiles & privateBit) != 0) snapshot.DiscoveryRulePrivate = true;
                    if ((rule.Profiles & domainBit) != 0) snapshot.DiscoveryRuleDomain = true;
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (rules is not null && Marshal.IsComObject(rules))
            {
                try { Marshal.ReleaseComObject(rules); } catch { }
            }
            if (policy is not null && Marshal.IsComObject(policy))
            {
                try { Marshal.ReleaseComObject(policy); } catch { }
            }
        }
    }

    private static bool IsRelevantPort(int protocol, string localPorts)
    {
        if (string.IsNullOrWhiteSpace(localPorts)) return false;
        // 必须明确包含 445/45889（或覆盖该端口的范围）；不能把某个程序的“所有端口”规则误当成文件共享已放行。
        if (protocol == 6) return PortListContains(localPorts, 445);
        if (protocol == 17) return PortListContains(localPorts, 45889);
        return false;
    }

    private static bool PortListContains(string localPorts, int port)
    {
        foreach (var raw in localPorts.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim();
            if (int.TryParse(part, out var n) && n == port) return true;
            var dash = part.IndexOf('-');
            if (dash > 0
                && int.TryParse(part[..dash].Trim(), out var from)
                && int.TryParse(part[(dash + 1)..].Trim(), out var to)
                && port >= from && port <= to) return true;
        }
        return false;
    }

    private static bool IsLanScoped(string remoteAddresses)
    {
        if (string.IsNullOrWhiteSpace(remoteAddresses)) return false;
        var text = remoteAddresses.Trim();
        // 新版系统返回 LocalSubnet / *；部分环境会本地化，包含 localsubnet 也视为仅本地子网。
        if (text == "*" || text.Equals("Any", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.Contains("LocalSubnet", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool ReadGuestEnabled()
    {
        IntPtr buf = IntPtr.Zero;
        try
        {
            if (NetUserGetInfo(null, "Guest", 1, out buf) != 0 || buf == IntPtr.Zero) return false;
            var info = Marshal.PtrToStructure<UserInfo1>(buf);
            return (info.Flags & UserAccountDisable) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (buf != IntPtr.Zero) NetApiBufferFree(buf);
        }
    }

    private static int ReadRegDword(string subKey, string valueName)
    {
        uint type;
        uint data;
        uint size = sizeof(uint);
        try
        {
            var rc = RegGetValue(HKeyLocalMachine, subKey, valueName, RrfRtRegDword, out type, out data, ref size);
            return rc == 0 ? unchecked((int)data) : -1;
        }
        catch
        {
            return -1;
        }
    }
}