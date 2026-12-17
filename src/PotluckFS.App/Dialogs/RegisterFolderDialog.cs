using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.App.Dialogs;

/// <summary>新增/登记本机共享文件夹：选择一个专用子目录，作为新的逻辑文件夹出现在统一访问入口中。</summary>
public sealed class RegisterFolderDialog : Form
{
    private readonly ClusterManifest _manifest;
    private readonly NodeInfo _localNode;
    private readonly TextBox _logicalBox;
    private readonly TextBox _physicalBox;

    public string LogicalPath { get; private set; } = string.Empty;
    public string PhysicalFolder { get; private set; } = string.Empty;

    public RegisterFolderDialog(ClusterManifest manifest, NodeInfo localNode)
    {
        _manifest = manifest;
        _localNode = localNode;
        Ui.EnableDpiScaling(this);
        Text = "新增 / 登记共享文件夹 — PotluckFS";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Theme.Font(9.25f);
        ClientSize = new Size(660, 380);

        var header = new Panel { Dock = DockStyle.Top, Height = 88, BackColor = Color.White };
        header.Controls.Add(new Label { Text = "新增 / 登记共享文件夹", AutoSize = true, Font = Theme.Font(15f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(26, 16) });
        header.Controls.Add(new Label { Text = $"存放电脑：{_localNode.DisplayName}。已有文件保持原位，不移动、不删除。", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(27, 54) });

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(26, 4, 26, 8), AutoScroll = true };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };

        stack.Controls.Add(new Label { Text = "入口中显示的名称（可包含子路径，例如 项目资料 或 项目资料/设计）", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 2, 0, 4) });
        _logicalBox = Ui.TextBox("例如 项目资料（不要以 \\ 开头）");
        _logicalBox.Width = 590;
        stack.Controls.Add(_logicalBox);

        stack.Controls.Add(new Label { Text = "本机实际文件夹（不要选磁盘根目录或系统目录）", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 12, 0, 4) });
        var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
        _physicalBox = Ui.TextBox("例如 D:\\团队共享\\项目资料");
        _physicalBox.Width = 470;
        var browse = Ui.SecondaryButton("选择…", 82);
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择要登记为共享文件夹的目录（不存在时会自动创建）", ShowNewFolderButton = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) _physicalBox.Text = dialog.SelectedPath;
        };
        pathRow.Controls.Add(_physicalBox);
        pathRow.Controls.Add(browse);
        stack.Controls.Add(pathRow);

        var note = Ui.Label("登记后：会在统一访问入口下建立同名映射；如以管理员身份运行，会立即把这个实际文件夹发布为 SMB 共享（只共享该文件夹，不共享整个磁盘或统一入口），并供其他电脑访问。未以管理员运行时会如实提示共享未发布。", 8.75f, FontStyle.Regular, Theme.TextMuted);
        note.MaximumSize = new Size(590, 0);
        note.Margin = new Padding(0, 12, 0, 0);
        stack.Controls.Add(note);
        body.Controls.Add(stack);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 60, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC), Padding = new Padding(20, 12, 18, 10) };
        var ok = Ui.PrimaryButton("登记", 104);
        ok.Height = 36;
        ok.Click += (_, _) => TryAccept();
        var cancel = Ui.SecondaryButton("取消", 86);
        cancel.Height = 36;
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        footer.Controls.Add(ok);
        footer.Controls.Add(cancel);

        Controls.Add(body);
        Controls.Add(header);
        Controls.Add(footer);
        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void TryAccept()
    {
        var logical = _logicalBox.Text.Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(logical))
        {
            MessageBox.Show(this, "请填写入口中显示的名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var seg in logical.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.IsNullOrWhiteSpace(seg) || seg == "." || seg == ".." || seg.IndexOfAny(invalid) >= 0)
            {
                MessageBox.Show(this, "名称中包含非法字符或无效路径段（. 或 ..）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        foreach (var unit in _manifest.Units)
        {
            var existing = unit.LogicalPath.Replace('\\', '/').Trim('/');
            if (existing.Equals(logical, StringComparison.OrdinalIgnoreCase) ||
                existing.StartsWith(logical + "/", StringComparison.OrdinalIgnoreCase) ||
                logical.StartsWith(existing + "/", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, $"与已登记文件夹“{unit.LogicalPath}”名称相同或互相包含，请换一个名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        var rawPhysical = _physicalBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawPhysical))
        {
            MessageBox.Show(this, "请选择本机实际文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!ValidatePhysicalFolder(rawPhysical, out var full, out var error))
        {
            MessageBox.Show(this, error, "文件夹不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        foreach (var unit in _manifest.Units)
        {
            if (string.IsNullOrWhiteSpace(unit.PhysicalPath)) continue;
            var owner = _manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (owner is null || !AppPaths.IsLocalNode(owner)) continue;
            var existingPath = Path.GetFullPath(unit.PhysicalPath);
            if (IsSameOrUnder(full, existingPath) || IsSameOrUnder(existingPath, full))
            {
                MessageBox.Show(this, $"所选文件夹与已登记文件夹“{unit.LogicalPath}”（{existingPath}）相同或互相包含。\n请为每个文件夹选择独立的目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        if (!string.IsNullOrWhiteSpace(_manifest.LocalEntryPath))
        {
            var entry = Path.GetFullPath(_manifest.LocalEntryPath);
            if (IsSameOrUnder(full, entry))
            {
                MessageBox.Show(this, "实际存储文件夹不能放在统一访问入口内部，请选择独立目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }

        LogicalPath = logical;
        PhysicalFolder = full;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static bool ValidatePhysicalFolder(string raw, out string full, out string error)
    {
        error = string.Empty;
        full = string.Empty;
        try { full = Path.GetFullPath(raw); }
        catch { error = "路径格式不正确。"; return false; }
        if (File.Exists(full)) { error = "所选路径是一个文件，请选择文件夹。"; return false; }
        var root = Path.GetPathRoot(full) ?? string.Empty;
        if (string.Equals(full.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            error = "不能直接共享整个磁盘根目录（例如 C:\\ 或 D:\\），请选择专用子文件夹。";
            return false;
        }
        var protectedDirs = new List<string>();
        void Add(Environment.SpecialFolder f)
        {
            var p = Environment.GetFolderPath(f);
            if (!string.IsNullOrWhiteSpace(p)) protectedDirs.Add(p);
        }
        Add(Environment.SpecialFolder.Windows);
        Add(Environment.SpecialFolder.ProgramFiles);
        Add(Environment.SpecialFolder.ProgramFilesX86);
        Add(Environment.SpecialFolder.CommonApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            if (string.Equals(full.TrimEnd('\\', '/'), userProfile.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                error = "不能直接共享整个用户目录，请选择其下的专用子文件夹。";
                return false;
            }
        }
        foreach (var dir in protectedDirs)
        {
            if (IsSameOrUnder(full, dir))
            {
                error = $"不能选择系统目录：{dir}。请选择专用子文件夹。";
                return false;
            }
        }
        if (IsSameOrUnder(full, AppPaths.DataRoot))
        {
            error = "不能把软件自身的数据目录登记为共享文件夹。请选择其他专用子文件夹。";
            return false;
        }
        return true;
    }

    private static bool IsSameOrUnder(string path, string parent)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var q = Path.GetFullPath(parent).TrimEnd('\\', '/');
        if (p.Equals(q, StringComparison.OrdinalIgnoreCase)) return true;
        return p.StartsWith(q + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}