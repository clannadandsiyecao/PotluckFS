using System.Drawing;
using System.Windows.Forms;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

/// <summary>
/// 内置使用说明：解释 PotluckFS 依赖的 Windows 原生 SMB 共享机制、主电脑/加入电脑准备清单、
/// 软件关闭后共享为何仍可用，以及首次凭据与 Win7/10/11 注意事项。
/// </summary>
public sealed class GuidePage : PageBase
{
    public GuidePage(AppSession session, MainForm host) : base(session, host) { }

    protected override void BuildData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;

        AddBlock(Header("使用说明与系统设置", "PotluckFS 只调用 Windows 自带 SMB 共享；按下面清单准备主电脑与加入电脑，软件关闭后已建立的共享仍可访问"), 16);
        AddBlock(BuildCurrentAccessCard(m), 14);

        AddBlock(BuildGuideCard("一、软件关闭后，共享为什么还能用？", new[]
        {
            "• 主用户登记文件夹后，软件调用 Windows 创建 SMB 共享并写入共享/NTFS 权限；实际文件访问由 Windows 的 Server（LanmanServer）服务提供，不经过 PotluckFS 中转。",
            "• 因此两台电脑都开机联网时，即使 PotluckFS 已关闭或主电脑重启，加入用户仍可用 Windows 打开 \\\\主电脑名\\共享名 或桌面快捷方式访问。",
            "• 软件关闭后不能用：加入码搜索发现新共享、查看在线状态、自动同步权限/修复、自动重连提醒；这些管理功能需要打开 PotluckFS。",
            "• 主电脑关机、睡眠、断网，或共享文件夹所在磁盘/目录被移动删除时，加入用户当然无法访问。"
        }), 14);

        AddBlock(BuildGuideCard("二、主用户电脑需要满足的 Windows 设置", new[]
        {
            "• 网络位置设为“专用网络”（不能是“公用网络”），并且与加入电脑在同一个局域网/可信 VPN 内。",
            "• Windows 服务 Server（LanmanServer）正在运行；防火墙允许专用/域网络、本地子网访问 TCP 445（文件共享）。",
            "• Windows 账号必须有密码，保持“密码保护的共享”开启，不要启用 Guest 匿名访问；如需加入码搜索，还需放行 UDP 45889（专用/域网络）。",
            "• 不需要再右键文件夹 → 属性 → 共享：登记文件夹时软件会通过管理员授权自动创建 SMB 共享（共享名形如 PotluckFS-u-xxxx）。",
            "• 不要再用文件夹属性手动共享同一目录，也不要手动改“安全”页权限；请在软件“成员与权限”里改，否则清单和 Windows 实际权限会不一致。",
            "• 建议两台电脑设置同一工作组（非强制，但主机名解析和排错更容易）；主电脑需保持开机、联网、不休眠。"
        }), 14);

        AddBlock(BuildGuideCard("三、加入用户电脑需要满足的 Windows 设置", new[]
        {
            "• Windows 服务 Workstation（LanmanWorkstation）正常运行，网络位置为“专用网络”，出站访问 TCP 445 通常默认允许。",
            "• 加入时可在向导里填写主电脑账号密码，或在本页点“保存访问凭据”，保存到本机 Windows 凭据管理器，之后双击桌面共享不再弹账号密码框；也可首次打开时勾选“记住我的凭据”。PotluckFS 配置和日志不保存密码。",
            "• 另一种方式是两台电脑建立同名同密码的 Windows 账号。加入用户电脑上的本地账号（如 往往会、\\王伟豪）无法被主电脑直接识别，所以主电脑修复时会跳过该账号，这是 Windows 工作组限制。",
            "• “网络发现”和 PotluckFS 的加入码搜索只用于发现共享；加入成功后访问文件不需要软件常驻。",
            "• 桌面快捷方式与“文档\\PotluckFS_共享入口”中的映射只指向共享地址，不复制文件；单个远端共享的桌面快捷方式会直接指向 \\\\主电脑名\\共享名，普通用户双击即可打开。"
        }), 14);

