using System.Net.Http.Headers;
using System.Text.Json;

namespace PotluckFS.Core.Services;

public sealed class UpdateInfo
{
    public Version Version { get; init; } = new(0, 0, 0);
    public string VersionText { get; init; } = string.Empty;
    public string ReleaseName { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = string.Empty;
    public string? InstallerUrl { get; init; }
}

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public UpdateInfo? Update { get; init; }
    public string Message { get; init; } = string.Empty;
}

/// <summary>检查 GitHub Releases 最新正式版本；只提示和打开发布页，不自动下载或静默安装。</summary>
public static class UpdateService
{
    public const string ReleasesPage = "https://github.com/clannadandsiyecao/PotluckFS/releases";
    private const string LatestApi = "https://api.github.com/repos/clannadandsiyecao/PotluckFS/releases/latest";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PotluckFS-UpdateCheck");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        if (!TryParseVersion(currentVersion, out var current))
            return new UpdateCheckResult { Success = false, Message = "无法识别当前程序版本号。" };
        try
        {
            using var response = await Client.GetAsync(LatestApi, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult { Success = true, Message = "发布页暂未发布正式版本。" };
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult { Success = false, Message = $"更新服务返回 HTTP {(int)response.StatusCode}。" };
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            var releaseUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? ReleasesPage : ReleasesPage;
            var releaseName = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
            if (!TryParseVersion(tag, out var latest))
                return new UpdateCheckResult { Success = false, Message = "更新服务返回的版本号无法识别。" };

            string? installerUrl = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                    var download = asset.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(download) && name.Contains("Setup", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = download;
                        break;
                    }
                }
            }

            if (latest > current)
            {
                return new UpdateCheckResult
                {
                    Success = true,
                    Message = $"发现新版本 v{latest}。",
                    Update = new UpdateInfo
                    {
                        Version = latest,
                        VersionText = latest.ToString(3),
                        ReleaseName = releaseName,
                        ReleaseUrl = string.IsNullOrWhiteSpace(releaseUrl) ? ReleasesPage : releaseUrl,
                        InstallerUrl = installerUrl
                    }
                };
            }
            return new UpdateCheckResult { Success = true, Message = $"当前已是最新版本（v{current.ToString(3)}）。" };
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult { Success = false, Message = "检查更新超时，请检查网络连接。" };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult { Success = false, Message = "检查更新失败：" + ex.Message };
        }
    }

    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var clean = text.Trim().TrimStart('v', 'V');
        var cut = clean.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) clean = clean[..cut];
        if (!Version.TryParse(clean, out var parsed)) return false;
        version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
        return true;
    }
}