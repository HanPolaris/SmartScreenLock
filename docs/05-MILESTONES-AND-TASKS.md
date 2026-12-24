# 05 - 分阶段开发里程碑、任务拆解与验收清单

本文档专为 **Cursor / Codex** 设计，将全部开发工作拆分为 **4 个可独立编译与验收的里程碑（Milestone）**。AI 编程助手必须按顺序逐个完成并验证，禁止跳步。

---

## 推荐 NuGet 依赖包清单

| 项目 | NuGet 包 | 用途 |
| :--- | :--- | :--- |
| `SmartScreenLock.Core` | `CommunityToolkit.Mvvm` (可选或仅用于 App) | 模型与消息定义（尽量保持纯 BCL） |
| `SmartScreenLock.Platform` | `NAudio.Wasapi` | CoreAudio 音量静音/恢复与活跃音频电平检测 |
| `SmartScreenLock.App` | `WPF-UI` (`Wpf.Ui` 最新 3.x/4.x 稳定版) | Windows 11 Fluent 风格界面与导航控件 |
| `SmartScreenLock.App` | `CommunityToolkit.Mvvm` | MVVM Source Generators (`[ObservableProperty]`, `[RelayCommand]`) |
| `SmartScreenLock.App` | `Microsoft.Extensions.DependencyInjection` | 依赖注入容器 |
| `SmartScreenLock.App` | `H.NotifyIcon.Wpf` | 稳定的 WPF 系统托盘图标与右键菜单 |
| `SmartScreenLock.Tests` | `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, `NSubstitute` | 单元测试框架与 Mock |

> **注意**：`net8.0-windows10.0.19041.0` 已原生包含 WinRT Bluetooth、Radio、DeviceWatcher、SMTC API，**不要**额外安装过时的 `Microsoft.Windows.SDK.Contracts`。

---

## Milestone 1：工程骨架、核心状态机与双模息屏底座（MVP 核心）

### 任务列表
- [ ] **M1.1 初始化解决方案**：创建 `src/SmartScreenLock.sln` 及 4 个项目（`Core` / `Platform` / `App` / `Tests`），配置 `net8.0-windows10.0.19041.0`、`Nullable=enable`、DI 容器、单实例 `Mutex` 与全局异常兜底恢复（确保崩溃时重置 `SetThreadExecutionState` 并卸载钩子）。
- [ ] **M1.2 配置与日志服务**：实现 `ConfigService`（支持便携模式 `portable.flag` 自动识别、原子写盘、默认内置 3 套情景配置初始化）与 `EventLogService`（内存循环队列 + 本地按天滚动文件日志 + 自动清理过期日志）。
- [ ] **M1.3 无损电源服务（`PowerService`）**：实现 `GetLastInputInfo`（防 49 天溢出）、`GetSystemPowerStatus`、隐藏消息窗口监听 `WM_POWERBROADCAST` 与 `SessionSwitch`、固定线程调用 `SetThreadExecutionState`、`PostMessage(SC_MONITORPOWER)`、`LockWorkStation()`、`SetSuspendState()`。
- [ ] **M1.4 低级键鼠钩子与双模息屏**：
  - 实现 `LowLevelInputHookService`（支持单键、组合键、双击某键触发；拦截非唤醒键鼠；500ms 息屏防抖；**长按 Esc 3 秒紧急逃生**；忽略注入事件）。
  - 实现 `BlackoutOverlayWindow`（基于 Win32 `SetWindowPos` 物理像素跨 DPI 满屏覆盖 + `WS_EX_TOOLWINDOW` + 误按 3 次微弱防烧屏提示）与 `OverlayManager`。
  - 实现硬息屏模式（含 1500ms 节流重压背光）与软息屏/混合防误触模式切换。
- [ ] **M1.5 核心状态机与单元测试**：实现 `PowerStateMachine`（AC/DC 独立阶梯时间轴：空闲息屏 → 延迟锁屏 → 延迟睡眠/休眠；快捷息屏默认只息屏不锁屏；支持咖啡模式临时常亮）。在 `SmartScreenLock.Tests` 编写完整的状态机与热键匹配单元测试。
- [ ] **M1.6 最小可用托盘与基础界面**：搭建 `WPF-UI` 主窗口框架、`TrayIconManager`、总览看板基础版、`息屏与电源` 页及 `快捷键控制` 页（含冲突检测录制控件）。

### M1 验收标准
1. `dotnet build` 与 `dotnet test` 全部通过（0 Error）。
2. 设置“无活动 15 秒息屏、不锁屏不休眠”，实测 15 秒后进入息屏，挂机 5 分钟仍不锁屏、不休眠；期间按普通键/晃鼠标不会真正回到桌面，按下自定义亮屏键立即恢复。
3. 分别测试“硬息屏”与“软息屏/混合防误触”模式，验证 **长按 Esc 3 秒** 能可靠强制退出黑幕。
4. 按下自定义快速息屏键，立即息屏不锁屏；程序退出后检查 Windows 原生电源计划未被修改。

---

## Milestone 2：双模蓝牙离开自动锁屏（带独立总开关）

### 任务列表
- [ ] **M2.1 本机蓝牙适配器监控**：封装 `Windows.Devices.Radios.Radio`，实现蓝牙开关状态与飞行模式检测。
- [ ] **M2.2 双模蓝牙监控引擎（`DualModeBluetoothMonitor`）**：
  - 实现 `DeviceWatcher` 监听已配对经典蓝牙/BLE 的 `System.Devices.Aep.IsConnected`。
  - 实现 `BluetoothLEAdvertisementWatcher` 被动扫描 RSSI + 滑动窗口/EMA 平滑算法 + 信号丢失超时判定。
  - 实现设备发现服务（合并已配对设备与附近 BLE 设备，实时汇报 RSSI）。
- [ ] **M2.3 蓝牙锁屏协调器与测试**：实现 `BluetoothLockCoordinator`（受总开关 `BluetoothLock.Enabled` 控制；支持 `AllDisconnected` / `AnyDisconnected`；宽限倒计时；本机蓝牙关闭自动暂停；取消本次锁屏后需待设备重新连接后再重置触发状态）。编写 `BluetoothLockPolicyTests` 单元测试。
- [ ] **M2.4 蓝牙 UI 与宽限倒计时浮窗**：实现 `BluetoothPage`、设备扫描添加弹窗、右下角无焦点 `GraceCountdownWindow` 浮窗，并在托盘右键菜单与首页看板同步绑定**蓝牙检测总开关**。

### M2 验收标准
1. 关闭蓝牙总开关后，断开蓝牙设备不会触发任何锁屏或倒计时，后台不再扫描。
2. 开启蓝牙总开关并绑定蓝牙耳机/手环：断开连接或带设备走远超过 RSSI 阈值后，弹出右下角 15 秒宽限倒计时；宽限期内重连或点击“取消本次锁屏”能可靠中止锁屏；倒计时结束准确触发 Windows 锁屏。
3. 手动关闭电脑 Windows 系统蓝牙开关时，软件暂停蓝牙锁屏并在界面显示警告，**不发生误锁**。

---

## Milestone 3：智能防打扰豁免、多屏独立控制与隐私联动

### 任务列表
- [ ] **M3.1 智能豁免检测引擎**：
  - `FullscreenDetector`（`SHQueryUserNotificationState` + 前台窗口显示器全覆盖判定）。
  - `MediaCaptureDetector`（注册表 `ConsentStore` 摄像头/麦克风占用检测 + CoreAudio 音频活跃检测）。
  - `SystemLoadMonitor`（`GetSystemTimes` 算 CPU 占用 + `NetworkInterface` 算实时网速 + 30 秒持续防抖窗口）。
  - `ProcessMonitor`（轻量进程扫描 + 白名单分级 `BlockScreenOff` / `BlockSleepOnly`）。
  - 集成至 `PowerStateMachine`，并在 `SmartScreenLock.Tests` 补充 `ExemptionEngineTests`。
- [ ] **M3.2 息屏隐私联动**：实现 `CoreAudioVolumeService`（记录息屏前静音态 → 静音 → 亮屏还原）与 `MediaTransportService`（WinRT SMTC 仅在 `Playing` 时暂停）。
- [ ] **M3.3 多显示器独立控制**：实现 `DisplayTopologyService`（枚举多屏物理坐标、主副屏标识与 `DisplaySettingsChanged` 动态刷新），支持主屏继续工作而仅对选中副屏开启/关闭纯黑遮罩（双击副屏或按副屏热键解除）。
- [ ] **M3.4 对应 UI 页面完善**：实现 `ExemptionsPage`（含当前进程一键勾选白名单）、`MultiMonitorPage`（可视化多屏拓扑图与隐私联动开关）、完善首页看板实时豁免原因高亮显示。

### M3 验收标准
1. 浏览器全屏播放视频或开启摄像头/麦克风会议时，首页状态条准确显示豁免原因且不会误息屏。
2. 高网速下载或高 CPU 负载触发“仅阻止休眠”时，到点正常息屏但绝不进入睡眠/休眠。
3. 双屏不同 DPI（如 150% + 100%）环境下，副屏独立黑幕边缘严丝合缝无白边，且主屏正常操作不受影响。
4. 快捷息屏开启自动静音与暂停媒体时，息屏瞬间音乐暂停且静音，亮屏恢复原静音状态。

---

## Milestone 4：情景模式自动切换、日志看板与打包发布

### 任务列表
- [ ] **M4.1 情景模式与环境触发器**：实现 `ProfileScheduler`、`WifiSsidMonitor`（`wlanapi.dll`，妥善捕获 Win11 24H2 位置权限拒绝异常并提示用户）、时间段自动切换，优先级 `咖啡模式 > 手动覆盖 > Wi-Fi 触发 > 时间段触发 > 默认情景`。编写 `ProfileSchedulerTests`。
- [ ] **M4.2 完整日志中心与常规设置页**：实现 `LogsPage`（类型筛选、搜索、一键导出 `.txt`/`.json`、清空）、`SettingsPage`（开机自启注册表写入、可选管理员提权计划任务、主题切换、配置导入/导出、便携模式状态显示）。
- [ ] **M4.3 全面自测与单文件打包**：
  - 执行完整 `dotnet test`。
  - 使用 `dotnet publish` 输出单文件便携 EXE，在干净目录测试冷启动、便携模式、休眠唤醒后倒计时重置、长时间运行内存占用（目标 `< 60 MB`）。

### M4 验收标准
1. 托盘与首页可一键切换“办公隐私 / 居家挂机 / 出差省电”情景；连接对应 Wi-Fi 或到达设定时段时自动切换且记录日志。
2. 成功发布单文件 `SmartScreenLock.exe`，双击直接运行无需安装 .NET 运行时，支持无 UAC 普通权限自启与配置导入导出。

---

## 给 Cursor / Codex 的推荐分段提示词模板

开发时可依次发送以下指令：
1. **启动 M1**：`请阅读 AGENTS.md、docs/02-ARCHITECTURE.md、docs/03-WINDOWS-API-SPEC.md 和 docs/05-MILESTONES-AND-TASKS.md，完成 Milestone 1 的全部任务并运行 dotnet build 与 dotnet test 确保全绿。`
2. **启动 M2**：`请继续按 docs/05-MILESTONES-AND-TASKS.md 和 docs/03-WINDOWS-API-SPEC.md 第3节、docs/04-UI-UX-SPEC.md 第3.4节完成 Milestone 2（双模蓝牙锁屏与独立总开关），补齐单元测试并验证构建通过。`
3. **启动 M3**：`请完成 Milestone 3（智能防打扰豁免引擎、息屏隐私联动、多屏独立黑幕控制），补齐单元测试并验证构建通过。`
4. **启动 M4**：`请完成 Milestone 4（情景模式与 Wi-Fi/定时自动切换、事件日志中心、常规设置页与单文件发布脚本），运行全量测试并输出发布指南。`
