<div align="center">
  <img src="./assets/ThunderControl.png" width="112" height="112" alt="ThunderControl Logo" />

  <h1>ThunderControl</h1>
  <p><strong>轻量、流畅、无感提权的雷神 / 广达（Quanta）笔记本控制中心替代版</strong></p>

  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-00D4FF?style=flat-square&logo=windows&logoColor=white" alt="Platform" />
    <img src="https://img.shields.io/badge/Framework-.NET%20Framework%204.x%20(WPF)-3B82F6?style=flat-square" alt="Framework" />
    <img src="https://img.shields.io/badge/Dependencies-Zero-10B981?style=flat-square" alt="Zero Dependencies" />
    <img src="https://img.shields.io/badge/Protocol-ACPI--WMI%20Direct-8B5CF6?style=flat-square" alt="Protocol" />
    <img src="https://img.shields.io/badge/Installer-1.20%20MB-0EA5E9?style=flat-square" alt="Size" />
    <img src="https://img.shields.io/badge/License-MIT-F59E0B?style=flat-square" alt="License" />
  </p>

  <p>
    <a href="#-实测性能与体积对比">性能对比</a> ·
    <a href="#-核心功能">核心功能</a> ·
    <a href="#-架构设计">架构设计</a> ·
    <a href="#-快速开始">快速开始</a> ·
    <a href="#-提权与开机无感体验">无感提权</a> ·
    <a href="#-acpi-wmi-协议速查">协议参考</a> ·
    <a href="#-致谢">致谢</a>
  </p>
</div>

---

## 📊 实测性能与体积对比

> 以下耗时与体积均为**本机真实测量数据**（CPU 采样方式直接复刻自官方 `ControlCenter.exe` IL 中的 `PerformanceCounter` + `Thread.Sleep(30)` + `SELECT *, Name FROM Win32_Processor`；`ThunderControl` 数据为实测连续运行约 2 小时后的状态）。

| 指标 | 官方 ControlCenter (`3.0.0.42`) | ThunderControl | 提升 / 缩减 |
| --- | ---: | ---: | --- |
| **安装包体积** | `16.24 MB` (`17,029,392 B`) | `1.20 MB` 安装包 / `577.5 KB` 便携版 | **缩小 92.6% / 96.5%**（约 `13.6×` / `28.8×`） |
| **解包 / 单程序总体积** | `21.88 MB`（22 个文件，仅主程序 `13.44 MB`） | `577.5 KB`（单文件含多尺寸高清图标） | **缩小 97.4%**（约 `38.8×`） |
| **WMI `Win32_Processor` 单次耗时**（5 次均值） | `1,167.1 ms / 次` | `0 ms`（已移除） | **彻底消除秒级卡顿** |
| **`PerformanceCounter` + `Sleep(30)` 首次创建** | `4,822.8 ms` | `0.061 ms`（`61 µs`） | **快约 19,000× ~ 79,000×** |
| **CPU / 内存采样 API 耗时**（千次均值） | 秒级阻塞（详见上方） | **`0.061 ms`**（`GetSystemTimes` + `GlobalMemoryStatusEx`） | **零阻塞、零 Sleep** |
| **常驻内存（WorkingSet）** | UI + Daemon 双进程 + 内核驱动服务 | **`40.1 MB`**（持续运行约 2 小时实测） | 轻量单进程 |
| **后台进程 / 驱动数** | `2` 个进程 + `1` 个 2017 内核驱动 | **`1` 个进程 + `0` 个内核驱动** | 架构大幅精简 |
| **风扇 SMI 写入频率** | 轮询反复下发 | **仅占空比变化时写入 + 300s 保活** | 避免阻塞 EC 热键 |

> **说明**：`4,822.8 ms` 为 `PerformanceCounter('Processor Information', '% Processor Utility', '_Total')` 冷创建 + `Sleep(30)` 实测耗时；`1,167.1 ms` 为 5 次 `Win32_Processor` WMI 查询均值；`0.061 ms` 为 `GetSystemTimes` + `GlobalMemoryStatusEx` 预热后 1,000 次调用均值。本机未同时开启官方 UI，因此未虚构官方 UI 运行内存数字。

