# Changelog

本项目遵循 [Semantic Versioning](https://semver.org/lang/zh-CN/)。

## [1.0.0] - 2026-12-04

首次公开发布。

### 新增

* `MBTLSave` 命令行工具（C#，不需要 .NET SDK）：`unlock` / `info` / `patch` / `backup` /
  `backups` / `restore` / `derive` / `decrypt` / `dump` / `diff` / `selftest`。
* 一键解锁：把 22 个角色的 683 个成就计数器拉到目标值，实测 **242 个特殊称号解锁 237 个**。
* 写后校验：写完把存档重新读回、重新推导密钥流、逐字段比对，失败返回非 0 退出码。
* 自动备份到 `%LOCALAPPDATA%\MbtlTitleUnlocker\backups\`（含路径哈希，多账号不冲突），
  不向游戏目录写任何文件。
* 只抬高不降低：已有进度不会被覆盖，重复执行是幂等的。
* 中文交互菜单（`Unlock-Titles.cmd`）+ 纯命令行两种用法。
* `data/achievement-slots.csv`（683 个计数器）与 `tools/Import-GameData.ps1`（从自己的游戏数据重新生成）。
* `selftest`：用合成存档离线验证整条链路，共 32 项断言；GitHub Actions 用同一套测试。
* 还原时跳过 `before_restore` 安全副本：连续执行两次 `restore` 不会把解锁后的状态又还原回来。
* 文档：`README.md`（中英）、`docs/SAVEFORMAT.md`（存档格式与推导过程）。

### 相比内部脚本的改进

* 统一的 CLI 与退出码，不再依赖 `F:\` 这类硬编码路径。
* 密钥流还原、解密、写回、校验全部在单个进程内完成，不再父子进程互相受限。
* 备份从「游戏目录里的 snapshots」改到用户目录，路径可配置。
* 去掉实验阶段的探针命令（probe / titles / missions），保留研究用的 `derive` / `diff` / `dump`。
* 修正头部字段偏移（marker 在 `0x18`、长度在 `0x1C`），并新增 `info` 的长度自检。
