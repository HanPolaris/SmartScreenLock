# 03 - Windows 底层 API 与核心技术实现规范

本文档提供 **SmartScreenLock.Platform** 所需的全部 Windows 10/11 底层 API 选型、调用细节与避坑指南，避免 AI 开发过程中踩入 Win32 / WinRT 常见陷阱。

> **Target Framework 要求**：`SmartScreenLock.Platform.csproj` 与 `SmartScreenLock.App.csproj` 必须设置：
> `<TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>`
> 以直接启用内置的 WinRT API（蓝牙、Radio、SMTC）而无需旧版第三方包装包。

---

## 1. 电源状态、空闲时长与无损托管

### 1.1 获取键鼠无活动时长
- **API**：`user32.dll!GetLastInputInfo(ref LASTINPUTINFO plii)`
- **关键坑点**：`LASTINPUTINFO.dwTime` 是 32 位无符号毫秒数（`uint`），基于 `Environment.TickCount`（约 49.7 天回绕一次）。计算差值时必须使用 `unchecked((uint)Environment.TickCount - plii.dwTime)` 以防止 49 天溢出变负值。
- **状态重置**：收到系统恢复睡眠（`PBT_APMRESUMEAUTOMATIC`）或解锁桌面（`SystemEvents.SessionSwitch -> SessionUnlock`）事件时，记录一个 `DateTimeOffset _lastResetUtc`，有效空闲时长取 `Min(GetLastInputInfo空闲时长, Now - _lastResetUtc)`。

### 1.2 监听 AC 电源 / 电池切换与睡眠唤醒
- **API**：
  - 主动查询：`kernel32.dll!GetSystemPowerStatus(out SYSTEM_POWER_STATUS status)`，`ACLineStatus == 1` 为接通电源，`0` 为使用电池，`BatteryLifePercent` 为电量百分比。
  - 被动监听：在主窗口或隐藏消息窗口的 `HwndSource.AddHook` 中拦截 `WM_POWERBROADCAST (0x0218)`：
    - `PBT_APMPOWERSTATUSCHANGE (0x000A)`：插拔电源，立即重新评估 AC/DC 策略。
    - `PBT_APMRESUMEAUTOMATIC (0x0012)` / `PBT_APMRESUMESUSPEND (0x0007)`：睡眠恢复，重置空闲计时器。
  - 锁屏/解锁监听：`Microsoft.Win32.SystemEvents.SessionSwitch`（`SessionLock` / `SessionUnlock`）。注意必须在应用退出时退订，防止内存泄漏。

### 1.3 无损接管系统息屏与休眠
- **API**：`kernel32.dll!SetThreadExecutionState(EXECUTION_STATE esFlags)`
- **重要细节**：`SetThreadExecutionState` 是**按线程生效**的（Per-Thread）！
  - 必须确保每次调用都在**同一个常驻专用线程**（例如主 UI 线程或专属 STA/状态机线程）上执行，绝不能在 `Task.Run` 线程池的随机线程中调用！
  - 建议在状态机主循环所绑定的固定线程中维护当前状态，每 30 秒续期一次防漂移；程序退出和 `UnhandledException` 中在同一线程或主线程调用 `SetThreadExecutionState(ES_CONTINUOUS)` 恢复系统默认行为。

### 1.4 物理息屏、锁屏与睡眠/休眠
- **物理关闭显示器**：
  - `user32.dll!PostMessage(_source.Handle, WM_SYSCOMMAND /* 0x0112 */, SC_MONITORPOWER /* 0xF170 */, 2)`
  - **严禁发送到 `HWND_BROADCAST (0xFFFF)`**：广播给桌面全部顶层窗口会让数十个窗口同时向 `DefWindowProc` 投递关屏指令，导致 Windows 电源队列堆积、亮屏延迟 2~5 秒或反复黑屏！务必仅发送到本程序自身的单个隐藏顶层窗口句柄 `_source.Handle`。
  - **延迟 250~500ms 发送**：用户按下快捷息屏键时，需等待按键弹起（`KEYUP`）或延迟 300ms 再发 `SC_MONITORPOWER = 2`，否则松开按键产生的 HID 事件会瞬间把刚关掉的显示器又点亮！
- **物理唤醒显示器**：
  - 先恢复 `SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED)`，随后调用 `SendInput` 注入一个 0 位移鼠标事件（`INPUT_MOUSE`, `MOUSEEVENTF_MOVE`, `dx=0, dy=0`）以触发 Windows 10/11 Modern Standby 立即点亮背光，再辅以 `PostMessage(_source.Handle, WM_SYSCOMMAND, SC_MONITORPOWER, -1)` 兜底。
