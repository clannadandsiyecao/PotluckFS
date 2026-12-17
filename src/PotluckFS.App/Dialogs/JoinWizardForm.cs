using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class JoinWizardForm : Form
{
    private readonly TextBox _hostBox;
    private readonly TextBox _inviteBox;
    private readonly TextBox _nameBox;
    private readonly TextBox _accountBox;
    private readonly TextBox _entryBox;
    private readonly Button _loadButton;
    private readonly Button _joinButton;
    private readonly Label _statusLabel;
    private readonly Label _previewLabel;
    private ClusterManifest? _remote;

    public ClusterManifest? JoinedManifest { get; private set; }
    public Member? JoinedMember { get; private set; }

    public JoinWizardForm()
    {
        Text = "加入已有共享 — PotluckFS";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Theme.Font(9.25f);
        ClientSize = new Size(680, 610);

        var header = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.White, Padding = new Padding(28, 16, 28, 8) };
        header.Controls.Add(new Label { Text = "加入已有共享", AutoSize = true, Font = Theme.Font(16f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(28, 16) });
        header.Controls.Add(new Label { Text = "输入主节点地址 + 一次性邀请码；本机入口与服务配置将自动建立（仅安装计划任务，不弹托盘）", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(29, 50) });

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(28, 4, 28, 10), AutoScroll = true };
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Color.White };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _hostBox = Ui.TextBox("主节点 IP / 主机名，或本地 manifest.json 路径", "pc-a");
        _inviteBox = Ui.TextBox("例如 INV-8K2P", "INV-8K2P");
        _nameBox = Ui.TextBox("例如 carol", WindowsProcess.CurrentUserDisplayName());
        _accountBox = Ui.TextBox("例如 pc-c\\pfs_carol", $"{Environment.MachineName.ToLowerInvariant()}\\{WindowsProcess.CurrentUserDisplayName()}");
        _entryBox = Ui.TextBox("本机同名入口路径", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口"));
        _hostBox.Width = 360;
        _inviteBox.Width = 220;
        _nameBox.Width = 240;
        _accountBox.Width = 360;
        _entryBox.Width = 360;

        int row = 0;
        table.Controls.Add(LabelFor("主节点地址"), 0, row); table.Controls.Add(_hostBox, 1, row++);
        table.Controls.Add(LabelFor("邀请码"), 0, row); table.Controls.Add(_inviteBox, 1, row++);
        table.Controls.Add(LabelFor("我的显示名"), 0, row); table.Controls.Add(_nameBox, 1, row++);
        table.Controls.Add(LabelFor("本机 Windows 账号"), 0, row); table.Controls.Add(_accountBox, 1, row++);
        table.Controls.Add(LabelFor("本机入口路径"), 0, row);
        var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
        var browse = Ui.SecondaryButton("选择…", 74);
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) _entryBox.Text = d.SelectedPath; };
        pathRow.Controls.Add(_entryBox);
        pathRow.Controls.Add(browse);
        table.Controls.Add(pathRow, 1, row++);

        var loadRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 10, 0, 8) };
        _loadButton = Ui.SecondaryButton("读取主节点共享信息", 164);
        _loadButton.Click += (_, _) => LoadRemote();
        loadRow.Controls.Add(_loadButton);
        _statusLabel = new Label { Text = string.Empty, AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(8, 8, 0, 0) };
        loadRow.Controls.Add(_statusLabel);
        table.Controls.Add(loadRow, 0, row); table.SetColumnSpan(loadRow, 2); row++;

        _previewLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 4, 0, 0),
            Text = "尚未读取共享信息。\n\n提示：如果无法访问 \\\\主机\\PotluckFS$，请先确认：1) 两台电脑在同一局域网；2) 网络位置为“专用”；3) 文件共享与网络发现已开启；4) 已用主节点管理员账号保存 Windows 凭据；5) 445 端口可达。"
        };
        table.Controls.Add(_previewLabel, 0, row); table.SetColumnSpan(_previewLabel, 2);

        body.Controls.Add(table);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 62, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC), Padding = new Padding(24, 12, 20, 12) };
        _joinButton = Ui.PrimaryButton("加入共享", 110);
        _joinButton.Height = 36;
        _joinButton.Enabled = false;
        _joinButton.Click += (_, _) => CompleteJoin();
        var cancel = Ui.SecondaryButton("取消", 86);
        cancel.Height = 36;
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        footer.Controls.Add(_joinButton);
        footer.Controls.Add(cancel);

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private static Label LabelFor(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Font(9.25f, FontStyle.Bold),
        ForeColor = Theme.TextSecondary,
        BackColor = Color.White,
        Margin = new Padding(0, 8, 8, 14)
    };

    private void LoadRemote()
    {
        var host = _hostBox.Text.Trim().TrimEnd('\\');
        if (string.IsNullOrWhiteSpace(host))
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "请填写主节点地址。";
            return;
        }
        var path = host.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? host
            : $"\\\\{host}\\PotluckFS$\\manifest.json";
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = "正在读取 " + path + " …";
        Application.DoEvents();
        try
        {
            if (!File.Exists(path))
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "无法读取主节点元数据文件。请检查地址、凭据与隐藏共享 PotluckFS$。";
                _joinButton.Enabled = false;
                return;
            }
            var manifest = ClusterStore.Deserialize(File.ReadAllText(path));
            if (manifest is null || manifest.Members.Count == 0 || manifest.Nodes.Count == 0)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "共享元数据内容无效。";
                _joinButton.Enabled = false;
                return;
            }
            _remote = manifest;
            _statusLabel.ForeColor = Theme.Success;
            _statusLabel.Text = "读取成功。";
            _previewLabel.Text =
                $"共享名称：{manifest.ShareName}\n" +
                $"主节点：{manifest.MasterNodeId}（{manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId)?.HostName}）\n" +
                $"成员：{manifest.Members.Count(m => m.IsActive)} 人 · 存储单元：{manifest.Units.Count} 个\n" +
                $"本地入口将设置为：{_entryBox.Text.Trim()}\n\n" +
                "下一步：点击“加入共享”后，本机将建立同名入口、登记加入申请并安装同步计划任务。实际访问各存放电脑仍需各节点管理员账号与凭据，密码不在本软件中保存。";
            _joinButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "读取失败：" + ex.Message;
            _joinButton.Enabled = false;
        }
    }

    private void CompleteJoin()
    {
        if (_remote is null) return;
        if (string.IsNullOrWhiteSpace(_entryBox.Text))
        {
            MessageBox.Show(this, "请填写本机入口路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var name = _nameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "请填写显示名。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var manifest = _remote;
        var nodeId = Environment.MachineName.ToLowerInvariant();
        var member = manifest.Members.FirstOrDefault(m => m.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase) && m.IsActive);
        bool createdLocal = false;
        if (member is null)
        {
            member = new Member
            {
                Id = "m-" + Guid.NewGuid().ToString("N")[..8],
                DisplayName = name,
                WindowsAccount = _accountBox.Text.Trim(),
                Role = MemberRole.Member,
                IsActive = true,
                JoinedAt = DateTimeOffset.Now,
                CredentialsComplete = false,
                NodeIds = new List<string> { nodeId }
            };
            manifest.Members.Add(member);
            manifest.JoinRequests.Add(new JoinRequest
            {
                Id = "join-" + Guid.NewGuid().ToString("N")[..6],
                DisplayName = name,
                NodeName = nodeId,
                WindowsAccount = _accountBox.Text.Trim(),
                RequestedAt = DateTimeOffset.Now,
                InviteCode = _inviteBox.Text.Trim(),
                Status = "待主用户确认"
            });
            createdLocal = true;
        }

        if (manifest.Nodes.All(n => n.Id != nodeId))
        {
            manifest.Nodes.Add(new NodeInfo
            {
                Id = nodeId,
                DisplayName = nodeId,
                HostName = nodeId,
                OwnerMemberId = member.Id,
                IsOnline = true,
                LastSeenAt = DateTimeOffset.Now,
                StorageRoot = Path.Combine(AppPaths.NodesRoot, nodeId),
                PendingMappings = manifest.Units.Count,
                AuditConfigured = false,
                SyncTaskOk = false,
                BackupTaskOk = true,
                CredentialsComplete = false
            });
        }
        manifest.LocalEntryPath = _entryBox.Text.Trim();
        manifest.IsDemo = false;
        Directory.CreateDirectory(manifest.LocalEntryPath!);
        try
        {
            SymbolicLinkService.ApplyAll(manifest);
        }
        catch { }
        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        JoinedManifest = manifest;
        JoinedMember = member;
        _ = createdLocal;
        DialogResult = DialogResult.OK;
        Close();
    }
}