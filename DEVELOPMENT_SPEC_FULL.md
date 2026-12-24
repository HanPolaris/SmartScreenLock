# 自定义智能锁屏软件 (SmartScreenLock) — 完整开发交接总览文档

> **文档说明**：本文档汇总了 `AGENTS.md` 及 `docs/01~05` 的完整产品需求、系统架构、Windows 底层实现细节、UI/UX 规范与分阶段里程碑，供人工全面审阅或单文件直接交付给 **Cursor / Codex**。日常迭代开发建议直接按目录引导 AI 阅读 `AGENTS.md` 与 `docs/` 分模块文件。

---

## 一、项目定位与核心技术选型

| 维度 | 选定方案 |
| :--- | :--- |
| **软件名称** | 自定义智能锁屏软件（解决方案名：`SmartScreenLock`） |
| **目标平台** | Windows 10 (Build 19041+) / Windows 11 (x64) |
| **技术栈** | C# 12 / `.NET 8.0` (`net8.0-windows10.0.19041.0`) + WPF + `WPF-UI` (Fluent Design) + `CommunityToolkit.Mvvm` + `H.NotifyIcon.Wpf` + `NAudio.Wasapi` |
| **电源接管方式** | 无损动态托管（`SetThreadExecutionState`），不修改 Windows 原生电源计划，退出/崩溃自动恢复 |
| **息屏模式** | 双模式自由切换：**硬息屏（省电优先）** / **软息屏与混合防误触（零闪烁防误触优先）** |
| **权限与分发** | 默认普通用户权限运行（无 UAC 弹窗，设置页提供可选管理员模式）、100% 离线本地 JSON、绿色便携单文件 EXE、开机静默自启到托盘 |

---

## 二、完整功能需求清单

### 2.1 核心需求
1. **分电源模式无活动阶梯控制（AC 接通电源 vs DC 使用电池 独立配置）**：
   - **阶段 1（无活动 → 息屏）**：自定义键鼠无活动多久息屏（10 秒 ~ 240 分钟 / 从不）。
   - **阶段 2（息屏 → 延迟锁屏，可选开关）**：关闭则保持**只息屏不锁屏**；开启则息屏 `Y` 分钟后执行 `LockWorkStation()`。
   - **阶段 3（息屏/锁屏 → 延迟睡眠或休眠，可选开关）**：关闭则保持**不休眠/不睡眠**；开启则持续 `Z` 分钟后进入 **Sleep** 或 **Hibernate**。
2. **双模式息屏引擎**：
   - **硬息屏（省电优先）**：发送 `SC_MONITORPOWER = 2` 物理关闭显示器背光，配合低级钩子拦截非唤醒输入并在误触闪亮时经 1500ms 节流再次关屏。
   - **软息屏 / 混合防误触（零闪烁防误触优先）**：基于物理像素在目标显示器生成全屏纯黑置顶窗口 + 隐藏鼠标 + 低级钩子彻底吞掉非唤醒键鼠；可选叠加发送 `SC_MONITORPOWER = 2`，实现绝不泄露画面、无多屏重连错位且兼顾省电。
3. **自定义键盘快捷息屏 & 自定义按键亮屏**：
   - 支持 **单键**、**组合键**、**修饰键/按键双击（<=350ms）** 三种触发方式，录入时进行冲突检测。
   - **快速息屏（不锁屏）**：默认只息屏不锁屏不休眠（可选勾选继承当前情景的延迟锁屏/休眠倒计时）；进入息屏后提供 `500ms` 按键松手防抖。
   - **自定义亮屏键**：支持单键/组合键/双击亮屏，也支持关闭此项恢复“任意键/鼠标亮屏”。
   - **防锁死紧急逃生（不可关闭）**：**长按 `Esc` 键 3 秒** 或系统级 **`Ctrl + Alt + Del`** 强制销毁黑幕并卸载钩子。
4. **双模蓝牙设备断开自动锁屏（带独立总开关）**：
   - 主界面看板与系统托盘均提供**蓝牙检测总开关**，关闭时完全停止扫描与监听。
   - **双模检测**：支持已配对经典蓝牙/BLE 连接状态监听（`DeviceWatcher` + `System.Devices.Aep.IsConnected`）+ BLE 信号距离感知（`BluetoothLEAdvertisementWatcher` 被动扫描 RSSI + 滑动窗口/EMA 平滑 + 信号丢失超时）。
   - 支持多设备策略（`AllDisconnected` 全部断开才锁 / `AnyDisconnected` 任一断开即锁）。
   - 支持可配置宽限倒计时（默认 15 秒）+ 右下角无焦点提醒浮窗（带“取消本次锁屏”按钮，取消后需设备重新连接后再断开才再次触发）。
   - **本机蓝牙开关保护阀**：通过 `Windows.Devices.Radios.Radio` 监测，本机主动关闭蓝牙或飞行模式时自动暂停蓝牙锁屏，防止误锁。

### 2.2 扩展场景需求
5. **智能防打扰 / 场景豁免引擎**（区分 `BlockScreenOff 阻止息屏` 与 `BlockSleepOnly 允许息屏但阻止休眠`）：
   - 全屏视频/游戏/PPT 演示检测（`SHQueryUserNotificationState` + 前台窗口显示器覆盖检测）。
   - 音视频会议保护（读取注册表 `ConsentStore` 摄像头/麦克风活跃状态 + 可选 CoreAudio 音频活动检测）。
   - 进程白名单（可从当前运行进程一键勾选，并分别指定阻止息屏或仅阻止休眠）。
   - 高 CPU（`GetSystemTimes`）与高网速（`NetworkInterface`）连续 30 秒保活：默认**允许息屏省电，但阻止系统休眠**，适配夜间挂机下载/编译/训练。
