using System.Net;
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
}

/// <summary>主用户端局域网发现应答器：只在开启发现且本机为主节点时响应。</summary>
public sealed class DiscoveryResponder : IDisposable
{
    private readonly UdpClient _udp;
    private readonly Func<ClusterManifest?> _manifestProvider;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public DiscoveryResponder(Func<ClusterManifest?> manifestProvider, int port = DiscoveryService.Port)
    {
        _manifestProvider = manifestProvider;
        _udp = new UdpClient();
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
        _udp.EnableBroadcast = true;
    }

    public void Start() => _loop ??= Task.Run(() => LoopAsync(_cts.Token));

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var received = await _udp.ReceiveAsync(ct);
                var text = Encoding.UTF8.GetString(received.Buffer);
                var probe = JsonSerializer.Deserialize<DiscoveryProbe>(text);
                if (probe is null || !string.Equals(probe.Protocol, DiscoveryService.Protocol, StringComparison.Ordinal)) continue;

                var response = BuildResponse(probe);
                if (response is null) continue;
                var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response));
                await _udp.SendAsync(bytes, bytes.Length, received.RemoteEndPoint);
            }
            catch (OperationCanceledException) { break; }
            catch { /* 单个坏包不影响后续应答 */ }
        }
    }

    private DiscoveryResponse? BuildResponse(DiscoveryProbe probe)
    {
        var manifest = _manifestProvider();
        if (manifest is null || manifest.IsDemo || !manifest.Settings.DiscoveryEnabled) return null;
        var master = ManifestService.GetMaster(manifest);
        if (master is null) return null;
        var masterNode = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
        if (masterNode is null || !AppPaths.IsLocalNode(masterNode)) return null;

        var announcement = new DiscoveryAnnouncement
        {
            ClusterId = manifest.ClusterId,
            ShareName = manifest.ShareName,
            MasterDisplayName = master.DisplayName,
            MasterHostName = string.IsNullOrWhiteSpace(masterNode.HostName) ? Environment.MachineName : masterNode.HostName,
            Fingerprint = manifest.ClusterId.Length >= 8 ? manifest.ClusterId[..8] : manifest.ClusterId
        };

        if (string.Equals(probe.Request, "probe", StringComparison.OrdinalIgnoreCase))
            return new DiscoveryResponse { Ok = true, Announcement = announcement };

        if (string.Equals(probe.Request, "fetch", StringComparison.OrdinalIgnoreCase))
        {
            var expected = manifest.Settings.JoinCode?.Trim() ?? string.Empty;
            if (expected.Length != 6 || !string.Equals(expected, probe.JoinCode?.Trim(), StringComparison.Ordinal))
                return new DiscoveryResponse { Ok = false, Message = "加入码不正确。请查看主用户电脑“设置 → 局域网发现与加入码”中的 6 位加入码。" };
            return new DiscoveryResponse
            {
                Ok = true,
                Announcement = announcement,
                PackageJson = JoinPackageService.Export(manifest)
            };
        }
        return null;
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _udp.Dispose(); } catch { }
        try { _loop?.Wait(500); } catch { }
        _cts.Dispose();
    }
}

public static class DiscoveryService
{
    public const string Protocol = "potluckfs-discovery-v1";
    public const int Port = 45889;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<List<DiscoveryAnnouncement>> SearchAsync(int timeoutMs = 3000)
    {
        var result = new List<DiscoveryAnnouncement>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var udp = new UdpClient();
        udp.EnableBroadcast = true;
        var probe = JsonSerializer.Serialize(new DiscoveryProbe { Request = "probe" });
        var bytes = Encoding.UTF8.GetBytes(probe);
        var targets = new List<IPEndPoint>
        {
            new(IPAddress.Broadcast, Port),
            new(IPAddress.Loopback, Port)
        };
        foreach (var target in targets)
        {
            try { await udp.SendAsync(bytes, bytes.Length, target); } catch { }
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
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
                if (seen.Add(key)) result.Add(ann);
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
        return result;
    }

    public static async Task<DiscoveryResponse> FetchAsync(string address, string joinCode, int timeoutMs = 3000)
    {
        try
        {
            using var udp = new UdpClient();
            var endpoint = new IPEndPoint(IPAddress.Parse(address), Port);
            var request = JsonSerializer.Serialize(new DiscoveryProbe { Request = "fetch", JoinCode = joinCode?.Trim() ?? string.Empty });
            var bytes = Encoding.UTF8.GetBytes(request);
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
            return new DiscoveryResponse { Ok = false, Message = "局域网读取失败：" + ex.Message };
        }
    }

    /// <summary>添加本机防火墙入站规则；普通权限下会失败，由提权子进程重试。</summary>
    public static SecurityOperationResult EnsureFirewallRule()
    {
        const string script = @"
$ErrorActionPreference = 'Stop'
$name = 'PotluckFS LAN Discovery (UDP 45889)'
if (-not (Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol UDP -LocalPort 45889 -Action Allow -Profile Private,Domain | Out-Null
}
Write-Output 'ok'
";
        var result = WindowsProcess.RunPowerShell(script);
        return new SecurityOperationResult("局域网发现防火墙规则", result.Success,
            result.Success ? "已允许局域网 UDP 45889 发现请求（专用/域网络）。" : (string.IsNullOrWhiteSpace(result.Combined) ? "添加防火墙规则需要管理员权限。" : result.Combined.Trim()));
    }
}