- **执行锁屏**：`user32.dll!LockWorkStation()`（锁屏前必须先销毁黑屏遮罩并卸载输入拦截钩子！）。
- **执行睡眠 / 休眠**：`powrprof.dll!SetSuspendState(bool hibernate, bool forceCritical = false, bool disableWakeEvent = false)`。调用前需先 `ResetExecutionState()`。

---

## 2. 双模式息屏与低级键鼠钩子（含防锁死）

### 2.1 低级全局钩子（`WH_KEYBOARD_LL` & `WH_MOUSE_LL`）
- **API**：`SetWindowsHookEx(WH_KEYBOARD_LL=13 / WH_MOUSE_LL=14, proc, hMod, 0)`
- **关键工程规范**：
  1. 钩子必须在拥有 **Windows 消息泵** 的线程（WPF UI 线程）上安装，并持有回调委托的强引用（防止 GC 回收引发 `ExecutionEngineException` 崩溃）。
  2. 回调内严禁执行耗时的同步操作（超过 `LowLevelHooksTimeout` 默认 300ms 会被 Windows 静默摘除钩子）。所有业务响应一律通过 `Dispatcher.BeginInvoke` 或 `Channel<T>` 异步派发。
  3. **忽略注入事件**：检查 `KBDLLHOOKSTRUCT.flags` 的 `LLKHF_INJECTED (0x10)` / `MSLLHOOKSTRUCT.flags` 的 `LLMHF_INJECTED (0x01)`，防止本程序自身模拟唤醒事件形成死循环。
  4. **热键支持类型**：
     - 组合键：跟踪当前按下的修饰键状态（Ctrl/Alt/Shift/Win），匹配目标键 `WM_KEYDOWN` / `WM_SYSKEYDOWN`。
     - 单键：直接匹配目标虚拟键码。
     - 双击某键（如双击右 Ctrl / 双击空格）：记录上次该键抬起时间戳，若 `<= 350ms` 内再次按下且期间未夹杂其他按键，则触发。
  5. **防锁死紧急逃生**：
     - 跟踪 `VK_ESCAPE` 按下时间：若处于拦截模式且 `VK_ESCAPE` 持续按住超过 `3000ms`（可利用键盘自动重复触发的 `WM_KEYDOWN` 差值或 200ms 轻量定时器检测 `GetAsyncKeyState(VK_ESCAPE) < 0`），立即触发 `EmergencyEscapeTriggered`。
     - 系统级 `Ctrl + Alt + Del` 不会被 `WH_KEYBOARD_LL` 拦截；当收到 `SessionSwitch` 或遮罩失去焦点/安全桌面切换时，确保钩子状态不会卡死。
  6. **防误触缓冲（Debounce）**：进入息屏状态后的前 `500ms` 内，忽略亮屏键触发（防止快速息屏组合键松手误判，或误连按）。

### 2.2 硬息屏 vs 软息屏/混合防误触 实现细节

- **模式 A：硬息屏（省电优先）**
  1. 延迟 `300ms` 后发送 `SC_MONITORPOWER = 2`。
  2. 若启用了自定义亮屏键：开启键鼠钩子拦截非唤醒输入；当钩子拦截到鼠标移动或非唤醒键时，由于 Windows HID 驱动可能短暂唤醒屏幕背光，设置一个 `1500ms` 节流器（Throttle），自动再次发送 `SC_MONITORPOWER = 2` 压灭背光。
  3. 收到自定义亮屏键后，立即关闭拦截并调用 `WakeMonitorHardware()`。

- **模式 B：软息屏 / 混合防误触（零闪烁防误触优先）**
  1. 枚举目标显示器（`DisplayTopologyService`），为每个目标显示器创建一个 `BlackoutOverlayWindow`：
     - `WindowStyle = None`, `ResizeMode = NoResize`, `Background = Brushes.Black`, `Topmost = true`, `ShowInTaskbar = false`。
     - Win32 扩展样式附加 `WS_EX_TOOLWINDOW`（防止出现在 `Alt + Tab` 切换列表）。
     - 鼠标指针设为 `Cursors.None`（或仅在主屏全屏息屏时隐藏，副屏独立黑幕时保持可移入或双击解除）。
     - 定位采用 Win32 `SetWindowPos(hwnd, HWND_TOPMOST, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SWP_SHOWWINDOW)` 直接使用**物理像素坐标**，彻底规避 WPF 多屏不同 DPI 缩放（如 150% + 100%）导致的黑幕露白边问题！
  2. 启用低级键鼠钩子拦截所有非唤醒输入（吞掉 `Win` 键、`Alt+Tab`、`Alt+F4`、鼠标点击与移动）。
  3. 若子选项 `hybridAlsoTurnOffBacklight == true`：创建黑幕 `150ms` 后再发 `SC_MONITORPOWER = 2`。即使鼠标误碰导致背光短亮，用户看到的也只是纯黑遮罩，绝无画面泄露，随后节流器再次关闭背光。
  4. 定时每 2 秒微调用 `SetWindowPos(..., HWND_TOPMOST, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE)` 防止其他 `Topmost` 弹窗（如 IM 通知）浮到黑幕之上。

