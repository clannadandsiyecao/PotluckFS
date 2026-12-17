<p align="center">
  <img src="assets/brand/potluckfs-logo-horizontal.png" alt="PotluckFS" width="560" />
</p>

# PotluckFS

**局域网共享文件夹管理工具** — 各出一份空间，共享一套目录。

PotluckFS 不把所有文件塞进某一台“服务器”的硬盘，而是把文件夹分散存放在各成员电脑上，再通过统一入口、Windows 共享、NTFS 权限、目录映射、操作记录、备份与安全迁移，让一组人像使用同一个共享盘一样协作。

> 当前版本：**v0.2.5**。在 v0.2.0 基础上强化了迁移、备份、恢复与修复的安全语义，并打通“创建共享 → 导出加入配置包 → 其他电脑加入”的主链路。v0.2.4 起桌面程序默认以普通权限启动，只在需要管理员的操作上按需请求 UAC；主用户可在“设置 → 局域网发现与加入码”开启局域网发现，其他电脑在“加入已有共享”中直接搜索并输入 6 位加入码加入，配置包方式仍然保留。v0.2.5 新增“清除共享”、修复审计配置写入、优化界面刷新与成员权限布局，并修正入口映射文案。

---

## 它解决什么问题

- **统一路径**：所有人看到相同的共享目录树；文件实际存放在哪台电脑，由存储单元记录。
- **各出空间**：每台电脑贡献一部分磁盘空间，空间不足时可以迁移文件夹到另一台在线电脑。
- **按人管权限**：主用户 / 副管理员 / 普通成员分级管理；文件夹权限精确到成员和操作级别。
- **操作可追溯**：读取 Windows 安全日志，按人员、电脑、时间、文件与操作类型查询并导出；区分“确定 / 疑似 / 无法确定”。
- **误删可恢复**：显示真实备份状态与快照完整性，可浏览快照并把单个文件恢复到原处或另存。
- **出错能自检**：检查共享、目录映射、审计策略、备份、计划任务与成员凭据，并只修复配置与映射，不碰业务文件。

它刻意**不做成另一个文件管理器**：日常文件操作仍在 Windows 资源管理器里完成，PotluckFS 只在初始化、权限、迁移、审计、恢复和排障时打开。

---

## 核心功能

| 模块 | 能力 |
|---|---|
| 初始化向导 | 创建共享名、选择本机存储目录、建立统一入口、只发布实际存储文件夹的 SMB 共享；按需勾选文件夹审核 / 计划任务 / 备份；计划任务默认不注册 |
| 加入已有共享 | 支持自动搜索同一局域网共享并输入 6 位加入码读取配置，也支持导入主用户导出的“加入配置包”（json）；选择成员身份并设置本机统一访问入口，建立目录引用并如实报告未发布共享或映射失败 |
| 成员与权限 | 添加 / 停用 / 移除成员；主用户可任命最多 2 名副管理员；按文件夹配置读 / 改 / 管理权限并提供影响预览 |
| 存储与迁移 | 查看各电脑容量与在线状态；支持“新增/登记共享文件夹”和“导出加入配置包”；迁移当前仅“复制到目标电脑并校验”，不切换归属、不删除源；源空间释放与自动清理已停用 |
| 操作记录 | 查询本机 Windows 安全日志并整理为可读事件；支持筛选、详情查看、CSV 导出和每日归档任务；区分确定、疑似与无法确定 |
| 文件恢复中心 | 显示最后成功备份时间、未备份修改、备份任务状态；列出可用快照并逐文件恢复或另存 |
| 检查与修复 | 默认只显示影响共享使用的必要问题；审计、备份、计划任务、Windows 共享环境等可选提醒收在“全部检查项”中，可逐项忽略；修复只执行真实系统操作并重新检测，不碰业务文件 |
| 托盘与计划任务 | 主用户默认不开启托盘自启，可主动提示开启；普通成员默认只注册计划任务，不弹托盘，不监听文件系统 |
| 配置导出 / 导入 | 换机或重装时只恢复共享设置与清单，不覆盖任何现有文件；永不导出明文密码 |
| CLI | `status` / `demo` / `sync` / `check` / `backup` / `audit-archive` / `cleanup` / `export-config` / `import-config` |

