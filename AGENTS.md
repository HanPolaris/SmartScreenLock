# AGENTS.md — 自定义智能锁屏软件 (SmartScreenLock) 开发规范

本文件供 **Codex**、**Cursor** 及其他 AI 编程助手在开发本仓库时自动遵循。开始编写任何代码前，请务必先阅读本规范与 `docs/` 目录下的对应文档。

## 1. 项目概述

- **项目名称**：自定义智能锁屏软件（工程名：`SmartScreenLock`）
- **目标平台**：Windows 10 (Build 19041+) / Windows 11 (x64)
- **技术栈**：C# / `.NET 8.0` (`net8.0-windows10.0.19041.0`)、WPF、`WPF-UI` (Fluent Design)、`CommunityToolkit.Mvvm`、`Microsoft.Extensions.DependencyInjection`、`H.NotifyIcon.Wpf`
- **运行模式**：绿色便携单文件 EXE、系统托盘常驻、100% 离线本地 JSON 配置、默认普通用户权限运行（可选管理员模式）

## 2. 文档导航（按需精准读取）

- 产品需求与边界条件：`docs/01-PRD.md`
- 系统架构、状态机与配置 Schema：`docs/02-ARCHITECTURE.md`
- Windows Win32/WinRT 底层实现规范：`docs/03-WINDOWS-API-SPEC.md`
- UI/UX 页面与托盘交互规范：`docs/04-UI-UX-SPEC.md`
- 分阶段开发任务与验收标准：`docs/05-MILESTONES-AND-TASKS.md`
- 汇总版总览文档（人工审阅用）：`DEVELOPMENT_SPEC_FULL.md`

## 3. 核心架构与工程铁律

1. **严禁破坏系统电源计划**：
   - 必须采用无损托管模式，仅通过 `SetThreadExecutionState` 动态阻止系统自带息屏/休眠。
   - **禁止**调用 `powercfg` 篡改用户原有的 Windows 电源计划。
   - 程序退出、异常崩溃（`AppDomain.UnhandledException` / `DispatcherUnhandledException`）或关闭自定义策略时，必须重置 `SetThreadExecutionState(ES_CONTINUOUS)`。
2. **防锁死兜底不可妥协**：
   - 在软息屏 / 混合防误触模式下，低级键鼠钩子（`WH_KEYBOARD_LL` / `WH_MOUSE_LL`）**绝对不能**导致系统无响应或用户无法恢复桌面。
   - 必须保证：
     1. 钩子回调执行时间 `< 5ms`（禁止在钩子回调内做 IO、日志写盘或同步锁等待，一律投递异步事件）。
     2. 内置紧急逃生通道：**长按 `Esc` 3 秒** 或系统级 `Ctrl + Alt + Del` 必须强制销毁黑屏遮罩、卸载拦截钩子并恢复光标与音量。
     3. 所有钩子资源必须封装在 `IDisposable` 中，应用退出时强制 `UnhookWindowsHookEx`。
3. **蓝牙锁屏防误触原则**：
   - 必须受总开关 `BluetoothLock.Enabled` 控制；关闭时完全停止扫描器与设备监听，零后台耗电。
   - 监听本机蓝牙适配器开关状态（`Windows.Devices.Radios.Radio`）：当本机主动关闭蓝牙或进入飞行模式时，默认**暂停**蓝牙断连锁屏，禁止误锁用户。
   - 任何锁屏动作触发前必须经过可配置的宽限倒计时（默认 15 秒），宽限期内重连立即取消锁屏。
4. **MVVM 与解耦约束**：
   - `SmartScreenLock.Core` 负责状态机、策略评估、配置模型与接口定义，**不得**直接引用 WPF UI 控件（`System.Windows.Controls`）。
   - 所有 Win32 / WinRT 平台调用封装在 `SmartScreenLock.Platform` 中并通过接口注入，便于 `SmartScreenLock.Tests` 进行单元测试（特别是状态机转移与豁免规则引擎）。
5. **单实例与便携性**：
   - 启动时通过命名 `Mutex`（`Global\SmartScreenLock_SingleInstance` 或 `Local\SmartScreenLock_SingleInstance`）保证单实例；二次启动时唤醒已有实例主窗口。
   - 若可执行文件同级目录存在 `portable.flag` 文件，则读写同级目录 `config.json` 与 `logs/`；否则读写 `%AppData%\SmartScreenLock\`。

## 4. 编码规范

- 使用 C# 12 特性（文件范围命名空间 `namespace ...;`、主构造函数、集合表达式、`record`），开启 `<Nullable>enable</Nullable>` 与 `<ImplicitUsings>enable</ImplicitUsings>`。
- Win32 P/Invoke 统一使用 `[LibraryImport]`（.NET 8 源生成，支持 AOT/裁剪友好）或集中封装在 `SmartScreenLock.Platform/Native/` 目录，禁止散落在 ViewModel 中。
- 所有异步方法遵循 `Async` 后缀并传播 `CancellationToken`；UI 线程更新统一通过 `IDispatcherService` 调度。
- 禁止吞掉异常：关键后台服务（状态机、蓝牙监听、钩子、电源监控）发生异常必须写入结构化事件日志并确保安全降级。

## 5. 分阶段开发指令（Cursor / Codex 执行指南）

请严格按照 `docs/05-MILESTONES-AND-TASKS.md` 的 **Milestone 1 → Milestone 2 → Milestone 3 → Milestone 4** 顺序推进：
- 每完成一个 Milestone，必须运行 `dotnet build` 与 `dotnet test` 全部通过后再进入下一阶段。
- 不要试图在单次提交中跳过核心状态机与底层验证直接堆砌全部 UI 页面。

## 6. Git 版本控制

- 每项功能更新或问题修复在构建和测试通过后单独提交，提交说明写明改动及其目的。
- 提交前检查暂存差异，只提交本次改动，不混入其他未完成的修改、用户配置、日志或发布产物。
- 默认仅在本地提交，未经用户明确要求不推送到远程仓库。

## 7. 常用构建与测试命令

```powershell
# 还原与构建
dotnet build src/SmartScreenLock.sln -c Debug

# 运行单元测试
dotnet test src/SmartScreenLock.sln --verbosity normal

# 发布单文件便携版 (Windows x64)
dotnet publish src/SmartScreenLock.App/SmartScreenLock.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true
```
