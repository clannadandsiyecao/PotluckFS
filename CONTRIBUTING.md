# 贡献指南

欢迎提交 Issue 与 Pull Request。

## 开发环境

- Windows 10 / 11 x64
- .NET 8 SDK
- 可选：PowerShell 7、Git

## 本地验证

提交前请确保：

```powershell
dotnet build PotluckFS.sln -c Release
dotnet test tests/PotluckFS.Core.Tests/PotluckFS.Core.Tests.csproj -c Release
```

如改动涉及 CLI 或桌面端流程，请使用隔离数据目录验证，避免影响真实数据：

```powershell
$env:POTLUCKFS_DATA_ROOT = "$env:TEMP\PotluckFS-Dev"
dotnet run --project src/PotluckFS.Cli -- demo
dotnet run --project src/PotluckFS.Cli -- status
dotnet run --project src/PotluckFS.Cli -- check
```

## 代码约定

- 保持 `.NET 8`、`nullable enable` 与现有命名风格；
- 核心逻辑放在 `PotluckFS.Core`，Windows 原生调用封装在 `PotluckFS.Windows`，界面层不直接拼接系统命令；
- 任何可能失败的系统操作必须返回明确结果，不静默忽略；
- 不修改业务文件的功能（如检查修复）不得触碰用户数据；
- 新增或修改核心规则时同步补充 `tests/PotluckFS.Core.Tests` 测试；
- 界面文案使用简体中文，保持简洁、明确，不承诺系统无法保证的行为。

## 隐私要求

- 提交内容、测试数据、截图、日志与文档中不得包含真实姓名、账号、设备名、个人路径、公司信息或任何开发者个人信息；
- 示例统一使用 `alice / bob / carol / dave`、`pc-a / pc-b / pc-c / pc-d` 与通用项目名；
- 不要在 Issue / PR 中粘贴真实日志中的账号或路径，请先脱敏。

## 提交信息

建议使用简短明确的动词开头，例如：

```text
fix(migration): 保留目标目录已有数据时中止迁移
feat(app): 增加备份失败强提醒
docs: 补充真实多机验收清单
```

## Pull Request

- 说明修改目的与影响范围；
- 列出已执行的构建 / 测试命令；
- 涉及系统集成的改动请注明权限要求与未验证的真实环境场景。