        AddBlock(BuildGuideCard("四、Windows 7 / 10 / 11 之间共享", new[]
        {
            "• 功能上通过 SMB2/3 + Windows 账号密码访问；PotluckFS 不会为了兼容而启用 SMB1 或 Guest。",
            "• Windows 11 默认安全策略更严格，Guest 匿名访问会被拒绝；Windows 7 已停止安全支持，建议只作为临时查看端，不要把敏感共享长期开放给 Win7。",
            "• 若 Win7 无法访问，请先确认账号密码、网络位置和防火墙，不要用“启用不安全的来宾登录”绕过；如组织策略禁用 NTLM，需要由管理员调整。",
            "• 同一工作组、同一局域网、未开启 AP 隔离/VPN 客户端隔离时最稳定；公网/访客 Wi-Fi 通常无法互访。"
        }), 14);

        AddBlock(BuildGuideCard("五、常见问题", new[]
        {
            "• 为什么资源管理器文件夹属性显示“已共享：是”？——这正是软件已调用 Windows 建立共享的结果，不是还需要你手动再共享。",
            "• 主电脑不打开 PotluckFS，其他电脑还能访问吗？——能，只要 Windows 共享已发布且主电脑开机联网；但修改权限、修复和查看在线状态需要打开软件。",
            "• “检查与修复”默认只显示影响共享使用的问题；审计、备份、Windows 环境等可选提醒收在“全部检查项”里，可按需查看、修复或忽略。",
            "• 不想继续共享时，在“存储与迁移”点“清除共享”（主用户）或“退出共享”（加入成员）：会停止本机发布的共享、移除本机入口映射并清本机配置，不删除实际业务文件夹，也不影响其他电脑。"
        }), 0);
    }

    private sealed record AccessTarget(string Display, string Unc, string PhysicalPath, bool IsLocal, string ShareName);

    private List<AccessTarget> BuildTargets(ClusterManifest m)
    {
        var targets = new List<AccessTarget>();
        foreach (var unit in m.Units)
        {
            var node = m.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (node is null) continue;
            var isLocal = AppPaths.IsLocalNode(node);
            var host = isLocal ? Environment.MachineName : node.HostName;
            var unc = string.IsNullOrWhiteSpace(unit.ShareName) || string.IsNullOrWhiteSpace(host)
                ? "（尚未发布共享）"
                : $@"\\{host}\{unit.ShareName}";
            var target = isLocal ? unit.PhysicalPath : unc;
            targets.Add(new AccessTarget($"{unit.LogicalPath}（{(isLocal ? "本机" : "远端 " + node.DisplayName)}）", unc, target, isLocal, unit.ShareName));
        }
        return targets;
    }

    private CardPanel BuildCurrentAccessCard(ClusterManifest m)
    {
        int cardWidth = Math.Max(520, ContentWidth - 44);
        int innerWidth = Math.Max(380, cardWidth - 40);
        var localNode = m.Nodes.FirstOrDefault(AppPaths.IsLocalNode);
        var master = ManifestService.GetMaster(m);
        var masterNode = m.Nodes.FirstOrDefault(n => string.Equals(n.Id, m.MasterNodeId, StringComparison.OrdinalIgnoreCase))
                         ?? m.Nodes.FirstOrDefault(n => master is not null && master.NodeIds.Contains(n.Id, StringComparer.OrdinalIgnoreCase));
        var isMaster = localNode is not null && masterNode is not null && string.Equals(localNode.Id, masterNode.Id, StringComparison.OrdinalIgnoreCase);
        var targets = BuildTargets(m);
        var titleFont = Theme.Font(10.5f, FontStyle.Bold);
        var bodyFont = Theme.Font(9f);
        var lines = new List<string>
        {
            $"当前共享：{m.ShareName}　|　本机主机名：{Environment.MachineName}　|　当前身份：{(isMaster ? "主用户" : "加入成员")}",
            "访问地址（在文件资源管理器地址栏或 Windows 运行框中可直接打开）："
        };
        if (targets.Count == 0)
            lines.Add("• 暂无共享文件夹；请到“存储与迁移”登记本机文件夹。");
        foreach (var t in targets)
            lines.Add($"• {t.Display} → {t.Unc}");
        if (!string.IsNullOrWhiteSpace(m.LocalEntryPath))
            lines.Add($"本机统一访问入口：{m.LocalEntryPath}（桌面快捷方式指向实际共享地址或该入口，均可直接双击打开）");
        if (!isMaster && master is not null && masterNode is not null && !string.IsNullOrWhiteSpace(master.WindowsAccount))
            lines.Add($"访问凭据：主电脑账号为 {masterNode.HostName}\\{master.WindowsAccount}；可点击下方“保存访问凭据”，把账号密码保存到本机 Windows 凭据管理器，以后双击桌面共享不再弹账号密码框（密码不写入 PotluckFS 配置）。");

        var labels = new List<Label>();
        int y = 12;
        var title = new Label { Text = "当前共享访问信息", Font = titleFont, ForeColor = Theme.TextPrimary, BackColor = Color.White, AutoSize = false, Width = innerWidth, Height = 24, Location = new Point(20, y) };
        labels.Add(title);
        y += 30;
        foreach (var line in lines)
        {
            var h = TextRenderer.MeasureText(line, bodyFont, new Size(innerWidth, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + 4;
            var label = new Label { Text = line, Font = bodyFont, ForeColor = Theme.TextSecondary, BackColor = Color.White, AutoSize = false, Width = innerWidth, Height = h, Location = new Point(20, y) };
            labels.Add(label);
            y += h + 4;
        }
        var resultLabel = new Label
        {
            Text = "点击“测试共享访问”会检查本机共享是否已发布，以及每个共享地址是否可访问（远端地址最多等待约 5 秒）。",
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            AutoSize = false,
            AutoEllipsis = true,
            Width = innerWidth,
            Height = 20,
            Location = new Point(20, y + 4)
        };
        y += 34;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White, Location = new Point(16, y), Size = new Size(innerWidth, 38) };
        var test = Ui.SecondaryButton("测试共享访问", 118);
        test.Height = 32;
        var copy = Ui.SecondaryButton("复制访问地址", 118);
        copy.Height = 32;
        var check = Ui.PrimaryButton("打开检查与修复", 132);
        check.Height = 32;
        buttons.Controls.Add(test);
        buttons.Controls.Add(copy);
        if (!isMaster && masterNode is not null && !string.IsNullOrWhiteSpace(masterNode.HostName))
        {
            var saveCred = Ui.SecondaryButton("保存访问凭据", 118);
            saveCred.Height = 32;
            var hostName = masterNode.HostName;
            var suggestedUser = master?.WindowsAccount ?? string.Empty;
            saveCred.Click += (_, _) => PromptSaveCredential(hostName, suggestedUser);
            buttons.Controls.Add(saveCred);
        }
        buttons.Controls.Add(check);
        y += 44;

        var card = new CardPanel { Height = y + 10, Padding = new Padding(0), FillColor = Color.White, BorderColor = Theme.Border };
        card.Controls.AddRange(labels.ToArray());
        card.Controls.Add(resultLabel);
        card.Controls.Add(buttons);
        copy.Click += (_, _) =>
        {
            var text = string.Join(Environment.NewLine, targets.Select(t => t.Unc).Where(x => !x.StartsWith("（")));
            if (string.IsNullOrWhiteSpace(text)) text = m.LocalEntryPath ?? string.Empty;
            try { Clipboard.SetText(text); Host.ShowToast("已复制共享访问地址。", "success"); }
            catch (Exception ex) { Host.ShowToast("复制失败：" + ex.Message, "warning"); }
        };
        check.Click += (_, _) => Host.Navigate(PageKind.Check);
        test.Click += async (_, _) =>
        {
            test.Enabled = false;
            resultLabel.Text = "正在测试共享访问，请稍候…";
            try
            {
                var snapshot = targets.Select(t => (t.Display, t.Unc, t.PhysicalPath, t.IsLocal, t.ShareName)).ToList();
                var summary = await Task.Run(() => RunAccessTest(snapshot));
                resultLabel.Text = summary.Summary;
                resultLabel.ForeColor = summary.AllOk ? Theme.Success : Theme.Warning;
                Host.ShowToast(summary.Summary, summary.AllOk ? "success" : "warning");
            }
            catch (Exception ex)
            {
                resultLabel.Text = "测试失败：" + ex.Message;
                resultLabel.ForeColor = Theme.Danger;
            }
            finally
            {
                test.Enabled = true;
            }
        };
        return card;
    }

    private void PromptSaveCredential(string host, string suggestedUser)
    {
        using var dialog = new Form
        {
            Text = "保存主电脑访问凭据 — PotluckFS",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = Color.White,
            Font = Theme.Font(9.25f),
            ClientSize = new Size(500, 270)
        };
        var title = new Label
        {
            Text = $"保存主电脑 {host} 的访问凭据",
            AutoSize = true,
            Font = Theme.Font(12f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            Location = new Point(24, 18)
        };
        var note = new Label
        {
            Text = "账号密码只保存到本机 Windows 凭据管理器，用于双击桌面共享时自动登录；不写入 PotluckFS 配置、不上传、不发给主用户。",
            AutoSize = false,
            Size = new Size(450, 44),
            Font = Theme.Font(8.5f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Location = new Point(24, 50)
        };
        var userLabel = new Label { Text = "主电脑 Windows 用户名", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(24, 102) };
        var userBox = Ui.TextBox("例如 11859", suggestedUser);
        userBox.Location = new Point(24, 124);
        userBox.Width = 450;
        var passLabel = new Label { Text = "主电脑访问密码", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(24, 156) };
        var passBox = Ui.TextBox("主电脑 Windows 账号的密码", string.Empty);
        passBox.Location = new Point(24, 178);
        passBox.Width = 450;
        passBox.UseSystemPasswordChar = true;
        var save = Ui.PrimaryButton("保存到 Windows 凭据管理器", 196);
        save.Height = 34;
        save.Location = new Point(278, 222);
        save.Click += (_, _) =>
        {
            var user = userBox.Text.Trim();
            var password = passBox.Text;
            if (user.Length == 0 || password.Length == 0)
            {
                Host.ShowToast("请填写主电脑 Windows 用户名和密码。", "warning");
                return;
            }
            var result = WindowsCredentialService.SaveSmbCredential(host, user, password);
            Host.ShowToast(result.Message, result.Success ? "success" : "danger");
            if (result.Success) dialog.DialogResult = DialogResult.OK;
        };
        var cancel = Ui.SecondaryButton("取消", 86);
        cancel.Height = 34;
        cancel.Location = new Point(180, 222);
        cancel.Click += (_, _) => dialog.DialogResult = DialogResult.Cancel;
        dialog.Controls.AddRange(new Control[] { title, note, userLabel, userBox, passLabel, passBox, save, cancel });
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        dialog.ShowDialog(Host);
    }

    private static (bool AllOk, string Summary) RunAccessTest(List<(string Display, string Unc, string PhysicalPath, bool IsLocal, string ShareName)> targets)
    {
        if (targets.Count == 0) return (true, "当前没有共享文件夹可测试。");
        int ok = 0;
        var fails = new List<string>();
        foreach (var t in targets)
        {
            bool accessible;
            if (t.IsLocal)
            {
                accessible = Directory.Exists(t.PhysicalPath)
                             && !string.IsNullOrWhiteSpace(t.ShareName)
                             && LocalSmbShareInspector.ShareMatchesPath(t.ShareName, t.PhysicalPath);
            }
            else
            {
                var task = Task.Run(() => Directory.Exists(t.Unc));
                accessible = task.Wait(5000) && task.Result;
            }
            if (accessible) ok++;
            else fails.Add($"{t.Display}（{t.Unc}）：{(t.IsLocal ? "文件夹不存在或尚未真正发布 SMB 共享" : "无法访问，可能对端未在线、凭据未保存或防火墙拦截")}");
        }
        var summary = fails.Count == 0
            ? $"测试完成：{ok}/{targets.Count} 个共享可访问。"
            : $"测试完成：{ok}/{targets.Count} 可访问；失败：{fails[0]}{(fails.Count > 1 ? $" 等 {fails.Count} 项" : string.Empty)}";
        return (fails.Count == 0, summary);
    }

    private CardPanel BuildGuideCard(string title, string[] lines)
    {
        int cardWidth = Math.Max(520, ContentWidth - 44);
        int innerWidth = Math.Max(380, cardWidth - 40);
        var titleFont = Theme.Font(10.5f, FontStyle.Bold);
        var bodyFont = Theme.Font(9f);
        int y = 12;
        var card = new CardPanel { Padding = new Padding(0), FillColor = Color.White, BorderColor = Theme.Border };
        card.Controls.Add(new Label { Text = title, Font = titleFont, ForeColor = Theme.TextPrimary, BackColor = Color.White, AutoSize = false, Width = innerWidth, Height = 24, Location = new Point(20, y) });
        y += 30;
        foreach (var line in lines)
        {
            var h = TextRenderer.MeasureText(line, bodyFont, new Size(innerWidth, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + 4;
            card.Controls.Add(new Label { Text = line, Font = bodyFont, ForeColor = Theme.TextSecondary, BackColor = Color.White, AutoSize = false, Width = innerWidth, Height = h, Location = new Point(20, y) });
            y += h + 5;
        }
        card.Height = y + 8;
        return card;
    }
}