6. **一键“咖啡模式（临时常亮）”**：托盘右键与首页一键开启（30 分钟 / 1 小时 / 2 小时 / 永久），临时禁止息屏与休眠，托盘图标切换常亮角标。
7. **息屏隐私联动动作**：息屏时可选自动静音（`IAudioEndpointVolume`，亮屏还原息屏前状态）与智能暂停媒体播放（WinRT SMTC，仅在 `Playing` 状态发送暂停）。
8. **多显示器独立控制**：支持全部显示器息屏，也支持仅对选中的副屏开启纯黑遮罩（不拦截全局键鼠，主屏继续办公或观影；双击副屏或按副屏快捷键解除）。
9. **情景模式与环境自动切换**：内置“办公隐私 / 居家挂机 / 出差省电”预设，支持托盘一键切换，并支持按 **Wi-Fi SSID**（`wlanapi.dll`，妥善处理 Win11 24H2 位置权限异常）与 **时间段** 自动切换。
10. **实时状态看板与事件日志**：首页实时展示倒计时、电源状态、蓝牙在线/RSSI 状态及“当前触发了哪条豁免规则”；事件日志中心支持按类型筛选、本地滚动保留 7 天与一键导出。

---

## 三、架构分层与状态机

### 3.1 解决方案结构
- `SmartScreenLock.Core`：纯 .NET 8 业务逻辑（模型、接口、`PowerStateMachine`、`BluetoothLockCoordinator`、`ExemptionEngine`、`ProfileScheduler`、热键校验），零 WPF/Win32 依赖。
- `SmartScreenLock.Platform`：`net8.0-windows10.0.19041.0`，封装全部 Win32 P/Invoke 与 WinRT 服务（电源、低级钩子、双模蓝牙、全屏/音视频/负载监控、CoreAudio/SMTC、Wi-Fi SSID、多屏拓扑、开机自启）。
- `SmartScreenLock.App`：WPF + `WPF-UI` Fluent 界面、MVVM ViewModels、`H.NotifyIcon.Wpf` 托盘管理、`BlackoutOverlayWindow` 与 `GraceCountdownWindow`。
- `SmartScreenLock.Tests`：xUnit + NSubstitute 单元测试，覆盖状态机、豁免规则、蓝牙锁屏策略、热键匹配与情景调度。

### 3.2 核心状态机流转
- **主状态**：`Active` ↔ `KeepAwake`（咖啡模式）；`Active` → `ScreenOff_Auto` / `ScreenOff_Manual` → `Locked` → `Sleeping`。
- **系统事件联动**：
  - `SessionLock`：立即销毁黑屏遮罩与输入拦截，暂停空闲息屏与蓝牙重复触发。
  - `SessionUnlock` / `PBT_APMRESUMEAUTOMATIC`：重置空闲计时器，平滑恢复监控。
  - 进程退出 / 未处理异常：`try-finally` 强制调用 `SetThreadExecutionState(ES_CONTINUOUS)` 并卸载所有 `WH_KEYBOARD_LL` / `WH_MOUSE_LL` 钩子。

---

## 四、关键 Windows 底层实现避坑红线

1. **`SetThreadExecutionState` 线程亲和性**：必须在同一专用常驻线程中调用并每 30 秒续期，严禁在随机线程池线程调用。
2. **`GetLastInputInfo` 溢出处理**：使用 `unchecked((uint)Environment.TickCount - plii.dwTime)` 避免开机超 49.7 天回绕异常。
3. **非阻塞关屏指令**：使用 `PostMessage` 或 `SendMessageTimeout(..., SMTO_ABORTIFHUNG, 500, ...)` 发送 `SC_MONITORPOWER = 2`，且快捷息屏需延迟 `300ms` 等按键弹起再关屏。
4. **低级钩子性能与安全**：回调执行时间 `< 5ms`（零阻塞 IO）、保持回调委托强引用防 GC 回收、忽略 `LLKHF_INJECTED` / `LLMHF_INJECTED` 注入事件、永远保留 `长按 Esc 3秒` 与 `Ctrl+Alt+Del` 逃生通道。
5. **多屏异构 DPI 黑幕对齐**：`BlackoutOverlayWindow` 必须使用 Win32 `SetWindowPos` 物理像素坐标覆盖显示器，避免不同缩放比下边缘漏光。
6. **蓝牙隐私随机 MAC**：在 UI 引导用户优先将手机/手表在 Windows 系统蓝牙中完成配对，再添加至信任列表。

---

## 五、四阶段交付里程碑（给 Cursor / Codex 执行顺序）

1. **Milestone 1（核心底座 MVP）**：搭建 4 项目解决方案、配置/日志服务、无损电源托管、低级键鼠钩子（含长按 Esc 逃生）、双模息屏、主状态机及单元测试、托盘与基础页面。
2. **Milestone 2（双模蓝牙锁屏）**：本机 Radio 状态保护阀、经典蓝牙/BLE `DeviceWatcher` + BLE RSSI 平滑扫描、独立总开关、多设备规则与宽限倒计时浮窗、单元测试。
3. **Milestone 3（智能豁免 + 多屏 + 隐私联动）**：全屏/摄像头麦克风/高负载/进程白名单豁免引擎、CoreAudio 静音恢复 + SMTC 智能暂停媒体、多屏拓扑与副屏独立黑幕、单元测试。
4. **Milestone 4（情景自动化 + 日志 + 打包发布）**：Wi-Fi SSID / 时间段情景自动切换、日志筛选导出、常规设置与可选管理员自启、单文件绿色便携 EXE 构建发布与全量验收。

### 发布命令参考
```powershell
dotnet publish src/SmartScreenLock.App/SmartScreenLock.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true
```
