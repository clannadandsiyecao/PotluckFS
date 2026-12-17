using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed class DiscoveryProbe
{
    public string Protocol { get; set; } = DiscoveryService.Protocol;
    public string Request { get; set; } = "probe";
    public string JoinCode { get; set; } = string.Empty;
    public string ClusterId { get; set; } = string.Empty;
    public string RequestId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string NodeName { get; set; } = string.Empty;
    public string WindowsAccount { get; set; } = string.Empty;
}

public sealed class DiscoveryAnnouncement
{
    public string Protocol { get; set; } = DiscoveryService.Protocol;
    public string ClusterId { get; set; } = string.Empty;
    public string ShareName { get; set; } = string.Empty;
    public string MasterDisplayName { get; set; } = string.Empty;
    public string MasterHostName { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
}

public sealed class DiscoveryResponse
{
    public string Protocol { get; set; } = DiscoveryService.Protocol;
    public bool Ok { get; set; }
    public string Message { get; set; } = string.Empty;
    public DiscoveryAnnouncement? Announcement { get; set; }
    public string PackageJson { get; set; } = string.Empty;
    public string RequestId { get; set; } = string.Empty;
    public string RequestStatus { get; set; } = string.Empty;
    public string MemberId { get; set; } = string.Empty;
    public string NodeName { get; set; } = string.Empty;
}

/// <summary>主用户端局域网发现应答器：只在开启发现且本机为主节点时响应。</summary>
public sealed class DiscoveryResponder : IDisposable
{
    private readonly List<UdpClient> _listeners = new();
    private readonly Func<IEnumerable<ClusterManifest>> _manifestsProvider;
    private readonly Func<DiscoveryProbe, IPAddress, DiscoveryResponse?>? _joinHandler;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _loops = new();

    public DiscoveryResponder(Func<ClusterManifest?> manifestProvider, int port = DiscoveryService.Port)
        : this(() => manifestProvider() is { } m ? new[] { m } : Array.Empty<ClusterManifest>(), null, port)
    {
    }

    public DiscoveryResponder(Func<IEnumerable<ClusterManifest>> manifestsProvider, int port = DiscoveryService.Port)
        : this(manifestsProvider, null, port)
    {
    }

    public DiscoveryResponder(Func<IEnumerable<ClusterManifest>> manifestsProvider,
        Func<DiscoveryProbe, IPAddress, DiscoveryResponse?>? joinHandler, int port = DiscoveryService.Port)
    {
        _manifestsProvider = manifestsProvider;
        _joinHandler = joinHandler;
        // 每个本机 IPv4 地址单独绑定并回包，确保应答源地址就是收到请求的那块网卡。
        // 否则同时装有 Radmin VPN 等虚拟网卡时，Windows 可能用虚拟网卡地址回包，局域网电脑无法回连。
        foreach (var ip in DiscoveryService.GetLocalIPv4Addresses())
        {
            try
            {
                var udp = new UdpClient();
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(ip, port));
                udp.EnableBroadcast = true;
                _listeners.Add(udp);
            }
            catch
            {
                // 某块网卡绑定失败不应阻止其他网卡监听。
            }
        }
        if (_listeners.Count == 0)
        {
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            udp.EnableBroadcast = true;
            _listeners.Add(udp);
        }
    }

    public void Start()
    {
        if (_loops.Count > 0) return;
        foreach (var udp in _listeners) _loops.Add(Task.Run(() => LoopAsync(udp, _cts.Token)));
    }

    private async Task LoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var received = await udp.ReceiveAsync(ct);
                var text = Encoding.UTF8.GetString(received.Buffer);
                var probe = JsonSerializer.Deserialize<DiscoveryProbe>(text);
                if (probe is null || !string.Equals(probe.Protocol, DiscoveryService.Protocol, StringComparison.Ordinal)) continue;