---

## 3. 双模蓝牙监听引擎（`DualModeBluetoothMonitor`）

### 3.1 本机蓝牙适配器状态保护阀
- **API**：`Windows.Devices.Radios.Radio.GetRadiosAsync()` 查找 `RadioKind.Bluetooth`。
- 订阅 `radio.StateChanged`：
  - 若 `radio.State != RadioState.On`（用户关闭蓝牙或开启飞行模式），触发 `LocalRadioStateChanged(false)`。
  - 协调器收到后立即取消任何进行中的锁屏倒计时，并进入 `Paused_RadioOff` 状态。

### 3.2 模式 A：经典蓝牙 / 已配对 BLE 连接状态监听
- **API**：`Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(aqsFilter, requestedProperties)`
- **AQS 过滤器**：
  - 经典蓝牙：`BluetoothDevice.GetDeviceSelectorFromPairingState(true)`
  - 已配对 BLE：`BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)`
- **核心属性**：`System.Devices.Aep.IsConnected`、`System.Devices.Aep.DeviceAddress`
- **优势**：相比轮询 `BluetoothDevice.FromIdAsync`，`DeviceWatcher` 的 `Updated` 事件由 Windows PnP 子系统实时推送 `System.Devices.Aep.IsConnected` 布尔值变化，CPU 占用近乎为 0，且能可靠监测蓝牙耳机、鼠标、已连接手环/手机。

### 3.3 模式 B：BLE 广播信号强度（RSSI）距离检测
- **API**：`Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher`
- 配置：`ScanningMode = BluetoothLEScanningMode.Passive`（省电且无需主动建连）。
- 收到 `Received` 事件后，按 `BluetoothAddress`（格式化为 `AA:BB:CC:DD:EE:FF`）匹配 `watchedDevices`：
  - **滑动窗口平滑算法**：维护最近 5 次 RSSI 样本（或最近 8 秒样本）的中位数 / 指数移动平均（EMA：`smoothed = 0.4 * raw + 0.6 * prev`），过滤单次身体遮挡导致的瞬时信号跳水。
  - **判定离线/远离**：
    1. 距离上次收到该设备广播超过 `bleSignalLostSeconds`（默认 12 秒）；或
    2. 平滑后的 RSSI 连续 3 秒低于 `rssiThresholdDbm`（默认 `-82 dBm`）。
- **注意（隐私随机 MAC 说明）**：
  - 现代 iOS/Android 手机未配对时的 BLE 广播会定期轮换随机 MAC 地址；因此文档与 UI 中必须明确引导用户：**先在 Windows 系统蓝牙中与手机/手表/耳机完成配对**，或使用固定 BLE MAC 的手环/信标；已配对设备的身份解析密钥（IRK）由 Windows 底层解析后可稳定关联。

### 3.4 扫描发现设备（UI 添加设备向导）
- 提供“扫描附近/已配对蓝牙设备”按钮，合并返回：
  1. Windows 已配对经典蓝牙与 BLE 设备列表（标注当前是否已连接）；
  2. 正在广播的附近 BLE 设备列表（实时展示设备名、MAC 与当前 RSSI，便于用户测试不同距离的信号值来设定阈值）。

---

## 4. 智能场景豁免与系统监控

### 4.1 全屏应用/游戏检测（`FullscreenDetector`）
- 组合两种方式确保高准确率、低误判：
  1. 调用 `shell32.dll!SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE state)`：若返回 `QUNS_BUSY`、`QUNS_RUNNING_D3D_FULL_SCREEN` 或 `QUNS_PRESENTATION_MODE`，直接判定为全屏/演示中。
  2. 补充几何检测（适配浏览器 F11 全屏看 B 站/YouTube）：获取 `GetForegroundWindow()`，排除桌面类窗口（`Progman`, `WorkerW`, `Shell_TrayWnd`）及本软件自身的黑屏遮罩窗口，比较 `GetWindowRect` 与所在显示器的 `MonitorInfo.rcMonitor`，若窗口完全覆盖显示器区域且非最小化，则判定为全屏应用。

