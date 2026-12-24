# 自定义智能锁屏软件 (SmartScreenLock) — 开发交接文档库

本项目旨在开发一款运行于 **Windows 10 / 11** 的轻量级系统托盘工具——**自定义智能锁屏软件（SmartScreenLock）**，帮助用户在办公、挂机下载/跑任务、观影娱乐、多屏护眼与离席隐私保护等场景下，实现对电脑息屏、锁屏、休眠的精细化自动化控制。

## 目录结构

| 文件 | 用途 | 适用读者 |
| :--- | :--- | :--- |
| `AGENTS.md` | AI 编程助手（Codex / Cursor）总控规范、铁律与构建命令 | Cursor / Codex |
| `.cursorrules` | Cursor 自动加载的工程规则镜像 | Cursor |
| `docs/01-PRD.md` | 完整产品需求文档（核心功能 + 6 大扩展场景 + 边界条件） | 产品 / 开发者 / AI |
| `docs/02-ARCHITECTURE.md` | 系统分层架构、状态机设计、数据模型与 `config.json` Schema | 架构师 / AI |
| `docs/03-WINDOWS-API-SPEC.md` | Win32 / WinRT 底层实现详规（电源、双模息屏、钩子、双模蓝牙、豁免引擎、音频/Wi-Fi） | 开发者 / AI |
| `docs/04-UI-UX-SPEC.md` | WPF-UI Fluent 页面布局、托盘菜单树、遮罩层与交互规范 | 前端/UI / AI |
| `docs/05-MILESTONES-AND-TASKS.md` | 4 阶段里程碑拆解、原子开发任务、测试验证与单文件打包指引 | Cursor / Codex |
| `DEVELOPMENT_SPEC_FULL.md` | 合并汇总版完整开发文档（便于人工通读或单文件引用） | 人类审阅 / 单文件交接 |

## 如何使用本仓库交接给 Cursor / Codex

### 方式一：在 Cursor 中打开本文件夹（推荐）
1. 用 Cursor 直接打开本目录，Cursor 会自动识别 `.cursorrules` 与 `AGENTS.md`。
2. 在 Composer / Agent 模式中输入类似指令：
   > 请先阅读 `AGENTS.md` 和 `docs/05-MILESTONES-AND-TASKS.md`，按里程碑顺序从 **Milestone 1** 开始搭建解决方案并实现核心状态机与电源/双模息屏底座，完成后执行 `dotnet build` 和 `dotnet test` 验证。
3. 每完成一个里程碑，人工运行桌面程序验证对应验收项，再指令 Cursor 继续下一个 Milestone。

### 方式二：交接给 Codex
1. 将本目录作为 Codex 工作区（Codex 会自动加载根目录 `AGENTS.md`）。
2. 按 Milestone 逐个派发任务，每次要求引用对应的 `docs/0x-*.md` 章节并附上测试验证结果。

### 方式三：单文件快速导入
若只需一次性粘贴或附加单份文档，可直接引用根目录的 `DEVELOPMENT_SPEC_FULL.md`。
