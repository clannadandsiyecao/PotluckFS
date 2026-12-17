using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class RestoreDialog : BaseDialog
{
    private readonly BackupSnapshot _snapshot;
    private readonly ClusterManifest _manifest;
    private readonly ListBox _fileList;
    private readonly TextBox _destinationBox;
    private readonly Label _resultLabel;
    private readonly CheckBox _preCopy;
    private List<string> _files;

    public bool Restored { get; private set; }

    public RestoreDialog(ClusterManifest manifest, BackupSnapshot snapshot)
        : base("浏览与恢复备份", $"{snapshot.LogicalPath} · 快照时间 {Formatting.FullTime(snapshot.Timestamp)} · {snapshot.FileCount} 个文件 · {Formatting.Bytes(snapshot.SizeBytes)}", 720, 560)
    {
        _snapshot = snapshot;
        _manifest = manifest;
        _files = BackupService.ListSnapshotFiles(snapshot.DirectoryPath);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.White };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

        root.Controls.Add(new Label { Text = "快照内文件（选择要恢复的文件）", AutoSize = true, Font = Theme.Font(9.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White }, 0, 0);
        _fileList = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = Theme.Font(9.25f),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(0xFB, 0xFC, 0xFE),
            ForeColor = Theme.TextPrimary
        };
        foreach (var file in _files) _fileList.Items.Add(file);
        if (_fileList.Items.Count > 0) _fileList.SelectedIndex = 0;
        root.Controls.Add(_fileList, 0, 1);

        var destRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White, Padding = new Padding(0, 6, 0, 0) };
        destRow.Controls.Add(new Label { Text = "恢复目标：", AutoSize = true, Font = Theme.Font(9f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 7, 6, 0) });
        _destinationBox = Ui.TextBox("恢复到的完整路径");
        _destinationBox.Width = 500;
        var browse = Ui.SecondaryButton("另存为路径…", 104);
        browse.Click += (_, _) => ChooseDestination();
        destRow.Controls.Add(_destinationBox);
        destRow.Controls.Add(browse);
        root.Controls.Add(destRow, 0, 2);

        var bottomRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        _preCopy = new CheckBox { Text = "如果目标文件已存在，先保存一份“恢复前备份”再覆盖", AutoSize = true, Checked = true, BackColor = Color.White, ForeColor = Theme.TextSecondary, Font = Theme.Font(8.75f) };
        _resultLabel = new Label { Text = string.Empty, AutoSize = true, ForeColor = Theme.Success, BackColor = Color.White, Font = Theme.Font(8.75f, FontStyle.Bold), Margin = new Padding(12, 4, 0, 0) };
        bottomRow.Controls.Add(_preCopy);
        bottomRow.Controls.Add(_resultLabel);
        root.Controls.Add(bottomRow, 0, 3);
        ContentArea.Controls.Add(root);
        ContentArea.Padding = new Padding(24, 4, 24, 8);

        _fileList.SelectedIndexChanged += (_, _) => UpdateDestination();

        var close = AddCancel("关闭");
        var restoreHere = AddPrimary("恢复到原位置", 124);
        restoreHere.Click += (_, _) => Restore(restoreHere, restoreOriginal: true);
        var restoreAs = Ui.SecondaryButton("另存到指定路径", 132);
        restoreAs.Height = 36;
        restoreAs.Margin = new Padding(8, 0, 0, 0);
        restoreAs.Click += (_, _) => Restore(restoreAs, restoreOriginal: false);
        Footer.Controls.Add(restoreAs);
        CancelButton = close;
    }

    private string GetOriginalDestination(string relative)
    {
        var unit = _manifest.Units.FirstOrDefault(u => u.Id == _snapshot.UnitId);
        if (unit is null) return string.Empty;
        return Path.Combine(AppPaths.ResolveUnitPath(_manifest, unit), relative);
    }

    private void UpdateDestination()
    {
        if (_fileList.SelectedItem is null) return;
        var relative = _fileList.SelectedItem.ToString()!;
        // 默认另存到“文档\PotluckFS恢复”下的独立位置，避免一键误覆盖正在使用的文件。
        var folder = _snapshot.LogicalPath.Trim('\\', '/').Replace('\\', '_').Replace('/', '_');
        if (string.IsNullOrWhiteSpace(folder)) folder = _snapshot.UnitId;
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS恢复", folder, _snapshot.Id);
        _destinationBox.Text = Path.Combine(baseDir, relative);
    }

    private void ChooseDestination()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "选择恢复到的位置",
            FileName = _fileList.SelectedItem is null ? "恢复文件" : Path.GetFileName(_fileList.SelectedItem.ToString()!),
            Filter = "所有文件 (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _destinationBox.Text = dialog.FileName;
    }

    private void Restore(RoundedButton button, bool restoreOriginal)
    {
        if (_fileList.SelectedItem is null)
        {
            MessageBox.Show(this, "请选择快照内的文件。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var relative = _fileList.SelectedItem.ToString()!;
        string destination;
        if (restoreOriginal)
        {
            try { destination = GetOriginalDestination(relative); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法解析该文件夹当前的原位置：" + ex.Message + "\n请改用“另存到指定路径”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(destination))
            {
                MessageBox.Show(this, "找不到该文件夹当前的登记位置，无法恢复到原位置；请改用“另存到指定路径”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(_destinationBox.Text))
            {
                MessageBox.Show(this, "请填写恢复目标路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            destination = _destinationBox.Text.Trim();
        }
        if (File.Exists(destination))
        {
            var answer = MessageBox.Show(this, $"{(restoreOriginal ? "原位置" : "目标位置")}已存在文件：\n{destination}\n\n是否覆盖？所有更改都会如实记录。" + (_preCopy.Checked ? "\n（覆盖前会先保存一份“恢复前备份”；若保存失败则不会覆盖）" : "\n（未勾选恢复前备份，覆盖后不可找回原文件）"),
                "确认覆盖", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }
        var result = BackupService.RestoreFile(_snapshot.DirectoryPath, relative, destination, _preCopy.Checked);
        if (result.Success)
        {
            Restored = true;
            _resultLabel.ForeColor = Theme.Success;
            _resultLabel.Text = string.IsNullOrWhiteSpace(result.PreRestoreCopy) ? "已恢复。" : "已恢复，并保存了恢复前备份。";
            if (_manifest.Members.Count > 0)
            {
                var actor = _manifest.Members.FirstOrDefault(m => m.DisplayName == Environment.UserName) ?? ManifestService.GetMaster(_manifest);
                if (actor is not null) ManifestService.AddLog(_manifest, actor, "恢复文件", relative, "成功", Path.GetFileName(destination));
            }
            button.Text = "已恢复";
        }
        else
        {
            _resultLabel.ForeColor = Theme.Danger;
            _resultLabel.Text = "恢复失败：" + result.Message;
        }
    }
}