---

## 技术栈

- **C# / .NET 8**
- **WinForms**（自绘轻量 UI 组件，高 DPI 适配）
- **Windows 原生能力**：SMB 共享、NTFS ACL / SACL、符号链接、Robocopy、任务计划程序、Windows 安全日志
- **xUnit** 核心逻辑测试
- 无第三方 UI 框架依赖

### 解决方案结构

```text
PotluckFS.sln
├─ src/PotluckFS.Core          核心领域模型、清单存储、权限规则、健康检查、审计查询、演示数据
├─ src/PotluckFS.Windows       Windows 原生适配：共享/ACL/审核/SACL/符号链接/Robocopy/计划任务/备份/迁移
├─ src/PotluckFS.Cli           跨场景命令行工具
├─ src/PotluckFS.App           WinForms 桌面应用（自绘 UI、页面与向导）
├─ tests/PotluckFS.Core.Tests  核心逻辑单元测试
├─ assets/brand                Logo 与品牌素材
└─ docs                        架构、阶段验收与项目文档
```

### 数据存放位置

默认优先使用 `%ProgramData%\PotluckFS`，不可写时回退到 `%LocalAppData%\PotluckFS`；可通过环境变量 `POTLUCKFS_DATA_ROOT` 重定向（测试和演示推荐使用，避免污染真实数据）。

```text
<DataRoot>/
├─ cluster/manifest.json       权威清单：共享名、成员、节点、存储单元、权限、迁移记录、事件、设置
├─ local-state.json            本机状态：当前成员身份、最近同步时间
├─ nodes/<node-id>/            示例或本机节点存储根
├─ entry/<共享名>/             统一本地入口（由符号链接 / 目录引用组成）
├─ backups/                    备份快照
├─ audit-archive/              审计日志归档
├─ config-exports/             配置导出
└─ logs/                       后台任务日志
```

---

## 快速开始

### 环境要求与 Windows 共享设置

- Windows 10 / 11 x64（Windows 7 可通过 SMB2 + 账号密码访问，但已停止安全支持，不建议作为长期使用端）
- 开发构建：.NET 8 SDK
- 程序本身默认以普通权限启动（桌面快捷方式无需“以管理员身份运行”）；创建 SMB 共享、写 NTFS ACL/SACL、修改审核策略、注册计划任务、设置网络位置/防火墙规则/共享服务等系统级操作会在执行时单独弹出 UAC 授权。

PotluckFS 依赖 Windows 原生 SMB 共享，不内置文件服务器。软件关闭后已建立的共享仍由 Windows 的 Server（LanmanServer）服务提供，加入电脑通过 `\\主电脑名\共享名` 直接访问；软件只用于管理、发现、同步状态和修复。

**主用户电脑需要：**

- 网络位置设为“专用网络”，并与加入电脑在同一局域网/可信 VPN 内；
- Windows 服务 `Server (LanmanServer)` 正在运行并自动启动；
- Windows 防火墙在专用/域网络、本地子网放行 TCP 445（文件共享）；如需加入码搜索，放行 UDP 45889；
- Windows 账号有密码，保持“密码保护的共享”开启，不启用 Guest 匿名访问；
- 不需要右键文件夹 → 属性 → 共享去手动共享：软件登记文件夹时会在 UAC 授权后自动创建名为 `PotluckFS-u-xxxx` 的 SMB 共享；请不要重复手动共享同一目录或手改文件夹“安全”页权限。

**加入用户电脑需要：**