### 4.2 摄像头、麦克风与音频活动检测（`MediaCaptureDetector`）
- **摄像头 / 麦克风占用检测（无需轮询驱动，轻量且准确）**：
  - 读取 Windows 隐私注册表项：
    - `HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam`（及其 `NonPackaged` 子项）
    - `HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone`（及其 `NonPackaged` 子项）
  - 凡是子项中存在 `LastUsedTimeStart > 0` 且 `LastUsedTimeStop == 0`，即代表该应用**正在使用摄像头或麦克风**（如腾讯会议、Teams、Zoom、微信语音）。
- **音频渲染播放检测（可选）**：
  - 使用 CoreAudio COM 接口（`IMMDeviceEnumerator` → 默认音频终端 → `IAudioMeterInformation.GetPeakValue()` > `0.001f` 或遍历 `IAudioSessionManager2` 检查 `AudioSessionStateActive`）。建议使用成熟轻量的 `NAudio.Wasapi` 包或精简 COM 声明。

### 4.3 高 CPU / 高网速防休眠（`SystemLoadMonitor`）
- **CPU 占用**：使用 `kernel32.dll!GetSystemTimes(idle, kernel, user)` 两次采样做差计算总 CPU 百分比（比 `PerformanceCounter` 快得多，无冷启动卡顿与本地化计数器名坑点！）。
- **网络吞吐量**：使用 `System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()` 汇总活跃物理/Wi-Fi 网卡的 `BytesReceived + BytesSent` 每秒增量（排除 `Loopback` 和 `Tunnel`）。
- **持续防抖**：连续滑动窗口（默认 30 秒）均值超过阈值才判定为高负载，避免 1 秒瞬时峰值误保活。

### 4.4 进程白名单检测（`ProcessMonitor`）
- 每 5 秒刷新一次运行进程名集合（使用 `Process.GetProcesses()` 提取 `ProcessName` 并及时 `Dispose`，或调用 `CreateToolhelp32Snapshot` 避免权限拒绝异常与高内存分配），与配置中的白名单做不区分大小写匹配。

---

## 5. 息屏隐私联动与环境感知

### 5.1 系统静音与恢复（`CoreAudioVolumeService`）
- 使用 CoreAudio `IAudioEndpointVolume` 接口（`GetMute` / `SetMute`）：
  - 息屏前读取 `bool wasMuted = GetMute()` 并保存至状态机上下文；若 `!wasMuted`，调用 `SetMute(true)`。
  - 亮屏时若 `!wasMuted`，调用 `SetMute(false)` 恢复声音；若息屏前用户自己就静音了，则不强行取消静音。

### 5.2 智能暂停媒体播放（`MediaTransportService`）
- 使用 WinRT `Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync()`：
  - 获取 `GetCurrentSession()`，检查 `GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing`。
  - **仅当状态为 Playing 时**才调用 `await session.TryPauseAsync()`，避免无音乐播放时盲发媒体键反而误触开始播放！

### 5.3 Wi-Fi SSID 自动情景切换（`WifiSsidMonitor`）
- 调用 `wlanapi.dll`（`WlanOpenHandle` → `WlanEnumInterfaces` → `WlanQueryInterface(wlan_intf_opcode_current_connection)`）读取当前连接的 `dot11Ssid`，并可注册 `WlanRegisterNotification` 监听网络切换，或在 `NetworkChange.NetworkAddressChanged` 事件触发后延迟 1 秒查询当前 SSID。
- **Windows 11 24H2 定位权限兜底**：Windows 11 24H2 起读取 Wi-Fi SSID 需要系统开启“位置服务”权限，若调用返回 `ERROR_ACCESS_DENIED`，捕获异常并在 UI 提示用户开启位置权限，切勿崩溃。

### 5.4 开机自启与可选管理员权限
- **普通权限自启**：写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值 `"C:\path\SmartScreenLock.exe" --minimized`。
- **可选管理员权限自启**：仅当用户主动开启“管理员模式（适配管理员权限窗口上方热键）”时，通过 UAC 提权执行一次 `schtasks /create /tn "SmartScreenLock_AutoStart" /tr "..." /sc onlogon /rl highest /f`，从而实现开机免 UAC 弹窗提权自启；关闭开关时自动清理计划任务并切回普通注册表自启。
