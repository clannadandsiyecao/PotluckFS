using PotluckFS.App.UIControls;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class WelcomePage : PageBase
{
    public WelcomePage(AppSession session, MainForm host) : base(session, host)
    {
        RefreshData();
    }

    public override void RefreshData()
    {
        if (Session.Manifest is not null) return;
        ClearBlocks();
        AddBlock(BuildHero(), 22);
        AddBlock(BuildActions(), 18);
        AddBlock(BuildNotes(), 0);
    }

    private Control BuildHero()
    {
        var panel = new Panel { Height = 190, BackColor = Color.Transparent };
        var logo = new PictureBox
        {
            Size = new Size(92, 92),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent,
            Left = 12,
            Top = 22
        };
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "potluckfs-icon.png");
        if (File.Exists(iconPath)) logo.Image = Image.FromFile(iconPath);
        panel.Controls.Add(logo);

        var title = new Label
        {
            Text = "PotluckFS",
            AutoSize = true,
            Font = Theme.Font(26f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.Transparent,
            Location = new Point(124, 30)
        };
        var sub = new Label
        {
            Text = "局域网共享文件夹管理工具 · 各出一份空间，共享一套目录",
            AutoSize = true,
            Font = Theme.Font(10.5f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            Location = new Point(126, 82)
        };
        var intro = new Label
        {
            Text = "所有人看到同一套目录，日常直接用 Windows 资源管理器读写；\nPotluckFS 只负责初始化、权限、存储迁移、操作记录、备份恢复与检查修复。",
            AutoSize = true,
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.Transparent,
            Location = new Point(126, 116)
        };
        panel.Controls.Add(title);
        panel.Controls.Add(sub);
        panel.Controls.Add(intro);
        return panel;
    }

    private Control BuildActions()
    {
        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            Height = 236,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var create = BuildActionCard(
            "创建新共享",
            "我是主用户，第一次使用",
            "设置共享名称与本地入口，添加成员，\n配置审计、备份与计划任务。",
            "开始创建", true, () => Host.OpenInitWizard());
        create.Dock = DockStyle.Fill;
        create.Margin = new Padding(0, 0, 8, 0);

        var join = BuildActionCard(
            "加入已有共享",
            "主用户已经创建好共享",
            "输入主节点地址与邀请码，\n在本机建立同名入口并映射存储目录。",
            "开始加入", false, () => Host.OpenJoinWizard());
        join.Dock = DockStyle.Fill;
        join.Margin = new Padding(8, 0, 0, 0);

        table.Controls.Add(create, 0, 0);
        table.Controls.Add(join, 1, 0);
        return table;
    }

    private CardPanel BuildActionCard(string title, string kicker, string desc, string buttonText, bool primary, Action onClick)
    {
        var card = new CardPanel { Padding = new Padding(26, 24, 26, 22) };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        var kickerLabel = Ui.Label(kicker, 8.75f, FontStyle.Bold, primary ? Theme.Primary : Theme.Secondary);
        kickerLabel.Margin = new Padding(0, 0, 0, 8);
        var titleLabel = Ui.Label(title, 15f, FontStyle.Bold, Theme.TextPrimary);
        titleLabel.Margin = new Padding(0, 0, 0, 8);
        var descLabel = Ui.Label(desc, 9.25f, FontStyle.Regular, Theme.TextSecondary);
        descLabel.AutoSize = true;
        descLabel.MaximumSize = new Size(420, 0);
        descLabel.Margin = new Padding(0, 0, 0, 18);
        stack.Resize += (_, _) =>
        {
            int width = Math.Max(160, stack.ClientSize.Width - 2);
            if (descLabel.MaximumSize.Width != width) descLabel.MaximumSize = new Size(width, 0);
        };
        var button = primary ? Ui.PrimaryButton(buttonText, 128) : Ui.SecondaryButton(buttonText, 128, Theme.Primary);
        button.Height = 38;
        button.Click += (_, _) => onClick();
        stack.Controls.Add(kickerLabel);
        stack.Controls.Add(titleLabel);
        stack.Controls.Add(descLabel);
        stack.Controls.Add(button);
        card.Controls.Add(stack);
        return card;
    }

    private CardPanel BuildNotes()
    {
        var card = new CardPanel { Height = 214, Padding = new Padding(24, 18, 24, 16) };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        var title = Ui.Label("它是怎么工作的", 10.5f, FontStyle.Bold);
        title.Margin = new Padding(0, 0, 0, 8);
        stack.Controls.Add(title);
        var bullets = new[]
        {
            Ui.Label("• 前置条件：所有电脑已接入同一个局域网，可通过 IP 或主机名互相访问（软件不负责创建局域网）。", 9f, FontStyle.Regular, Theme.TextSecondary),
            Ui.Label("• 每台电脑有同名本地入口，入口下的文件夹是指向存放电脑的符号链接；移动文件夹只改幕后映射，路径不变。", 9f, FontStyle.Regular, Theme.TextSecondary),
            Ui.Label("• 文件默认只存一份；操作记录依赖 Windows 审核策略与 SACL；误删恢复依赖定时备份。", 9f, FontStyle.Regular, Theme.TextSecondary)
        };
        foreach (var bullet in bullets)
        {
            bullet.AutoSize = true;
            bullet.MaximumSize = new Size(1000, 0);
            stack.Controls.Add(bullet);
        }
        stack.Resize += (_, _) =>
        {
            int width = Math.Max(240, stack.ClientSize.Width - 4);
            foreach (var bullet in bullets)
                if (bullet.MaximumSize.Width != width) bullet.MaximumSize = new Size(width, 0);
        };

        var demoLink = new LinkLabel
        {
            Text = "没有多台电脑？载入演示数据先体验界面 →",
            AutoSize = true,
            LinkColor = Theme.Primary,
            ActiveLinkColor = Theme.PrimaryHover,
            Font = Theme.Font(9f, FontStyle.Bold),
            BackColor = Color.Transparent,
            Margin = new Padding(0, 10, 0, 0)
        };
        demoLink.LinkClicked += (_, _) => Host.LoadDemo();
        stack.Controls.Add(demoLink);
        card.Controls.Add(stack);
        return card;
    }
}