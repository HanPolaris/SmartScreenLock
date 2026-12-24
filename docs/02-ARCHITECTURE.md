# 02 - 系统架构、状态机与数据模型设计

本文档定义 **SmartScreenLock** 的分层架构、工程目录结构、核心状态机流转图，以及本地 JSON 配置 Schema。

---

## 1. 分层架构与解决方案结构

采用清晰的三层解耦架构，将业务逻辑与 Windows 底层 API / WPF 界面彻底隔离，确保核心状态机和规则引擎可 100% 单元测试。

```text
src/
├── SmartScreenLock.sln
├── SmartScreenLock.Core/                  # 纯 .NET 8 类库（零 WPF / Win32 依赖）
│   ├── Models/                            # 配置实体、状态快照、日志条目、设备信息
│   ├── Enums/                             # PowerState, ScreenOffMode, LockStage, ProfileTrigger...
│   ├── Interfaces/                        # 平台抽象接口 (IPowerService, IInputHookService, IBluetoothMonitor...)
│   ├── StateMachine/                      # 核心息屏/锁屏/休眠状态机 (PowerStateMachine)
│   ├── Services/                          # 配置管理、豁免决策引擎、情景调度器、事件日志服务
│   └── Validation/                        # 快捷键冲突检测、配置边界校验
│
├── SmartScreenLock.Platform/              # Windows 10/11 平台实现 (net8.0-windows10.0.19041.0)
│   ├── Native/                            # Win32 P/Invoke 声明 (User32, Kernel32, PowrProf, Shell32, Wlanapi)
│   ├── Power/                             # PowerService (SetThreadExecutionState, SC_MONITORPOWER, Lock, Suspend)
│   ├── Input/                             # LowLevelInputHookService (WH_KEYBOARD_LL, WH_MOUSE_LL, 热键解析与防锁死)
│   ├── Bluetooth/                         # DualModeBluetoothMonitor (WinRT Classic/BLE + AdvertisementWatcher RSSI + Radio)
│   ├── Exemptions/                        # FullscreenDetector, MediaCaptureDetector, SystemLoadMonitor, ProcessMonitor
│   ├── Automation/                        # CoreAudioVolumeService, MediaTransportService (SMTC)
│   ├── Environment/                       # WifiSsidMonitor, SessionStateMonitor, DisplayTopologyService
│   └── Startup/                           # RegistryStartupService, TaskSchedulerElevatedService
│
├── SmartScreenLock.App/                   # WPF 桌面端 (WPF-UI Fluent + MVVM)
│   ├── App.xaml / App.xaml.cs             # DI 容器、单实例 Mutex、全局异常兜底清理
│   ├── Views/                             # MainWindow, DashboardPage, PowerRulesPage, HotkeysPage, BluetoothPage,
│   │                                      # ExemptionsPage, MultiMonitorPage, ProfilesPage, LogsPage, SettingsPage
│   ├── Overlays/                          # BlackoutOverlayWindow (全屏/副屏纯黑遮罩), GraceCountdownWindow (蓝牙锁屏浮窗)
│   ├── ViewModels/                        # CommunityToolkit.Mvvm ViewModels
│   ├── Tray/                              # TrayIconManager (H.NotifyIcon.Wpf 托盘菜单与图标状态)
│   └── Services/                          # WpfDispatcherService, ToastNotificationService, OverlayManager
│
└── SmartScreenLock.Tests/                 # xUnit + NSubstitute 单元测试
    ├── PowerStateMachineTests.cs
    ├── ExemptionEngineTests.cs
    ├── BluetoothLockPolicyTests.cs
    ├── HotkeyMatcherTests.cs
    └── ProfileSchedulerTests.cs
```

---

## 2. 核心状态机设计

### 2.1 主电源与息屏状态机（`PowerStateMachine`）

状态机由 `1000ms` 节拍器（Tick）+ 外部即时事件（快捷键、电源切换、系统锁屏/解锁、豁免状态变化、唤醒键触发）共同驱动。

```mermaid
stateDiagram-v2
    [*] --> Active

    Active --> KeepAwake : 开启咖啡模式
    KeepAwake --> Active : 手动关闭 / 定时到期

    Active --> ScreenOff_Auto : 空闲时间 >= 息屏阈值 且 无阻止息屏豁免
    Active --> ScreenOff_Manual : 按下快捷息屏热键

    ScreenOff_Auto --> Active : 按下自定义亮屏键 / 紧急逃生 / 蓝牙重连唤醒
    ScreenOff_Manual --> Active : 按下自定义亮屏键 / 紧急逃生

    ScreenOff_Auto --> Locked : 开启延迟锁屏 且 息屏时长 >= Y分钟
    ScreenOff_Manual --> Locked : 勾选继承策略 且 息屏时长 >= Y分钟

    ScreenOff_Auto --> Sleeping : 未开启锁屏但开启延迟休眠 且 息屏时长 >= Z分钟 且 无阻止休眠豁免
    Locked --> Sleeping : 开启延迟休眠 且 累计时长 >= Z分钟 且 无阻止休眠豁免

    Active --> Locked : 系统锁屏(Win+L) / 蓝牙断连宽限到期
    KeepAwake --> Locked : 系统锁屏 / 蓝牙断连宽限到期

    Locked --> Active : 用户解锁桌面 (SessionUnlock)
    Sleeping --> Active : 系统睡眠恢复 (PBT_APMRESUMEAUTOMATIC)
```