```text
安装包体积对比（越小越好）
官方 ControlCenter_setup.exe  ████████████████████████████████████████  16.24 MB
ThunderControl_Setup.exe      ███                                        1.20 MB  (-92.6%)
ThunderControl_Portable.exe   █▍                                         0.56 MB  (-96.5%)

单次系统状态采集耗时对比（越短越流畅，对数直观示意）
官方 PerformanceCounter 冷初始化  4,822.800 ms
官方 Win32_Processor 平均查询     1,167.100 ms
ThunderControl Win32 API 均值         0.061 ms  (≈ 19,100× 更快于单次 WMI 查询)
```

---

## ✨ 为什么做它？

官方控制中心（`ControlCenter`）长期存在两个很影响日常体验的问题：

1. **界面与后台卡顿**：每次轮询都会新建 `PerformanceCounter` + `Thread.Sleep(30)` + 全量查询 `Win32_Processor`，且双进程常驻、体积臃肿。
2. **开机乱改电源计划**：每次开机或插拔电源都会强制把 Windows 电源计划覆盖成内置的「办公 / 游戏 / 高性能」，冲掉用户自己调校好的电源方案。

**ThunderControl** 从零重写，直接通过笔记本 BIOS/ACPI 自带的 `root\wmi:RW_GMWMI` 接口与硬件通信——**无需安装官方控制中心，也不依赖 2017 年的老旧内核驱动 `ControlCenter64.sys`**。

### 与官方版对比

| 对比项 | 官方 ControlCenter (`3.0.0.42`) | ThunderControl |
| --- | --- | --- |
| 进程架构 | 双进程（UI + Daemon） | **单进程（托盘常驻）** |
| 内核驱动依赖 | 依赖 2017 年老旧 `ControlCenter64.sys` | **无（直连 ACPI-WMI）** |
| 安装包体积 | ~17 MB | **1.20 MB 安装包 / 577.5 KB 便携版** |
| 外部依赖 | 多组原生 DLL + 计划任务辅助工具 | **零第三方依赖（系统自带 .NET 4.x）** |
| CPU / 内存采集 | `PerformanceCounter` + `Thread.Sleep(30)` + WMI 枚举 | **`GetSystemTimes` + `GlobalMemoryStatusEx`** |
| GPU 监控 | 硬编码旧 `NVSMI\nvml.dll`（新驱动易失效） | **优先加载 `System32\nvml.dll`** |
| 开机改电源计划 | 强制覆盖，无法关闭 | **独立开关，默认全部关闭** |
| 配置文件 | 写入 `HKLM` 注册表 | **`%APPDATA%\ThunderControl\config.json`** |
| 最小化占用 | 持续刷新 | **隐藏到托盘自动暂停 UI 重绘** |

> [!TIP]
> **默认不碰你的 Windows 电源计划。**  
> 以下自动策略开关在首次启动时**全部默认关闭**，只有在你主动开启后才会生效：
> - `开机自动修改 Windows 电源计划`
> - `开机自动下发 EC/WMI 性能模式`
> - `插拔电源适配器时自动切换模式`
> - `切换性能模式时同步修改 Windows 电源计划`

---

## 🧩 核心功能

### 1. 概览仪表盘
- **实时监控**：CPU / GPU 温度与占用环形仪表盘、内存占用、系统温度、**实测 CPU / GPU / SYS 风扇转速（RPM）**。
- **趋势曲线**：CPU、GPU（含功耗与频率，依赖 NVML）、内存滚动折线图。
- **快捷控制**：静音办公 / 均衡游戏 / 狂暴高性能三档卡片切换、**开机自动修改电源计划**醒目开关、Win 键锁、供电与当前电源计划状态。

### 2. 性能与电源策略
- 动态读取本机**全部** Windows 电源计划（`PowrProf.dll`），自由绑定到 `狂暴高性能 / 均衡游戏 / 静音办公`。
- 独立控制开机、AC/电池切换、Type-C 低功率供电以及切模式时是否联动修改系统电源计划。

