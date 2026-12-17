using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class JoinWizardForm : Form
{
    private readonly TextBox _packageBox;
    private readonly ComboBox _memberCombo;
    private readonly TextBox _accountBox;
    private readonly TextBox _entryBox;
    private readonly Button _joinButton;
    private readonly Label _statusLabel;
    private readonly Label _previewLabel;
    private ClusterManifest? _package;
    private List<Member> _candidates = new();

    public ClusterManifest? JoinedManifest { get; private set; }
    public Member? JoinedMember { get; private set; }
    public List<string> Warnings { get; } = new();

    public JoinWizardForm()
    {
        Text = "加入已有共享 — PotluckFS";
        Ui.EnableDpiScaling(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Theme.Font(9.25f);
        ClientSize = new Size(700, 610);

        var header = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.White, Padding = new Padding(28, 16, 28, 8) };
        header.Controls.Add(new Label { Text = "加入已有共享", AutoSize = true, Font = Theme.Font(16f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(28, 16) });
        header.Controls.Add(new Label { Text = "选择主用户导出的“加入配置包”，选择自己的成员身份并设置本机统一访问入口", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(29, 50) });

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(28, 4, 28, 10), AutoScroll = true };
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Color.White };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 154));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _packageBox = Ui.TextBox("主用户导出的 potluckfs-join-*.json 文件路径");
        _packageBox.Width = 350;
        var browseRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
        var browse = Ui.SecondaryButton("选择配置包…", 110);
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "PotluckFS 加入配置包 (*.json)|*.json|所有文件 (*.*)|*.*", Title = "选择加入配置包" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _packageBox.Text = dialog.FileName;
                LoadPackage();
            }
        };
        browseRow.Controls.Add(_packageBox);
        browseRow.Controls.Add(browse);

        _memberCombo = Ui.ComboBox(new[] { "请先选择加入配置包…" }, 390);
        _memberCombo.Width = 390;
        _memberCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _memberCombo.FlatStyle = FlatStyle.Standard;
        _memberCombo.SelectedIndexChanged += (_, _) => MemberChanged();

        _accountBox = Ui.TextBox("本机 Windows 账号，例如 pc-b\\bob");
        _accountBox.Width = 390;

        _entryBox = Ui.TextBox("本机统一访问入口路径", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口"));
        _entryBox.Width = 350;
        var entryRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
        var entryBrowse = Ui.SecondaryButton("选择…", 78);
        entryBrowse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) _entryBox.Text = d.SelectedPath; };
        entryRow.Controls.Add(_entryBox);
        entryRow.Controls.Add(entryBrowse);

        int row = 0;
        table.Controls.Add(LabelFor("加入配置包"), 0, row); table.Controls.Add(browseRow, 1, row++);
        table.Controls.Add(LabelFor("我的成员身份"), 0, row); table.Controls.Add(_memberCombo, 1, row++);
        table.Controls.Add(LabelFor("本机 Windows 账号"), 0, row); table.Controls.Add(_accountBox, 1, row++);
        table.Controls.Add(LabelFor("本机统一访问入口"), 0, row); table.Controls.Add(entryRow, 1, row++);

        var loadRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 10, 0, 8) };
        var loadButton = Ui.SecondaryButton("读取并检查配置包", 164);
        loadButton.Click += (_, _) => LoadPackage();
        loadRow.Controls.Add(loadButton);
        _statusLabel = new Label { Text = "请先选择主用户导出的加入配置包。", AutoSize = true, MaximumSize = new Size(430, 0), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(8, 8, 0, 0) };
        loadRow.Controls.Add(_statusLabel);
        table.Controls.Add(loadRow, 0, row); table.SetColumnSpan(loadRow, 2); row++;

        _previewLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(610, 0),
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 4, 0, 0),
            Text = "使用步骤：\n1. 在主用户电脑的“存储与迁移”页点击“导出加入配置包”，把生成的 json 文件发到这台电脑；\n2. 选择配置包，选择自己的成员身份并设置本机统一访问入口；\n3. 点击“加入共享”。若部分入口未建立，会如实列出原因，可在“检查与修复”中重试。\n\n说明：跨电脑访问文件夹时，如 Windows 弹出账号密码提示，请输入存放电脑的共享账号（向主用户获取）；本软件不保存密码。"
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

    private void MemberChanged()
    {
        var index = _memberCombo.SelectedIndex;
        if (index >= 0 && index < _candidates.Count)
            _accountBox.Text = string.IsNullOrWhiteSpace(_candidates[index].WindowsAccount)
                ? $"{Environment.MachineName.ToLowerInvariant()}\\{WindowsProcess.CurrentUserDisplayName()}"
                : _candidates[index].WindowsAccount;
    }

    private void LoadPackage()
    {
        var path = _packageBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path))
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "请先选择加入配置包文件。";
            _joinButton.Enabled = false;
            return;
        }
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = "正在读取配置包…";
        Application.DoEvents();
        try
        {
            if (!File.Exists(path))
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "找不到配置包文件。";
                _joinButton.Enabled = false;
                return;
            }
            var manifest = ClusterStore.Deserialize(File.ReadAllText(path));
            if (manifest is null || manifest.IsDemo || manifest.Members.Count == 0 || manifest.Nodes.Count == 0)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "配置包内容无效或不是由主用户导出的加入配置包。";
                _joinButton.Enabled = false;
                return;
            }
            _package = manifest;
            _candidates = manifest.Members.Where(m => m.IsActive && m.Role != MemberRole.Master).ToList();
            _memberCombo.Items.Clear();
            foreach (var member in _candidates)
                _memberCombo.Items.Add($"{member.DisplayName} · {Formatting.Role(member.Role)}");
            if (_candidates.Count == 0)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "配置包中没有可加入的普通成员或副管理员。请主用户先在成员列表添加成员，再重新导出加入配置包。";
                _joinButton.Enabled = false;
                _previewLabel.Text = "无法加入：配置包中只有主用户。";
                return;
            }
            _memberCombo.SelectedIndex = 0;
            var missing = JoinPackageService.DescribeMissingShares(manifest);
            _statusLabel.ForeColor = Theme.Success;
            _statusLabel.Text = "读取成功。";
            var host = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
            _previewLabel.Text =
                $"共享名称：{manifest.ShareName}\n" +
                $"主节点：{host?.DisplayName ?? manifest.MasterNodeId}（{(string.IsNullOrWhiteSpace(host?.HostName) ? "未记录主机名" : host.HostName)}）\n" +
                $"成员：{manifest.Members.Count(m => m.IsActive)} 人 · 存储文件夹：{manifest.Units.Count} 个\n" +
                $"本机统一访问入口将设置为：{_entryBox.Text.Trim()}\n" +
                (missing.Count == 0
                    ? "所有已登记文件夹都已记录共享名。\n"
                    : $"注意：有 {missing.Count} 个文件夹尚未发布共享，加入后这些文件夹会如实显示不可用：\n  - {string.Join("\n  - ", missing.Take(5))}{(missing.Count > 5 ? "\n  - …" : string.Empty)}\n") +
                "\n点击“加入共享”后会保存配置并尝试在本机建立统一访问入口；失败项会明确列出，不会假装成功。";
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
        if (_package is null) return;
        var index = _memberCombo.SelectedIndex;
        if (index < 0 || index >= _candidates.Count)
        {
            MessageBox.Show(this, "请选择你的成员身份。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var entryRaw = _entryBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(entryRaw))
        {
            MessageBox.Show(this, "请填写本机统一访问入口路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string entryPath;
        try { entryPath = Path.GetFullPath(entryRaw); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "入口路径格式不正确：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (File.Exists(entryPath))
        {
            MessageBox.Show(this, "统一访问入口路径已存在同名文件，请选择文件夹路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var root = Path.GetPathRoot(entryPath) ?? string.Empty;
        if (string.Equals(entryPath.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "统一访问入口不能设置为磁盘根目录，请选择专用子文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var manifest = _package;
        var member = _candidates[index];
        var account = _accountBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(account))
        {
            MessageBox.Show(this, "请填写本机 Windows 账号。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (string.IsNullOrWhiteSpace(member.WindowsAccount)) member.WindowsAccount = account;

        var machine = Environment.MachineName;
        var nodeId = machine.ToLowerInvariant();
        if (nodeId.Length > 24) nodeId = nodeId[..24];
        var node = manifest.Nodes.FirstOrDefault(n =>
            (!string.IsNullOrWhiteSpace(n.HostName) && n.HostName.Equals(machine, StringComparison.OrdinalIgnoreCase)) ||
            n.Id.Equals(nodeId, StringComparison.OrdinalIgnoreCase));
        if (node is null)
        {
            node = new NodeInfo
            {
                Id = nodeId,
                DisplayName = nodeId,
                HostName = machine.ToLowerInvariant(),
                OwnerMemberId = member.Id,
                IsOnline = true,
                LastSeenAt = DateTimeOffset.Now,
                StorageRoot = Path.Combine(AppPaths.NodesRoot, nodeId),
                PendingMappings = manifest.Units.Count,
                AuditConfigured = false,
                SyncTaskOk = false,
                BackupTaskOk = false,
                CredentialsComplete = false,
                OsVersion = Environment.OSVersion.VersionString
            };
            manifest.Nodes.Add(node);
        }
        else
        {
            node.HostName = machine.ToLowerInvariant();
            node.IsOnline = true;
            node.LastSeenAt = DateTimeOffset.Now;
            if (string.IsNullOrWhiteSpace(node.StorageRoot))
                node.StorageRoot = Path.Combine(AppPaths.NodesRoot, node.Id);
            if (string.IsNullOrWhiteSpace(node.OwnerMemberId) || node.OwnerMemberId == member.Id)
                node.OwnerMemberId = member.Id;
        }
        if (!member.NodeIds.Contains(node.Id)) member.NodeIds.Add(node.Id);

        manifest.LocalEntryPath = entryPath;
        manifest.IsDemo = false;
        manifest.LastChecks = new List<CheckResult>();

        Warnings.Clear();
        try
        {
            Directory.CreateDirectory(entryPath);
            var links = SymbolicLinkService.ApplyAll(manifest);
            var failed = links.Where(l => !l.Success).ToList();
            node.PendingMappings = failed.Count;
            foreach (var fail in failed)
                Warnings.Add($"{fail.LinkPath}：{fail.Message}");
            if (failed.Count > 0 && failed.Count == links.Count)
                node.SyncTaskOk = false;
        }
        catch (Exception ex)
        {
            node.PendingMappings = manifest.Units.Count;
            Warnings.Add("建立统一访问入口失败：" + ex.Message);
        }
        foreach (var missing in JoinPackageService.DescribeMissingShares(manifest))
        {
            if (!Warnings.Any(w => w.StartsWith(missing.Split('：')[0], StringComparison.OrdinalIgnoreCase)))
                Warnings.Add(missing);
        }

        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        JoinedManifest = manifest;
        JoinedMember = member;
        DialogResult = DialogResult.OK;
        Close();
    }
}