- 网络位置为“专用网络”，服务 `Workstation (LanmanWorkstation)` 运行；
- 首次访问主电脑共享时输入主电脑账号（`主电脑名\账号`）和密码并记住，或两台电脑建立同名同密码账号；
- 加入用户电脑的本地账号无法被主电脑直接识别，软件修复时会跳过，这是 Windows 工作组限制；
- 加入后的桌面快捷方式与“文档\PotluckFS_共享入口”映射只是指向共享地址，不复制文件；单个远端共享的桌面快捷方式直接指向 `\\主电脑名\共享名`；无管理员权限时入口映射自动改用普通 `.lnk` 快捷方式。

软件内“使用说明”页包含完整清单和连接测试；“检查与修复”页会检查 Windows 共享环境（网络位置、Server/Workstation 服务、防火墙、SMB2/3、Guest/密码保护）并允许忽略确认不需要的提醒。共享不会自动对公用网络开放，不会关闭防火墙或启用 SMB1/Guest。

### 构建与测试

```powershell
dotnet build PotluckFS.sln -c Release
dotnet test tests/PotluckFS.Core.Tests/PotluckFS.Core.Tests.csproj -c Release
```

### 运行演示模式

演示模式使用 `alice / bob / carol / dave` 与 `pc-a / pc-b / pc-c / pc-d` 等通用示例数据，不涉及任何真实个人信息：

```powershell
# 建议使用隔离数据目录
$env:POTLUCKFS_DATA_ROOT = "$env:TEMP\PotluckFS-Demo"
dotnet run --project src/PotluckFS.App -- --demo
```

演示模式右上角可切换不同成员身份，体验主用户、副管理员、普通成员的权限差异。

### 发布与分发 Windows 安装包

日常 `dotnet build` 生成的 `bin\Release\...\PotluckFS.exe` 依赖本机安装 .NET 8，只适合开发调试，不适合直接发给别人。

面向普通用户请生成以下两种产物（输出到 `release\`，该目录不提交 Git）：

```powershell
dotnet publish src/PotluckFS.App/PotluckFS.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false
```

- `PotluckFS-v0.2.5-win-x64-Setup.exe`：双击安装的安装包，安装到当前用户目录并创建桌面 / 开始菜单快捷方式，可在 Windows“已安装的应用”中卸载。
- `PotluckFS-v0.2.5-win-x64-portable.zip`：免安装便携版，解压后直接运行 `PotluckFS.exe`。

安装包不包含数字签名，首次运行时 Windows SmartScreen 可能提示“未知发布者”，选择“更多信息 → 仍要运行”即可。

### 上传到 GitHub

在 GitHub 新建一个空仓库（不要勾选初始化 README、.gitignore、License），然后在本地执行：

```powershell
cd PotluckFS-Desktop
git remote add origin https://github.com/<你的用户名>/<仓库名>.git
git branch -M main
git push -u origin main
```

首次推送会弹出浏览器登录。仓库只提交源码与文档；`Setup.exe` 超过 GitHub 普通文件 100 MB 限制，请在本仓库的 **Releases → Draft a new release** 中作为 Release 附件上传，而不是提交到源码里。

### 命令行工具

```powershell
$cli = "src\PotluckFS.Cli\bin\Debug\net8.0-windows\PotluckFS.Cli.exe"