### 3. 风扇温控
- **可拖拽 8 点温控曲线编辑器**（CPU / GPU / SYS 独立标签），带实时温度标线与单调防抖限制。
- **降温滞回防抖**（0–10°C 可调），避免温度在节点附近反复升降噪。
- 支持静音 / 均衡 / 激进预设、固定转速滑块、**一键满速 100%**（持续满速无时间限制，手动关闭或退出时自动交还 BIOS）与恢复 EC 自动。
- **EC 防阻塞写节流**：仅在目标占空比变化时写入 `0x0205`，外加 300 秒保活；连续 5 次失败或退出程序时**自动交还 BIOS 控制**，防止风扇卡死在固定转速。

### 4. 灯效与键盘
- 兼容官方 `MY_DATA_LED` 32 位编码协议：支持 **关闭 / 常亮 / 呼吸 / 氛围灯** 四种硬件模式（已移除在 `SKU 56` 上表现为三区轮流硬切的 `炫彩循环`，平滑渐变请直接用「氛围灯」）。
- 亮度 **3 档调节**（`0=5%` / `1=50%` / `2=100%`，严格对齐官方 `ControlCenter 3.0.0.42` 防止越界闪烁熄灭），支持全区同步或 **键盘三区 + A 面 Logo + 尾部灯带** 分区调色（调整自动实时下发）。

### 5. 系统优化与运行库管理
- **无感读取 + 确认弹窗**：默认读取并保留 Windows 当前真实状态；所有开关与危险操作前均弹出深色 **`开启 / 关闭 / 取消` 确认窗口**，修改前自动备份原值至 `%APPDATA%\ThunderControl\winopt_backup.json`，支持**一键恢复默认**。
- **精简去伪**：仅保留微软文档支持、实测有效且无明显副作用的项目（已移除 BBR2 本地回环 Bug、QoS 20% 伪优化、XP 过时 DNS 权重、伪键 `BackgroundMessageRate` 等）。
- **核心模块**：
  - **游戏与性能**：HAGS、游戏模式、禁用 Game DVR、MMCSS 游戏线程优先级。
  - **清理与内存**：临时文件 / 着色器 / 更新缓存 / 回收站扫描预览与安全清理；工作集内存回收（`EmptyWorkingSet`）。
  - **响应与外观**：菜单延迟、动画与透明效果、Win11 经典右键菜单、禁用快速启动、原生 **`RawMouseThrottle`**（`win32kbase.sys`）、重启资源管理器。
  - **启动项管理**：采用与任务管理器一致的 `StartupApproved` 状态位启停，并提示第三方计划任务数。
  - **网络与延迟**：RSS、Nagle（仅对 TCP 网游/应用有效）、网络节流、网卡省电、TCP Fast Open、SMB 局域网传输、EEE（仅在驱动暴露时显示）、**DNS 一键测速（并发真实 UDP 53 查询并弹窗推荐）**、刷新与切换 DNS。
  - **隐私与精简**：**同步 Windows 11 的 5 档「反馈频率」**（`Siuf\Rules`）、广告 ID、Bing 搜索建议、任务栏小组件、活动历史记录。
  - **快捷操作**：加速器/拨号修复、Hypervisor 引导 (VT-X/D)、HVCI、DEP、CFG、Hyper-V、网络图标修复、时间同步、备份重置 hosts、常用系统设置直达、重启进入 BIOS、**内置只读 PCI MSI 与中断亲和查看器**。
  - **运行库检测与安装/卸载**：支持 **Visual C++ 2012/2013/2015–2022 (x64/x86)、DirectX 9/10/11 旧版运行库、WebView2、.NET Desktop 8.0、.NET Framework 4.8/4.8.1**，直连微软官方 HTTPS（TLS 1.2 + 域名与签名校验）安装/重装，并支持调用官方卸载器卸载。

### 6. 设备、热键与诊断
- **Fn 组合键监听**（`GMC_WMIEvent`）：支持性能模式键循环（`办公 → 游戏 → 高性能`）、控制中心键唤出窗口、摄像头状态键、键盘背光亮度提示。
- **硬件扩展**：DDS/MUX 显卡输出模式（启动及进入设置页自动检测当前模式，支持混合输出 / 独显直连 / 核显 UMA）、HSR 刷新率切换、摄像头开关（调用系统自带 `pnputil.exe`）。
- **系统托盘**：单实例常驻，右键快捷切模式、锁 Win 键、切换开机自动改电源计划。
- **版本检测更新**：启动时异步检测 GitHub Releases 最新版本（可在设置中关闭或手动检查），发现新版本弹窗询问，支持下载后自动校验 SHA-256。
- **诊断面板**：WMI 连接状态与硬件能力探测、官方守护冲突提示横幅、实时 SMI 指令日志。