                if ((string.Equals(probe.Request, "join-request", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(probe.Request, "join-status", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(probe.Request, "presence", StringComparison.OrdinalIgnoreCase))
                    && _joinHandler is not null)
                {
                    var joinResponse = _joinHandler(probe, received.RemoteEndPoint.Address);
                    if (joinResponse is null) continue;
                    var joinBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(joinResponse));
                    await udp.SendAsync(joinBytes, joinBytes.Length, received.RemoteEndPoint);
                    continue;
                }

                var responses = BuildResponses(probe).ToList();
                if (responses.Count == 0) continue;
                foreach (var response in responses)
                {
                    var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response));
                    await udp.SendAsync(bytes, bytes.Length, received.RemoteEndPoint);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { /* 单个坏包不影响后续应答 */ }
        }
    }

    private IEnumerable<DiscoveryResponse> BuildResponses(DiscoveryProbe probe)
    {
        IEnumerable<ClusterManifest> source;
        try { source = _manifestsProvider() ?? Array.Empty<ClusterManifest>(); }
        catch { yield break; }

        var eligible = new List<(ClusterManifest Manifest, DiscoveryAnnouncement Announcement)>();
        foreach (var manifest in source)
        {
            if (manifest is null || manifest.IsDemo || !manifest.Settings.DiscoveryEnabled) continue;
            var master = ManifestService.GetMaster(manifest);
            if (master is null) continue;
            var masterNode = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
            if (masterNode is null || !AppPaths.IsLocalNode(masterNode)) continue;
            eligible.Add((manifest, new DiscoveryAnnouncement
            {
                ClusterId = manifest.ClusterId,
                ShareName = manifest.ShareName,
                MasterDisplayName = master.DisplayName,
                MasterHostName = string.IsNullOrWhiteSpace(masterNode.HostName) ? Environment.MachineName : masterNode.HostName,
                Fingerprint = manifest.ClusterId.Length >= 8 ? manifest.ClusterId[..8] : manifest.ClusterId
            }));
        }
        if (eligible.Count == 0) yield break;

        if (string.Equals(probe.Request, "probe", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var item in eligible)
                yield return new DiscoveryResponse { Ok = true, Announcement = item.Announcement };
            yield break;
        }

        if (string.Equals(probe.Request, "fetch", StringComparison.OrdinalIgnoreCase))
        {
            var code = probe.JoinCode?.Trim() ?? string.Empty;
            var clusterId = probe.ClusterId?.Trim() ?? string.Empty;
            ClusterManifest? target = null;
            if (!string.IsNullOrWhiteSpace(clusterId))
                target = eligible.FirstOrDefault(x => string.Equals(x.Manifest.ClusterId, clusterId, StringComparison.OrdinalIgnoreCase)).Manifest;
            else
                // 兼容旧客户端：没带 ClusterId 时按加入码匹配唯一共享，避免本机多套共享时选错。
                target = eligible.FirstOrDefault(x => string.Equals(x.Manifest.Settings.JoinCode?.Trim(), code, StringComparison.Ordinal)).Manifest
                         ?? eligible[0].Manifest;
            if (target is null)
            {
                yield return new DiscoveryResponse { Ok = false, Message = "找不到对应的共享，可能该共享未开启局域网发现或当前不是主用户电脑。" };
                yield break;
            }
            var info = eligible.First(x => ReferenceEquals(x.Manifest, target));
            var expected = target.Settings.JoinCode?.Trim() ?? string.Empty;
            if (expected.Length != 6 || !string.Equals(expected, code, StringComparison.Ordinal))
            {
                yield return new DiscoveryResponse { Ok = false, Message = "加入码不正确。请查看主用户电脑“设置 → 局域网发现与加入码”中的 6 位加入码。" };
                yield break;
            }
            yield return new DiscoveryResponse
            {
                Ok = true,
                Announcement = info.Announcement,
                PackageJson = JoinPackageService.Export(target)
            };
        }
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        foreach (var udp in _listeners) { try { udp.Dispose(); } catch { } }
        try { Task.WaitAll(_loops.ToArray(), 500); } catch { }
        _cts.Dispose();
    }
}