### 2.2 蓝牙离开锁屏子状态机（`BluetoothLockCoordinator`）

```mermaid
stateDiagram-v2
    [*] --> Disabled
    Disabled --> Monitoring : 开启蓝牙检测总开关
    Monitoring --> Disabled : 关闭蓝牙检测总开关

    Monitoring --> Paused_RadioOff : 检测到本机蓝牙适配器关闭/飞行模式
    Paused_RadioOff --> Monitoring : 本机蓝牙适配器重新开启

    Monitoring --> Paused_SessionLocked : 系统已处于锁屏状态
    Paused_SessionLocked --> Monitoring : 系统解锁

    Monitoring --> GraceCountdown : 满足断连规则 (All/Any 断开 或 RSSI 超时)
    GraceCountdown --> Monitoring : 设备重连 / RSSI恢复 / 用户点击取消
    GraceCountdown --> LockTriggered : 宽限倒计时归零

    LockTriggered --> Paused_SessionLocked : 执行 LockWorkStation()
```

### 2.3 核心防冲突协作表

| 当前状态 | `SetThreadExecutionState` 标志位 | 底层键鼠钩子状态 | 黑屏遮罩状态 |
| :--- | :--- | :--- | :--- |
| `Active`（自动策略开启） | `ES_CONTINUOUS \| ES_DISPLAY_REQUIRED \| ES_SYSTEM_REQUIRED` | 仅监听全局息屏/副屏热键（不拦截普通键鼠） | 无（副屏独立黑幕除外） |
| `KeepAwake`（咖啡模式） | `ES_CONTINUOUS \| ES_DISPLAY_REQUIRED \| ES_SYSTEM_REQUIRED` | 仅监听全局热键 | 无 |
| `ScreenOff`（硬息屏模式） | `ES_CONTINUOUS \| ES_SYSTEM_REQUIRED`（阻止系统自行休眠，允许显示器断电） | 若启用自定义亮屏键，则拦截非唤醒输入 | 无 |
| `ScreenOff`（软息屏/混合模式） | `ES_CONTINUOUS \| ES_SYSTEM_REQUIRED`（纯软息屏可加 `ES_DISPLAY_REQUIRED` 防止系统硬断电） | 拦截所有非唤醒键鼠输入，监听唤醒键 + 紧急逃生 | 目标屏幕全屏纯黑置顶，隐藏光标 |
| `Locked`（未到休眠时间） | `ES_CONTINUOUS \| ES_SYSTEM_REQUIRED`（若配置了不休眠或未到 Z 分钟） | 停止拦截 | 立即销毁（锁屏界面无需遮罩） |
| `Sleeping`（准备休眠前瞬间） | 重置 `ES_CONTINUOUS` 后调用 `SetSuspendState` | 停止拦截 | 销毁 |
| 软件退出 / 未启用自定义策略 | `ES_CONTINUOUS`（完全交还给 Windows 原生管理） | 全部卸载 | 全部销毁 |

---

## 3. 核心接口抽象（`SmartScreenLock.Core/Interfaces`）

```csharp
public interface IPowerService
{
    PowerLineStatus GetPowerLineStatus();
    int GetBatteryPercent();
    TimeSpan GetSystemIdleTime();
    void SetExecutionState(bool preventDisplayOff, bool preventSystemSleep);
    void ResetExecutionState();
    void TurnOffMonitorHardware();
    void WakeMonitorHardware();
    void LockWorkstation();
    void SuspendSystem(bool hibernate);
    event EventHandler<PowerLineStatus>? PowerLineChanged;
    event EventHandler? SystemResumed;
}

public interface IInputHookService : IDisposable
{
    void Start();
    void Stop();
    void SetInterceptMode(bool interceptAllExceptWake, HotkeyBinding? wakeKey);
    void UpdateHotkeys(HotkeyBinding? quickScreenOff, HotkeyBinding? secondaryMonitorToggle);
    event EventHandler? QuickScreenOffTriggered;
    event EventHandler? WakeKeyTriggered;
    event EventHandler? EmergencyEscapeTriggered;
    event EventHandler? SecondaryMonitorToggleTriggered;
    event EventHandler? NonWakeInputBlocked; // 硬息屏模式下用于重新压灭背光
}

public interface IBluetoothMonitor : IDisposable
{
    Task StartAsync(BluetoothLockConfig config, CancellationToken ct);
    Task StopAsync();
    bool IsLocalRadioEnabled();
    Task<IReadOnlyList<BluetoothDeviceInfo>> DiscoverDevicesAsync(CancellationToken ct);
    IReadOnlyList<BluetoothDeviceRuntimeState> GetCurrentStates();
    event EventHandler<BluetoothDeviceRuntimeState>? DeviceStateChanged;
    event EventHandler<bool>? LocalRadioStateChanged;
}

public interface IExemptionEvaluator
{
    Task<ExemptionEvaluationResult> EvaluateAsync(ExemptionConfig config, CancellationToken ct);
}
```