---

## 🏗️ 架构设计

```mermaid
flowchart LR
    subgraph User["用户交互"]
        UI["ThunderControl.exe (asInvoker)"]
        TRAY["系统托盘 / Fn 热键"]
        SETUP["ThunderControlElevator.exe (一次性配置)"]
    end

    subgraph OS["Windows 原生机制"]
        TASK["计划任务 HighestAvailable (登录延迟 3s)"]
        IPC["命名事件唤醒 (Local\\ThunderControl_ShowWindow_Event)"]
        PWR["PowrProf.dll (电源计划)"]
        PNP["pnputil.exe (摄像头开关)"]
    end

    subgraph HW["硬件与驱动接口"]
        WMI["ACPI-WMI: root\\wmi:RW_GMWMI / GMC_WMIEvent"]
        NVML["System32\\nvml.dll (GPU 监控)"]
        STAT["GetSystemTimes / GlobalMemoryStatusEx"]
    end

    SETUP -->|"注册登录自启"| TASK
    TASK -->|"静默提权启动 --tray"| UI
    TRAY -->|"双击图标零 UAC 唤醒"| IPC --> UI
    UI --> WMI
    UI --> PWR
    UI --> PNP
    UI --> NVML
    UI --> STAT
```

---

## 🚀 快速开始

