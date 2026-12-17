# 更新记录

## v0.2.0 — 2026-12-17

### 新增

- 全新的 C# .NET 8 + WinForms 桌面端（自绘 UI、高 DPI 适配）
- 六个页面：共享概况、成员与权限、存储与迁移、操作记录、文件恢复中心、检查与修复
- 首次向导：创建共享、加入共享、安全迁移、快照恢复
- Windows 原生集成：SMB 共享、NTFS ACL/SACL、审核策略、符号链接、Robocopy、计划任务、安全日志查询
- 完整 CLI：`status / demo / sync / check / backup / audit-archive / cleanup / export-config / import-config`
- 后台任务启动参数：`--task sync|backup|audit-archive|check|cleanup`、`--demo`、`--tray`
- 备份允许跳过但强提醒；迁移默认立即释放源数据，可勾选保留 24 小时
- 主用户托盘自启默认不开启、可提示开启；普通成员默认只注册计划任务
- 主用户可任命最多 2 名副管理员
- 核心单元测试 19 项
- 品牌资产：应用图标、多尺寸 ICO、横版 Logo
- 项目文档、MIT 许可证、GitHub Actions 构建工作流