---

## 4. 配置文件结构（`config.json` Schema）

路径解析逻辑：
- 便携模式：检测到 `AppContext.BaseDirectory/portable.flag` 时，使用 `AppContext.BaseDirectory/config.json`。
- 标准模式：`%AppData%\SmartScreenLock\config.json`。
- 写入必须采用 **原子写入**（先写 `config.json.tmp` 再 `File.Replace` / `File.Move(overwrite: true)`），防止断电损坏配置。

```json
{
  "schemaVersion": 1,
  "activeProfileId": "office-privacy",
  "general": {
    "autoStartOnBoot": true,
    "startMinimizedToTray": true,
    "runAsAdmin": false,
    "theme": "System",
    "language": "zh-CN",
    "logRetentionDays": 7
  },
  "hotkeys": {
    "quickScreenOff": {
      "triggerType": "Combination",
      "modifiers": ["Control", "Alt"],
      "key": "B"
    },
    "quickScreenOffInheritsDelayedLock": false,
    "wakeKey": {
      "enabled": true,
      "triggerType": "SingleKey",
      "modifiers": [],
      "key": "Space"
    },
    "secondaryMonitorToggle": {
      "triggerType": "Combination",
      "modifiers": ["Control", "Alt"],
      "key": "M"
    }
  },
  "bluetoothLock": {
    "enabled": false,
    "multiDevicePolicy": "AllDisconnected",
    "gracePeriodSeconds": 15,
    "pauseWhenLocalRadioOff": true,
    "wakeScreenOnReconnectIfNotLocked": true,
    "showGraceCountdownOverlay": true,
    "watchedDevices": [
      {
        "id": "Bluetooth#Bluetooth00:11:22:33:44:55-aa:bb:cc:dd:ee:ff",
        "macAddress": "AA:BB:CC:DD:EE:FF",
        "name": "My Earbuds / Watch",
        "detectionMode": "Dual",
        "rssiThresholdDbm": -82,
        "bleSignalLostSeconds": 12
      }
    ]
  },
  "multiMonitor": {
    "defaultTarget": "AllMonitors",
    "secondaryMonitorDeviceNames": ["\\\\.\\DISPLAY2"]
  },
  "profileTriggers": {
    "enableWifiAutoSwitch": true,
    "wifiRules": [
      { "ssid": "Company-WiFi", "profileId": "office-privacy" },
      { "ssid": "Home-5G", "profileId": "home-idle" }
    ],
    "enableScheduleAutoSwitch": false,
    "scheduleRules": [
      { "startTime": "22:00", "endTime": "08:00", "profileId": "home-idle" }
    ]
  },
  "profiles": [
    {
      "id": "office-privacy",
      "name": "办公隐私模式",
      "screenOffMode": "HybridOverlay",
      "hybridAlsoTurnOffBacklight": true,
      "acPolicy": {
        "enableIdleScreenOff": true,
        "idleScreenOffSeconds": 180,
        "enableDelayedLock": true,
        "delayedLockAfterScreenOffSeconds": 120,
        "enableDelayedPowerAction": false,
        "delayedPowerActionAfterScreenOffSeconds": 1800,
        "powerActionType": "Sleep"
      },
      "dcPolicy": {
        "enableIdleScreenOff": true,
        "idleScreenOffSeconds": 60,
        "enableDelayedLock": true,
        "delayedLockAfterScreenOffSeconds": 60,
        "enableDelayedPowerAction": true,
        "delayedPowerActionAfterScreenOffSeconds": 300,
        "powerActionType": "Sleep"
      },
      "privacyActions": {
        "muteOnScreenOff": true,
        "muteOnlyOnManualScreenOff": false,
        "pauseMediaOnScreenOff": true,
        "restoreMuteOnWake": true
      },
      "exemptions": {
        "blockOnFullscreenApp": true,
        "blockOnCameraOrMicInUse": true,
        "blockOnAudioPlaying": false,
        "allowScreenOffButBlockSleepOnHighCpu": true,
        "highCpuThresholdPercent": 25,
        "allowScreenOffButBlockSleepOnHighNetwork": true,
        "highNetworkThresholdKBps": 500,
        "processWhitelist": [
          { "processName": "obs64.exe", "level": "BlockScreenOff" },
          { "processName": "python.exe", "level": "BlockSleepOnly" }
        ]
      },
      "overrideBluetoothLockEnabled": true
    }
  ]
}
```