### 方式一：单文件安装包（推荐）
下载并运行 **`ThunderControl_Setup.exe`**（约 1.20 MB，内嵌主程序、提权工具、图标与卸载程序）：
1. 默认安装到 `C:\Program Files\ThunderControl\`（可自定义目录，不会像官方版一样放宽 `Users:F` 目录权限）。
2. 默认勾选注册 **开机自动提权计划任务**、创建桌面与开始菜单快捷方式。
3. 如检测到官方 `\ControlCenter\ControlCenter` 任务或 `ControlCenterDaemon` 仍在运行，可按需勾选禁用/停止。
4. 如需卸载，可在 Windows「设置 → 应用 → 已安装的应用」中卸载，或运行安装目录下的 `Uninstall.exe --uninstall`。

> 安装包支持命令行参数：`--silent`（静默安装）、`--uninstall`（卸载）。

### 方式二：单文件便携版
直接运行 **`ThunderControl_Portable.exe`**（约 577.5 KB）：
- 无需安装，双击即用。
- 若未安装官方版且当前非管理员，打开时检测到 WMI 访问被拒绝会**自动发起一次标准 UAC 提权重启**。

### 方式三：从源码构建
仅需 Windows 10/11 自带的 `.NET Framework 4.x` 编译器（`csc.exe`），无需安装 Visual Studio 或 NuGet 包：

```powershell
# 编译主程序与提权工具到 bin\
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 打包单文件安装包与便携版到 dist\
powershell -ExecutionPolicy Bypass -File .\package.ps1
```

---

## 🔐 提权与开机无感体验

未安装官方控制中心时，Windows 默认仅允许管理员访问 ACPI-WMI 接口（`{644C5791-B7B0-4123-A90B-E93876E0DAAD}`）。本项目采用**完全合规的 Windows 原生方案**，**不绕过 UAC，也不放宽 WMI 安全权限**：

1. **开机自动提权**：通过 `ThunderControl_Setup.exe` 或 `ThunderControlElevator.exe` 注册 Windows 登录触发计划任务 `ThunderControl`（`RunLevel=HighestAvailable`、延迟 3 秒、电池供电允许运行、无 72 小时超时限制）。
2. **日常打开零弹窗**：主程序使用 `asInvoker` 清单。后台提权托盘实例已在运行时，双击图标或快捷方式仅通过**当前用户专属**的 `Local\ThunderControl_ShowWindow_Event` 唤醒已有窗口，瞬间弹出且**无 UAC 弹窗**。
3. **退出后重开自动提权**：若后台实例已被完全退出且缺少 WMI 权限，主程序在启动时会自动触发一次标准 UAC 提权重启（带 `--elevated-retry` 防死循环保护）。

> `ThunderControlElevator.exe` 同时支持命令行参数：`--install`、`--uninstall`、`--launch`、`--run-now`。

---

## 📁 目录结构

```text
ThunderControl/
├── assets/
│   ├── ThunderControl.ico       # 多分辨率应用图标 (16~256 px)
│   └── ThunderControl.png       # 透明圆角 PNG 图标源
├── elevator/
│   └── ElevatorProgram.cs       # 提权与计划任务管理工具 (requireAdministrator)
├── installer/
│   └── SetupProgram.cs          # 单文件安装 / 卸载程序源码
├── src/
│   ├── app.asinvoker.manifest   # 主程序清单 (asInvoker + PerMonitorV2 DPI)
│   ├── app.manifest             # 提权工具 / 安装器清单 (requireAdministrator)
│   ├── AssemblyInfo.cs
│   ├── Config.cs                # JSON 配置持久化 (%APPDATA%\ThunderControl)
│   ├── Controls.cs              # 自绘控件 (环形表盘 / 趋势图 / 开关 / 8点风扇曲线 / 暗色滚动条)
│   ├── FanController.cs         # 滞回温控、写节流、强冷超时与安全交还 EC
│   ├── MainWindow.cs            # 主界面、托盘、Fn 事件与页面逻辑
│   ├── PowerManager.cs          # PowrProf.dll 动态枚举与切换电源计划
│   ├── Program.cs               # 单实例互斥与跨权限窗口唤醒 IPC
│   ├── RuntimeManager.cs        # 微软官方运行库检测、签名校验下载安装与卸载
│   ├── SystemIntegration.cs     # 计划任务自启、官方冲突检测、摄像头切换与图标加载
│   ├── SystemOptimizer.cs       # Windows 系统优化、备份恢复、DNS 测速与 PCI MSI 读取
│   ├── Telemetry.cs             # 零阻塞 CPU/内存/NVML GPU/WMI 转速采集
│   ├── Theme.cs                 # 深色曜石配色与矢量图标路径
│   ├── UpdateChecker.cs         # GitHub Releases 版本检测更新与 SHA-256 校验
│   └── WmiHardware.cs           # RW_GMWMI / GMC_WMIEvent 通信封装
├── build.ps1                    # 一键编译脚本
├── package.ps1                  # 一键打包单文件安装包 & 便携版
└── README.md
```

---

## <a id="-acpi-wmi-协议速查"></a>📡 ACPI-WMI 协议速查

<details>
<summary>点击展开 <code>root\wmi:RW_GMWMI</code> 与 <code>GMC_WMIEvent</code> 协议表</summary>

通信结构体为 32 字节小端 `BufferBytes`：`a0(u16) a1(u16) a2(u32) a3(u32) a4(u32) a5(u32) a6(u32) rev0(u32) rev1(u32)`。

### GET (`a0 = 0xFA00`)

| `a1` | 含义 | 返回字段 |
| --- | --- | --- |
| `0x0100` | LED 状态 | — |
| `0x0200` | 温度与风扇转速 | `a2`=CPU 温度，`a3`=GPU 温度，`a4`=CPU RPM，`a5`=GPU RPM |
| `0x0201` | 能力与机型探测 | `a0`=SMI 版本（`>=0x0200` 支持自定义风扇），`a2`=SKU（`52/53` 为三风扇） |
| `0x0202` | 硬件状态 | `a3`=适配器，`a4`=HSR(`==2`)，`a5`=摄像头，`a6`=DDS(`==2`) |
| `0x0203` | 显示状态 | `a2`=当前模式，`a3`=HDMI，`a4`=初始模式 |
| `0x0204` | HSR 状态 | `a2`=当前档位 |
| `0x0205` | 风扇默认表 ID | `a2`=表 ID |
| `0x0206` | 风扇控制 / Type-C | `a2`=自定义风扇开关，`a4`=Type-C 适配器(`==1`) |
| `0x0207` | 系统温度与风扇 | `a2`=SYS 温度，`a3`=SYS RPM |

### SET (`a0 = 0xFB00`)

| `a1` | 含义 | 参数 |
| --- | --- | --- |
| `0x0100` | LED 设置 | `a2`=灯区（`0`=全部，`3/4/5`=键盘分区，`6`=整键盘，`7`=灯带，`8`=Logo），`a3`=LED 数据 |
| `0x0200` | Win 键锁定 | `a6=1` 锁定 / `a6=0` 解锁 |
| `0x0203` | 显示模式 (DDS) | `a2`: `1`=混合输出，`2`=独显直连，`3`=核显 UMA |
| `0x0204` | HSR 刷新率 | `a2`=档位（`1` / `2`） |
| `0x0205` | 风扇占空比 | `a2`=CPU%，`a3`=GPU%，`a4`=SYS%（无第三风扇传 `255`） |
| `0x0206` | 自定义风扇开关 | `a2=1` 开启 / `a2=0` 交还 BIOS |
| `0x0300` | 性能模式 | `a2`: `0`=高性能，`1`=游戏，`2`=办公静音 |
| `0x0400` | 事件确认清除 | 单字段写 `1`：`a2`=性能键，`a3`=控制中心键，`a4`=摄像头键 |

### LED 32 位位域 (`MY_DATA_LED`)

```text
bit 31..28 : 模式 (0=关闭 / 1=常亮 / 3=呼吸 / 6=炫彩循环[硬件硬切，UI已移除] / 7=氛围灯)
bit 27..24 : 亮度 (ControlCenter 3.0.0.42 / SKU 56 为 0=5% / 1=50% / 2=100%)
bit 23..16 : R (0..255)
bit 15..8  : G (0..255)
bit  7..0  : B (0..255)
```

### 热键事件 (`GMC_WMIEvent.EventDetail`)

| 字节偏移 | 含义 |
| --- | --- |
| `[0]` | 键盘背光亮度 |
| `[4]` | `== 1` 外接显示事件 |
| `[5]` | `== 159` 电源适配器事件 |
| `[6]` | 摄像头状态（`1`=开启，`2`=关闭） |
| `[7]` | 性能模式热键 |
| `[8]` | 控制中心热键 |

</details>

---

## ❓ 常见问题

- **不装官方控制中心能用吗？**  
  可以。本工具仅使用 BIOS/ACPI 原生提供的 WMI 接口与驱动自带的 `nvml.dll`，完全独立于官方软件。
- **会改我的 Windows 电源计划吗？**  
  默认不会。只有当你主动打开「开机自动修改电源计划」或「切换模式时同步修改 Windows 电源计划」开关时才会改动。
- **和官方 ControlCenter 能共存吗？**  
  可以安装在一起，但不建议同时运行两个守护进程，否则可能争抢 `RW_GMWMI` 或被官方守护在开机时改写电源计划。程序顶部会自动提示冲突并提供一键处理入口。
- **为什么安装/运行可能弹出 Windows SmartScreen 提示？**  
  开源自行编译的可执行文件未购买商业 EV 代码签名证书，属于正常现象，源码全部公开可自行使用 `build.ps1` / `package.ps1` 本地编译。

---

## 🙏 致谢

本项目为独立编写的开源实现，不含任何官方程序的反编译源码。在完善实机硬件兼容性时，参考了开源项目 [huangzhuoyue/LeishenCC](https://github.com/huangzhuoyue/LeishenCC) 的宝贵实测经验：

- 风扇占空比「变化才写 + 300 秒保活」避免高频 SMI 写阻塞 EC 热键
- 连续失败与退出时自动交还 BIOS（强冷模式按需持续运行，无时间限制）
- `0xFA00/0x0200` 与 `0x0207` 实时风扇 RPM 回读、`0x0203` 显示模式值与 `GMC_WMIEvent.EventDetail` 单字段确认机制
- 通过系统自带 `pnputil.exe` 启停摄像头

---

## 📄 开源协议

- 本项目基于 [MIT License](./LICENSE) 开源，仅供个人学习与雷神 / 广达模具笔记本日常使用；调整风扇曲线时请确保高负载温度段有足够散热余量。
- 欢迎通过 Issue / Pull Request 反馈你的机型 `SKU`、BIOS 版本与兼容性测试结果。
