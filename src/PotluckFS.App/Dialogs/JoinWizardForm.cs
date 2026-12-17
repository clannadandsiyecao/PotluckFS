using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class JoinWizardForm : Form
{
    private readonly TextBox _packageBox;
    private readonly TextBox _displayNameBox;
    private readonly ComboBox _memberCombo;
    private readonly TextBox _accountBox;
    private readonly TextBox _masterUserBox;
    private readonly TextBox _masterPasswordBox;
    private readonly TextBox _entryBox;
    private readonly Button _joinButton;
    private readonly Label _statusLabel;
    private readonly Label _previewLabel;
    private readonly CancellationTokenSource _lifetime = new();
    private ClusterManifest? _package;
    private List<Member> _candidates = new();
    private string? _discoveredJson;
    private string? _discoveryAddress;
    private string? _discoveryClusterId;
    private string? _discoveryJoinCode;
    private bool _requestMode;
    private bool _closed;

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
        ClientSize = new Size(700, 760);

        var header = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Color.White, Padding = new Padding(28, 16, 28, 8) };
        header.Controls.Add(new Label { Text = "加入已有共享", AutoSize = true, Font = Theme.Font(16f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(28, 16) });
        header.Controls.Add(new Label { Text = "自动搜索同一局域网共享，搜索后直接申请加入并由主用户批准；也可用配置包加入", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(29, 50) });

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(28, 4, 28, 10), AutoScroll = true };
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Color.White };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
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
                _discoveredJson = null;
                _discoveryAddress = null;
                _discoveryClusterId = null;
                _discoveryJoinCode = null;
                _packageBox.Text = dialog.FileName;
                LoadPackage();
            }
        };
        browseRow.Controls.Add(_packageBox);
        browseRow.Controls.Add(browse);

        _displayNameBox = Ui.TextBox("你的显示名，例如 alice", WindowsProcess.CurrentUserDisplayName());
        _displayNameBox.Width = 390;

        _memberCombo = Ui.ComboBox(new[] { "请先搜索局域网共享或选择加入配置包…" }, 390);
        _memberCombo.Width = 390;
        _memberCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _memberCombo.FlatStyle = FlatStyle.Standard;
        _memberCombo.SelectedIndexChanged += OnMemberSelectionChanged;

        _accountBox = Ui.TextBox("自动获取本机 Windows 账号", CurrentAccount());
        _accountBox.Width = 390;
        _accountBox.ReadOnly = true;
        _accountBox.TabStop = false;
        _accountBox.BackColor = Color.FromArgb(0xF3, 0xF5, 0xF8);
        _accountBox.ForeColor = Theme.TextSecondary;

        _masterUserBox = Ui.TextBox("主电脑的 Windows 用户名（可选，例如 11859）");
        _masterUserBox.Width = 390;
        _masterPasswordBox = Ui.TextBox("主电脑访问密码（可选，只保存到本机凭据管理器）");
        _masterPasswordBox.Width = 390;
        _masterPasswordBox.UseSystemPasswordChar = true;
        var credentialNote = Ui.Label("填写后，加入成功时会把主电脑账号密码保存到本机 Windows 凭据管理器，双击桌面共享快捷方式可直接打开，不再弹出账号密码框。密码不写入配置、不上传、不发给主用户；留空则首次打开时由 Windows 提示输入。", 8.25f, FontStyle.Regular, Theme.TextMuted);
        credentialNote.MaximumSize = new Size(390, 0);

        _entryBox = Ui.TextBox("本机统一访问入口路径", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口"));
        _entryBox.Width = 350;
        var entryRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
        var entryBrowse = Ui.SecondaryButton("选择…", 78);
        entryBrowse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) _entryBox.Text = d.SelectedPath; };
        entryRow.Controls.Add(_entryBox);
        entryRow.Controls.Add(entryBrowse);

        int row = 0;
        table.Controls.Add(LabelFor("加入配置包"), 0, row); table.Controls.Add(browseRow, 1, row++);
        table.Controls.Add(LabelFor("我的显示名"), 0, row); table.Controls.Add(_displayNameBox, 1, row++);
        table.Controls.Add(LabelFor("Windows 账号（自动）"), 0, row); table.Controls.Add(_accountBox, 1, row++);
        table.Controls.Add(LabelFor("主电脑账号（可选）"), 0, row); table.Controls.Add(_masterUserBox, 1, row++);
        table.Controls.Add(LabelFor("主电脑密码（可选）"), 0, row); table.Controls.Add(_masterPasswordBox, 1, row++);
        table.Controls.Add(new Panel { Height = 1, BackColor = Color.Transparent }, 0, row);
        table.Controls.Add(credentialNote, 1, row++);
        table.Controls.Add(LabelFor("我的成员身份"), 0, row); table.Controls.Add(_memberCombo, 1, row++);
        table.Controls.Add(LabelFor("本机统一访问入口"), 0, row); table.Controls.Add(entryRow, 1, row++);

        var loadRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 10, 0, 8) };
        var loadButton = Ui.SecondaryButton("读取并检查配置包", 164);
        loadButton.Click += (_, _) => LoadPackage();
        var searchButton = Ui.SecondaryButton("搜索局域网共享", 148);
        searchButton.Click += async (_, _) => await SearchLanAsync();
        loadRow.Controls.Add(loadButton);
        loadRow.Controls.Add(searchButton);
        _statusLabel = new Label { Text = "请选择配置包，或点击“搜索局域网共享”自动发现；也可用加入配置包。", AutoSize = true, MaximumSize = new Size(610, 0), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 6, 0, 4) };
        table.Controls.Add(loadRow, 0, row); table.SetColumnSpan(loadRow, 2); row++;
        table.Controls.Add(_statusLabel, 0, row); table.SetColumnSpan(_statusLabel, 2); row++;

        _previewLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(610, 0),
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 4, 0, 0),
            Text = "使用步骤：\n1. 主用户在“设置 → 局域网发现与加入码”开启发现并把 6 位加入码告知你；\n2. 点击“搜索局域网共享”，选择共享并输入加入码；无需主用户预先添加成员，填写“我的显示名”和本机 Windows 账号后点击“申请加入”；\n3. 主用户在主电脑“成员与权限 → 加入申请”中点击批准后，本窗口会自动完成加入；若被拒绝会明确提示。\n4. 搜不到时，请主用户导出加入配置包发给你，再在“我的成员身份”选择配置包中已登记的成员加入。\n\n说明：可在上方“主电脑账号/密码（可选）”填写主电脑共享账号，加入时自动保存到本机 Windows 凭据管理器，双击桌面共享可直接打开而不再弹账号密码框；软件自身配置与日志不保存密码，也不会把密码发给主用户。留空则首次打开时由 Windows 提示输入并勾选“记住”。"
        };
        table.Controls.Add(_previewLabel, 0, row); table.SetColumnSpan(_previewLabel, 2);
        body.Controls.Add(table);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 62, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC), Padding = new Padding(24, 12, 20, 12) };
        _joinButton = Ui.PrimaryButton("加入共享", 110);
        _joinButton.Height = 36;
        _joinButton.Enabled = false;
        _joinButton.Click += async (_, _) => await CompleteJoinAsync();
        FormClosed += (_, _) => { _closed = true; try { _lifetime.Cancel(); } catch { } };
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

    private static string CurrentAccount()
    {
        var account = WindowsProcess.CurrentUserAccount();
        return string.IsNullOrWhiteSpace(account) ? $"{Environment.MachineName}\\{Environment.UserName}" : account;
    }

    private void MemberChanged()
    {
        if (_requestMode) return;
        var index = _memberCombo.SelectedIndex;
        if (index >= 0 && index < _candidates.Count)
            _accountBox.Text = string.IsNullOrWhiteSpace(_candidates[index].WindowsAccount)
                ? $"{Environment.MachineName.ToLowerInvariant()}\\{WindowsProcess.CurrentUserDisplayName()}"
                : _candidates[index].WindowsAccount;
    }

    private void LoadPackage()
    {
        var path = _packageBox.Text.Trim().Trim('"');
        string json;
        var isLan = false;
        if (_discoveredJson is not null && _discoveryAddress is not null && path.StartsWith("局域网：", StringComparison.Ordinal))
        {
            json = _discoveredJson;
            isLan = true;
        }
        else
        {
            _discoveredJson = null;
            _discoveryAddress = null;
            _discoveryClusterId = null;
            _discoveryJoinCode = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "请先选择加入配置包文件，或点击“搜索局域网共享”。";
                _joinButton.Enabled = false;
                return;
            }
            _statusLabel.ForeColor = Theme.TextSecondary;
            _statusLabel.Text = "正在读取配置包…";
            Application.DoEvents();
            if (!File.Exists(path))
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "找不到配置包文件。";
                _joinButton.Enabled = false;
                return;
            }
            try { json = File.ReadAllText(path); }
            catch (Exception ex)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "读取失败：" + ex.Message;
                _joinButton.Enabled = false;
                return;
            }
        }
        if (ApplyPackageJson(json, isLan))
        {
            _statusLabel.ForeColor = Theme.Success;
            _statusLabel.Text = isLan
                ? "已发现共享，请填写显示名和 Windows 账号后点击“申请加入”，等待主用户批准。"
                : "读取成功，请选择成员身份并点击“加入共享”。";
        }
    }

    private async Task SearchLanAsync()
    {
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = "正在搜索局域网中的共享（约 3 秒）…";
        _joinButton.Enabled = false;
        Application.DoEvents();
        var found = await DiscoveryService.SearchAsync(3000);
        if (found.Count == 0)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "未发现共享。请确认主用户已打开 PotluckFS，并在“设置 → 局域网发现与加入码”开启发现、双方在同一网段；跨网段或无法发现时请使用加入配置包。";
            return;
        }
        DiscoveryAnnouncement? chosen;
        if (found.Count == 1)
        {
            chosen = found[0];
        }
        else
        {
            using var pick = new DiscoveryPickDialog(found);
            if (pick.ShowDialog(this) != DialogResult.OK || pick.Selected is null) return;
            chosen = pick.Selected;
        }
        string code;
        using (var codeDialog = new JoinCodeDialog(chosen))
        {
            if (codeDialog.ShowDialog(this) != DialogResult.OK) return;
            code = codeDialog.JoinCode;
        }
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = "正在验证加入码并读取共享配置…";
        Application.DoEvents();
        var response = await DiscoveryService.FetchAsync(chosen.Address, code, clusterId: chosen.ClusterId);
        if (!response.Ok || string.IsNullOrWhiteSpace(response.PackageJson))
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = string.IsNullOrWhiteSpace(response.Message) ? "通过局域网读取共享配置失败。" : response.Message;
            return;
        }
        _discoveredJson = response.PackageJson;
        _discoveryAddress = chosen.Address;
        _discoveryClusterId = chosen.ClusterId;
        _discoveryJoinCode = code;
        _packageBox.Text = $"局域网：{chosen.ShareName}（{chosen.MasterHostName} / {chosen.Address}）";
        if (ApplyPackageJson(_discoveredJson, requestMode: true))
        {
            _statusLabel.ForeColor = Theme.Success;
            _statusLabel.Text = "已发现共享，请填写显示名和 Windows 账号后点击“申请加入”，等待主用户批准。";
        }
    }

    private bool ApplyPackageJson(string json, bool requestMode = false)
    {
        try
        {
            var manifest = ClusterStore.Deserialize(json);
            if (manifest is null || manifest.IsDemo || manifest.Members.Count == 0 || manifest.Nodes.Count == 0)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "配置内容无效或不是主用户导出的加入配置。";
                _joinButton.Enabled = false;
                return false;
            }
            _requestMode = requestMode;
            _package = manifest;
            _candidates = manifest.Members.Where(m => m.IsActive && m.Role != MemberRole.Master).ToList();
            // 每个共享使用独立的入口目录，避免本机同时加入多个共享时目录链接相互混杂。
            var safeName = string.Concat(manifest.ShareName.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
            if (string.IsNullOrWhiteSpace(safeName)) safeName = "共享";
            _entryBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口", safeName);
            _memberCombo.Items.Clear();
            if (requestMode)
            {
                _accountBox.Text = CurrentAccount();
                _memberCombo.Enabled = false;
                _memberCombo.Items.Add("无需预先添加，主用户批准后自动加入");
                _memberCombo.SelectedIndex = 0;
                _joinButton.Text = "申请加入";
            }
            else
            {
                _memberCombo.Enabled = true;
                foreach (var member in _candidates)
                    _memberCombo.Items.Add($"{member.DisplayName} · {Formatting.Role(member.Role)}");
                if (_candidates.Count == 0)
                {
                    _statusLabel.ForeColor = Theme.Danger;
                    _statusLabel.Text = "配置包里没有可加入的普通成员或副管理员。请用“搜索局域网共享”直接申请加入，或让主用户先在成员列表添加成员后再导出配置包。";
                    _joinButton.Enabled = false;
                    _previewLabel.Text = "无法加入：配置包中除主用户外没有成员。";
                    _joinButton.Text = "加入共享";
                    return false;
                }
                _memberCombo.SelectedIndex = 0;
                _joinButton.Text = "加入共享";
            }
            var missing = JoinPackageService.DescribeMissingShares(manifest);
            var host = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
            var masterMember = manifest.Members.FirstOrDefault(x => x.IsActive && x.Role == MemberRole.Master);
            if (string.IsNullOrWhiteSpace(_masterUserBox.Text) && masterMember is not null && !string.IsNullOrWhiteSpace(masterMember.WindowsAccount))
                _masterUserBox.Text = masterMember.WindowsAccount;
            var missingText = missing.Count == 0
                ? "所有已登记文件夹都已记录共享名。\n"
                : $"注意：有 {missing.Count} 个文件夹尚未发布共享，加入后这些文件夹会如实显示不可用：\n  - {string.Join("\n  - ", missing.Take(5))}{(missing.Count > 5 ? "\n  - …" : string.Empty)}\n";
            if (requestMode)
            {
                _previewLabel.Text =
                    $"共享名称：{manifest.ShareName}\n" +
                    $"主节点：{host?.DisplayName ?? manifest.MasterNodeId}（{(string.IsNullOrWhiteSpace(host?.HostName) ? "未记录主机名" : host.HostName)}）\n" +
                    $"现有成员：{manifest.Members.Count(m => m.IsActive)} 人 · 存储文件夹：{manifest.Units.Count} 个\n" +
                    $"本机统一访问入口将设置为：{_entryBox.Text.Trim()}\n" +
                    missingText +
                    "\n加入方式：点击“申请加入”后，主用户会在主电脑“成员与权限 → 加入申请”看到你的申请；点击批准后本窗口自动完成加入，无需主用户预先添加成员。";
            }
            else
            {
                _previewLabel.Text =
                    $"共享名称：{manifest.ShareName}\n" +
                    $"主节点：{host?.DisplayName ?? manifest.MasterNodeId}（{(string.IsNullOrWhiteSpace(host?.HostName) ? "未记录主机名" : host.HostName)}）\n" +
                    $"成员：{manifest.Members.Count(m => m.IsActive)} 人 · 存储文件夹：{manifest.Units.Count} 个\n" +
                    $"本机统一访问入口将设置为：{_entryBox.Text.Trim()}\n" +
                    missingText +
                    "\n点击“加入共享”后会保存配置并尝试在本机建立统一访问入口；失败项会明确列出，不会假装成功。";
            }
            _joinButton.Enabled = true;
            return true;
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "读取失败：" + ex.Message;
            _joinButton.Enabled = false;
            return false;
        }
    }

    private void OnMemberSelectionChanged(object? sender, EventArgs e) => MemberChanged();

    private bool TryValidateEntry(out string entryPath)
    {
        entryPath = string.Empty;
        var entryRaw = _entryBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(entryRaw))
        {
            MessageBox.Show(this, "请填写本机统一访问入口路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        try { entryPath = Path.GetFullPath(entryRaw); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "入口路径格式不正确：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (File.Exists(entryPath))
        {
            MessageBox.Show(this, "统一访问入口路径已存在同名文件，请选择文件夹路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        var root = Path.GetPathRoot(entryPath) ?? string.Empty;
        if (string.Equals(entryPath.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "统一访问入口不能设置为磁盘根目录，请选择专用子文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        return true;
    }

    private async Task CompleteJoinAsync()
    {
        if (_package is null) return;
        if (!TryValidateEntry(out var entryPath)) return;
        if (_requestMode && string.IsNullOrWhiteSpace(_accountBox.Text))
            _accountBox.Text = CurrentAccount();
        var account = _accountBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(account))
        {
            MessageBox.Show(this, "请填写本机 Windows 账号。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_requestMode)
        {
            await SubmitAndWaitForApprovalAsync(entryPath, account);
            return;
        }

        var index = _memberCombo.SelectedIndex;
        if (index < 0 || index >= _candidates.Count)
        {
            MessageBox.Show(this, "请选择你的成员身份。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var member = _candidates[index];
        if (string.IsNullOrWhiteSpace(member.WindowsAccount)) member.WindowsAccount = account;
        FinalizeJoin(_package, member, entryPath);
    }

    private async Task SubmitAndWaitForApprovalAsync(string entryPath, string account)
    {
        var displayName = _displayNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(displayName))
        {
            MessageBox.Show(this, "请填写“我的显示名”，主用户批准时会看到这个名字。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (displayName.Length > 40)
        {
            MessageBox.Show(this, "显示名不能超过 40 个字符。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(_discoveryAddress) || string.IsNullOrWhiteSpace(_discoveryClusterId) || string.IsNullOrWhiteSpace(_discoveryJoinCode))
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "当前不是通过局域网搜索发现的共享，无法提交加入申请。请重新搜索，或使用加入配置包。";
            return;
        }

        _joinButton.Enabled = false;
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = "正在向主用户发送加入申请…";
        Application.DoEvents();
        var submit = await DiscoveryService.SubmitJoinRequestAsync(
            _discoveryAddress, _discoveryClusterId, _discoveryJoinCode,
            displayName, Environment.MachineName, account);
        if (_closed || IsDisposed) return;
        if (!submit.Ok)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = string.IsNullOrWhiteSpace(submit.Message) ? "发送加入申请失败。" : submit.Message;
            _joinButton.Enabled = true;
            return;
        }
        if (submit.RequestStatus == "已批准" && !string.IsNullOrWhiteSpace(submit.PackageJson))
        {
            CompleteApproved(submit.PackageJson, submit.MemberId, entryPath, account, displayName);
            return;
        }
        if (submit.RequestStatus != "待处理")
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = string.IsNullOrWhiteSpace(submit.Message) ? "主用户未能受理本次申请。" : submit.Message;
            _joinButton.Enabled = true;
            return;
        }

        var requestId = submit.RequestId;
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (!_closed && !IsDisposed && DateTime.UtcNow < deadline)
        {
            try { await Task.Delay(1200, _lifetime.Token); }
            catch (OperationCanceledException) { return; }
            if (_closed || IsDisposed) return;
            _statusLabel.ForeColor = Theme.TextSecondary;
            _statusLabel.Text = "已提交加入申请，等待主用户在“成员与权限 → 加入申请”中点击批准…（最长等待约 3 分钟）";
            var status = await DiscoveryService.QueryJoinStatusAsync(_discoveryAddress, _discoveryClusterId, _discoveryJoinCode, requestId);
            if (_closed || IsDisposed) return;
            if (!status.Ok) continue;
            if (status.RequestStatus == "已批准" && !string.IsNullOrWhiteSpace(status.PackageJson))
            {
                CompleteApproved(status.PackageJson, status.MemberId, entryPath, account, displayName);
                return;
            }
            if (status.RequestStatus == "已拒绝")
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "主用户已拒绝本次加入申请。";
                _joinButton.Enabled = true;
                _joinButton.Text = "重新申请";
                return;
            }
        }
        if (_closed || IsDisposed) return;
        _statusLabel.ForeColor = Theme.Warning;
        _statusLabel.Text = "主用户尚未处理本次申请。可保持此窗口打开后再次点击“申请加入（重试）”；重复申请不会重复创建。";
        _joinButton.Enabled = true;
        _joinButton.Text = "申请加入（重试）";
    }

    private void CompleteApproved(string packageJson, string memberId, string entryPath, string account, string displayName)
    {
        ClusterManifest? manifest;
        try { manifest = ClusterStore.Deserialize(packageJson); }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "主用户批准的配置无法解析：" + ex.Message;
            _joinButton.Enabled = true;
            return;
        }
        if (manifest is null)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "主用户返回的配置内容无效。";
            _joinButton.Enabled = true;
            return;
        }
        var member = manifest.Members.FirstOrDefault(m => m.IsActive && string.Equals(m.Id, memberId, StringComparison.OrdinalIgnoreCase))
                     ?? manifest.Members.FirstOrDefault(m => m.IsActive && m.Role != MemberRole.Master
                         && !string.IsNullOrWhiteSpace(m.WindowsAccount)
                         && string.Equals(m.WindowsAccount, account, StringComparison.OrdinalIgnoreCase))
                     ?? manifest.Members.FirstOrDefault(m => m.IsActive && m.Role != MemberRole.Master
                         && m.DisplayName.StartsWith(displayName, StringComparison.OrdinalIgnoreCase))
                     ?? manifest.Members.Where(m => m.IsActive && m.Role != MemberRole.Master).OrderByDescending(m => m.JoinedAt).FirstOrDefault();
        if (member is null)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "主用户返回的配置中找不到已批准的新成员，请让主用户确认批准记录后重试。";
            _joinButton.Enabled = true;
            return;
        }
        if (string.IsNullOrWhiteSpace(member.WindowsAccount)) member.WindowsAccount = account;
        FinalizeJoin(manifest, member, entryPath);
    }

    private void FinalizeJoin(ClusterManifest manifest, Member member, string entryPath)
    {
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
        // 刚完成审批通信，主节点当前在线；后续由局域网在线心跳持续更新。
        var masterNode = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
        if (masterNode is not null && !AppPaths.IsLocalNode(masterNode))
        {
            masterNode.IsOnline = true;
            masterNode.LastSeenAt = DateTimeOffset.Now;
        }

        manifest.LocalEntryPath = entryPath;
        manifest.IsDemo = false;
        manifest.LastChecks = new List<CheckResult>();

        Warnings.Clear();
        if (masterNode is not null && !string.IsNullOrWhiteSpace(masterNode.HostName))
        {
            var masterUser = _masterUserBox.Text.Trim();
            var masterPassword = _masterPasswordBox.Text;
            if (masterUser.Length > 0 && masterPassword.Length > 0)
            {
                var saved = WindowsCredentialService.SaveSmbCredential(masterNode.HostName, masterUser, masterPassword);
                if (!saved.Success) Warnings.Add(saved.Message);
                _masterPasswordBox.Text = string.Empty;
            }
        }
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

        try
        {
            DesktopShortcutService.CreateForShare(DesktopShortcutService.ResolveShortcutName(manifest), DesktopShortcutService.ResolveShareTarget(manifest, entryPath));
        }
        catch (Exception ex)
        {
            Warnings.Add("桌面快捷方式创建失败：" + ex.Message);
        }

        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        JoinedManifest = manifest;
        JoinedMember = member;
        DialogResult = DialogResult.OK;
        Close();
    }
}