public static class DiscoveryService
{
    public const string Protocol = "potluckfs-discovery-v1";
    public const int Port = 45889;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>枚举参与局域网发现的本机 IPv4 地址（排除回环与 169.254 自动私有地址）。</summary>
    public static List<IPAddress> GetLocalIPv4Addresses()
    {
        var result = new List<IPAddress>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = ua.Address.GetAddressBytes();
                    if (b[0] == 127 || (b[0] == 169 && b[1] == 254)) continue;
                    if (seen.Add(ua.Address.ToString())) result.Add(ua.Address);
                }
            }
        }
        catch { }
        return result;
    }

    private static List<(IPAddress LocalAddress, IPAddress? Broadcast)> GetProbeTargets()
    {
        var result = new List<(IPAddress LocalAddress, IPAddress? Broadcast)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ib = ua.Address.GetAddressBytes();
                    if (ib[0] == 127 || (ib[0] == 169 && ib[1] == 254)) continue;
                    if (!seen.Add(ua.Address.ToString())) continue;
                    IPAddress? broadcast = null;
                    if (ua.IPv4Mask is not null)
                    {
                        var mb = ua.IPv4Mask.GetAddressBytes();
                        var bb = new byte[4];
                        for (int i = 0; i < 4; i++) bb[i] = (byte)(ib[i] | ~mb[i]);
                        var candidate = new IPAddress(bb);
                        if (!candidate.Equals(ua.Address)) broadcast = candidate;
                    }
                    result.Add((ua.Address, broadcast));
                }
            }
        }
        catch { }
        if (result.Count == 0) result.Add((IPAddress.Any, IPAddress.Broadcast));
        return result;
    }

    private static IPAddress? FindLocalAddressFor(IPAddress remote)
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask is null) continue;
                    var rb = remote.GetAddressBytes();
                    var ab = ua.Address.GetAddressBytes();
                    var mb = ua.IPv4Mask.GetAddressBytes();
                    bool same = true;
                    for (int i = 0; i < 4; i++)
                        if ((rb[i] & mb[i]) != (ab[i] & mb[i])) { same = false; break; }
                    if (same) return ua.Address;
                }
            }
        }
        catch { }
        return null;
    }

    public static async Task<List<DiscoveryAnnouncement>> SearchAsync(int timeoutMs = 3000)
    {
        var result = new List<DiscoveryAnnouncement>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var gate = new object();
        var probe = JsonSerializer.Serialize(new DiscoveryProbe { Request = "probe" });
        var bytes = Encoding.UTF8.GetBytes(probe);
        var sockets = new List<UdpClient>();

        // 每块网卡用本机地址作为源地址，分别向全网广播和该网段定向广播发包；
        // 避免多网卡（尤其虚拟网卡）时广播只从错误网卡发出，或回包源地址不可达。
        foreach (var (localAddress, broadcast) in GetProbeTargets())
        {
            try
            {
                var udp = new UdpClient(new IPEndPoint(localAddress, 0));
                udp.EnableBroadcast = true;
                sockets.Add(udp);
                try { await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, Port)); } catch { }
                if (broadcast is not null)
                {
                    try { await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(broadcast, Port)); } catch { }
                }
            }
            catch
            {
                // 某块网卡发包失败仍继续尝试其他网卡。
            }
        }
        if (sockets.Count == 0)
        {
            var udp = new UdpClient();
            udp.EnableBroadcast = true;
            sockets.Add(udp);
            try { await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, Port)); } catch { }
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        async Task ReceiveLoop(UdpClient udp)
        {
            while (DateTime.UtcNow < deadline)
            {
                var remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                using var timeout = new CancellationTokenSource(remaining);
                try
                {
                    var received = await udp.ReceiveAsync(timeout.Token);
                    var response = JsonSerializer.Deserialize<DiscoveryResponse>(Encoding.UTF8.GetString(received.Buffer), JsonOptions);
                    var ann = response?.Announcement;
                    if (ann is null || !string.Equals(ann.Protocol, Protocol, StringComparison.Ordinal) || !response!.Ok) continue;
                    ann.Address = received.RemoteEndPoint.Address.ToString();
                    var key = ann.ClusterId + "|" + ann.Address;
                    lock (gate) { if (seen.Add(key)) result.Add(ann); }
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch { Thread.Sleep(10); }
            }
        }

        try
        {
            await Task.WhenAll(sockets.Select(ReceiveLoop));
        }
        finally
        {
            foreach (var udp in sockets) { try { udp.Dispose(); } catch { } }
        }
        // 同一台主电脑可能同时有普通网卡和虚拟网卡（如 Radmin VPN），只保留一个入口，优先常规局域网地址。
        return result.GroupBy(a => a.ClusterId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(a => LanAddressScore(a.Address)).First())
            .ToList();
    }

    private static int LanAddressScore(string address)
    {
        if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return 0;
        var b = ip.GetAddressBytes();
        if (b[0] == 192 && b[1] == 168) return 30;
        if (b[0] == 10) return 25;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return 20;
        return 10;
    }

    public static Task<DiscoveryResponse> FetchAsync(string address, string joinCode, int timeoutMs = 3000, string? clusterId = null)
        => SendProbeAsync(address, new DiscoveryProbe
        {
            Request = "fetch",
            JoinCode = joinCode?.Trim() ?? string.Empty,
            ClusterId = clusterId ?? string.Empty
        }, timeoutMs);

    public static Task<DiscoveryResponse> SubmitJoinRequestAsync(string address, string clusterId, string joinCode,
        string displayName, string nodeName, string windowsAccount, int timeoutMs = 3000)
        => SendProbeAsync(address, new DiscoveryProbe
        {
            Request = "join-request",
            JoinCode = joinCode?.Trim() ?? string.Empty,
            ClusterId = clusterId?.Trim() ?? string.Empty,
            DisplayName = displayName?.Trim() ?? string.Empty,
            NodeName = nodeName?.Trim() ?? string.Empty,
            WindowsAccount = windowsAccount?.Trim() ?? string.Empty
        }, timeoutMs);

    public static Task<DiscoveryResponse> QueryJoinStatusAsync(string address, string clusterId, string joinCode,
        string requestId, int timeoutMs = 2500)
        => SendProbeAsync(address, new DiscoveryProbe
        {
            Request = "join-status",
            JoinCode = joinCode?.Trim() ?? string.Empty,
            ClusterId = clusterId?.Trim() ?? string.Empty,
            RequestId = requestId?.Trim() ?? string.Empty
        }, timeoutMs);

    /// <summary>成员电脑向局域网广播在线心跳，主用户端收到后更新该成员电脑的在线状态。</summary>
    public static async Task<DiscoveryResponse> SendPresenceAsync(string clusterId, string nodeName, int timeoutMs = 1500, string? targetHost = null)
    {
        var probe = JsonSerializer.Serialize(new DiscoveryProbe
        {
            Request = "presence",
            ClusterId = clusterId?.Trim() ?? string.Empty,
            NodeName = nodeName?.Trim() ?? string.Empty
        });
        var bytes = Encoding.UTF8.GetBytes(probe);
        var sockets = new List<UdpClient>();
        foreach (var (localAddress, broadcast) in GetProbeTargets())
        {
            try
            {
                var udp = new UdpClient(new IPEndPoint(localAddress, 0));
                udp.EnableBroadcast = true;
                sockets.Add(udp);
                try { await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, Port)); } catch { }
                if (broadcast is not null)
                {
                    try { await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(broadcast, Port)); } catch { }
                }
            }
            catch
            {
                // 某块网卡发包失败仍继续尝试其他网卡。
            }
        }
        // 额外向主电脑主机名做一次定向单播：多网卡、跨网段或广播被交换机/路由器拦截时，
        // 单播仍可能到达主电脑，避免主用户被误判为离线。
        if (!string.IsNullOrWhiteSpace(targetHost))
        {
            IPAddress[] resolved = Array.Empty<IPAddress>();
            try { resolved = await Task.Run(() => Dns.GetHostAddresses(targetHost.Trim())); } catch { }
            foreach (var ip in resolved.Where(x => x.AddressFamily == AddressFamily.InterNetwork).Take(4))
            {
                try
                {
                    var udp = new UdpClient();
                    sockets.Add(udp);
                    await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(ip, Port));
                }
                catch { }
            }
        }
        if (sockets.Count == 0)
        {
            try
            {
                var udp = new UdpClient();
                udp.EnableBroadcast = true;
                sockets.Add(udp);
                await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, Port));
            }
            catch { }
        }
        if (sockets.Count == 0)
            return new DiscoveryResponse { Ok = false, Message = "本机没有可用的局域网网卡。" };

        var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(300, timeoutMs));
        async Task<DiscoveryResponse?> ReceiveOne(UdpClient udp)
        {
            while (DateTime.UtcNow < deadline)
            {
                var remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                using var timeout = new CancellationTokenSource(remaining);
                try
                {
                    var received = await udp.ReceiveAsync(timeout.Token);
                    var response = JsonSerializer.Deserialize<DiscoveryResponse>(Encoding.UTF8.GetString(received.Buffer), JsonOptions);
                    if (response is not null && response.Ok &&
                        string.Equals(response.RequestStatus, "presence", StringComparison.OrdinalIgnoreCase))
                        return response;
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch { await Task.Delay(20); }
            }
            return null;
        }

        try
        {
            var tasks = sockets.Select(ReceiveOne).ToList();
            while (tasks.Count > 0)
            {
                var done = await Task.WhenAny(tasks);
                tasks.Remove(done);
                var response = await done;
                if (response is not null) return response;
            }
            return new DiscoveryResponse { Ok = false, Message = "等待主用户端在线心跳响应超时。" };
        }
        finally
        {
            foreach (var udp in sockets) { try { udp.Dispose(); } catch { } }
        }
    }

    private static async Task<DiscoveryResponse> SendProbeAsync(string address, DiscoveryProbe probe, int timeoutMs)
    {
        try
        {
            var remote = IPAddress.Parse(address);
            var local = FindLocalAddressFor(remote);
            using var udp = local is null ? new UdpClient() : new UdpClient(new IPEndPoint(local, 0));
            var endpoint = new IPEndPoint(remote, Port);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(probe));
            await udp.SendAsync(bytes, bytes.Length, endpoint);
            using var timeout = new CancellationTokenSource(timeoutMs);
            var received = await udp.ReceiveAsync(timeout.Token);
            var response = JsonSerializer.Deserialize<DiscoveryResponse>(Encoding.UTF8.GetString(received.Buffer), JsonOptions);
            return response ?? new DiscoveryResponse { Ok = false, Message = "主用户端返回了无法识别的数据。" };
        }
        catch (OperationCanceledException)
        {
            return new DiscoveryResponse { Ok = false, Message = "等待主用户端响应超时。请确认主用户已打开共享、开启局域网发现并允许 UDP 45889 入站。" };
        }
        catch (Exception ex)
        {
            return new DiscoveryResponse { Ok = false, Message = "局域网请求失败：" + ex.Message };
        }
    }

    /// <summary>添加本机防火墙入站规则；普通权限下会失败，由提权子进程重试。</summary>
    public static SecurityOperationResult EnsureFirewallRule(string? exePath = null)
    {
        var exe = string.IsNullOrWhiteSpace(exePath) ? (Environment.ProcessPath ?? string.Empty) : exePath;
        var escapedExe = exe.Replace("'", "''");
        var script = @"
$ErrorActionPreference = 'Stop'
$name = 'PotluckFS LAN Discovery (UDP 45889)'
$exe = '" + escapedExe + @"'
Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
# 局域网发现需要覆盖 Windows 可能标记为“公用”的家庭/办公 Wi-Fi；该规则只放行发现用的 UDP 45889。
New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol UDP -LocalPort 45889 -Action Allow -Profile Any | Out-Null
# Windows 会为程序在公用网络生成入站阻止规则；阻止规则优先于端口放行，必须仅解除本程序对应项。
if ($exe) {
    Get-NetFirewallRule -Direction Inbound -Action Block -ErrorAction SilentlyContinue | ForEach-Object {
        $rule = $_
        $app = $rule | Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue
        if ($app -and $app.Program -and ($app.Program.Trim('""') -ieq $exe)) {
            Set-NetFirewallRule -Name $rule.Name -Enabled False -ErrorAction SilentlyContinue
        }
    }
}
Write-Output 'ok'
";
        var result = WindowsProcess.RunPowerShell(script);
        return new SecurityOperationResult("局域网发现防火墙规则", result.Success,
            result.Success ? "已允许局域网 UDP 45889 发现请求（含公用/专用/域网络），并解除本程序在公用网络下的入站拦截。" : (string.IsNullOrWhiteSpace(result.Combined) ? "添加防火墙规则需要管理员权限。" : result.Combined.Trim()));
    }
}