& $cli demo                      # 在数据目录创建演示数据
& $cli status                    # 查看共享概况
& $cli sync                      # 同步本地入口目录引用
& $cli check                     # 执行健康检查
& $cli backup                    # 立即备份并校验
& $cli audit-archive             # 导出操作记录 CSV
& $cli cleanup                   # 已停用：不删除任何源目录
& $cli export-config <file>      # 导出配置
& $cli import-config <file>      # 导入配置（不覆盖文件）
```

> 首次体验若未开启开发者模式或未以管理员运行，本机符号链接可能创建失败并自动回退为目录联接（本机目录）或普通 `.lnk` 快捷方式（远端网络共享），不再要求管理员权限；仍不影响清单与演示数据查看。

---

## 首次使用流程（建议）

1. **主用户创建共享**：普通双击启动 PotluckFS（不用管理员运行）→ 创建新共享 → 填写共享名称 → 选择本机存放目录 → 配置备份（可跳过但会明确警告）→ 完成系统配置（需要时单独弹出 UAC 授权以发布 SMB 共享、配置审核和计划任务）。创建完成后会自动执行一次备份并校验。请先看软件内“使用说明”页确认主电脑网络位置、共享服务和防火墙满足要求。
2. **配置成员与权限**：在“成员与权限”添加成员，设置角色并检查各文件夹访问权限。
3. **其他成员加入**：主用户在“存储与迁移”点击“导出加入配置包”，把生成的 json 发给对方；对方在“加入已有共享”选择该配置包、自己的成员身份和本机统一访问入口，点击“加入共享”。
4. **按人员查操作记录**：在“操作记录”按成员 / 电脑 / 时间 / 类型 / 文件筛选，导出 CSV。
5. **验证跨机访问**：先把需要共享的文件夹登记并发布共享，确认其他电脑能通过本机统一入口访问同一份文件；迁移当前仅复制校验，不会自动切换归属或删除源。
6. **恢复测试**：在“文件恢复中心”确认快照存在并尝试恢复一个测试文件，确认真实保护状态。

---

## 角色权限

| 能力 | 主用户 | 副管理员（最多 2 名） | 普通成员 |
|---|---|---|---|
| 查看共享概况 / 检查结果 | ✓ | ✓ | ✓ |
| 管理成员 / 任命副管理员 / 修改共享名与审计策略 | ✓ | — | — |
| 修改文件夹权限 | ✓ | ✓ | — |
| 迁移存储单元 / 修复 / 备份 / 恢复 | ✓ | ✓ | —（恢复只读） |
| 导出 / 导入配置 | ✓ | — | — |
| 托盘后台常驻 | 默认关闭，可提示开启 | 可选 | 默认不启用，仅计划任务 |

---

## 真实边界与已知限制

Phase 0 已通过核心单元测试、CLI 冒烟与桌面端演示验证；以下边界必须在真实多电脑环境继续验收，不应被宣传为“已全自动”：

- **共享清单不是实时分布式数据库**：当前版本以本机权威清单和系统集成为核心，多台电脑之间同步清单 / 协调写入仍需按实际网络部署验证。
- **操作记录不是 100% 追溯**：Windows 事件依赖审核策略、SACL、日志容量与归档周期；Office 保存会生成临时文件，重命名 / 删除等事件需要关联分析，因此界面显示“确定 / 疑似 / 无法确定”并保留原始事件视图。
- **文件夹位置迁移后旧路径可用**：依赖统一入口中的目录引用更新；Windows 版本、权限与其他软件缓存行为需做真机验证。
- **系统集成需要权限**：SMB、ACL / SACL、审核策略、部分计划任务和符号链接在普通权限下可能失败，失败会如实反馈，不会静默忽略。
- **演示数据中的容量为示例值**：演示快照只包含少量示例文件，用于验证恢复流程，不代表大规模数据性能。
- **尚未包含**：Windows 安装包与开机托盘安装器、虚拟硬盘挂载、Office 临时草稿保护、大文件断点续传、PDF 全文索引、AI 知识库。

更多细节见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 与 [docs/PHASE0-CHECKLIST.md](docs/PHASE0-CHECKLIST.md)。

---

## 隐私声明

- 本仓库所有示例仅使用 `alice / bob / carol / dave`、`pc-a / pc-b / pc-c / pc-d` 与通用项目名，不包含任何开发者或用户的真实姓名、账号、设备名、路径或个人资料。
- PotluckFS 不向任何远程服务器上传文件、操作记录或配置。
- 访问凭据由 Windows 凭据管理器保管：加入向导或“使用说明”页可把主电脑账号密码写入本机 Windows 凭据管理器，双击桌面共享可直接打开而不再反复弹框；PotluckFS 配置、日志、导出包均不保存密码。

## 参与贡献

请阅读 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [SECURITY.md](SECURITY.md)。

## 许可证

[MIT License](LICENSE) © 2026 PotluckFS contributors