# IOFlint

**IOFlint** is a lightweight, zero-install Windows desktop utility for all-in-one I/O port diagnostics: live USB topology mapping, real-time USB & internal NVMe/SATA storage health, 1K/4K/8K Hz mouse & controller polling, keyboard chatter/NKRO testing, and Ethernet + Wi-Fi link diagnostics.

Built on **.NET Framework 4.8** (Windows Forms, AnyCPU) — runs natively on Windows 10 and Windows 11 with no external runtime downloads required.

---

## Key Features

### Live USB Topology & Power
- **Interactive Controller & Port Map**: Visualizes every USB host controller, root hub, external hub, and connected device with live plug-in auto-highlight and auto-scroll.
- **Per-Controller Bandwidth & Contention Badges**: Flags when high-throughput storage shares a host controller with low-latency peripherals (such as gaming mice).
- **Per-Controller Power-Budget Bars**: Tracks total mA draw per controller against its USB power budget.
- **Port Nicknames & Baseline Drift Detection**: Right-click any port to assign a custom label or save a baseline layout to detect moved or missing devices.
- **2.4 GHz RF Interference & Audio Contention Warnings**: Automatically flags wireless dongles sharing a controller with active USB 3.x SuperSpeed devices (`2.4G RF Risk`), detects USB headset/mic sample rate & bit depth (flagging `16kHz Hands-Free` mode and storage-shared `Audio Contention`), and exposes full USB descriptors (`bcdUSB`, Self-Powered vs. Bus-Powered, hardware `bInterval`, and Hub Tier `/5`) on node click.
- **Live Port Search (`Ctrl+F`)**: Instantly filter ports by device name, `VID:PID`, link speed, or custom nickname.

### Live Storage Speed & Diagnostics
- **Real-Time USB Write/Read Monitor**: 500 ms live write, read, and peak MB/s readout with a 30-second sparkline and header status pill (supports both `USBSTOR` and `UASP`).
- **UASP vs. BOT Detection & Bottleneck Warnings**: Correlates logical drives to physical USB ports and warns when a USB 3.x drive falls back to slower BOT or USB 2.0 speeds.
- **Cable Grader (`A+` to `F`)**: Grades cable/port negotiation quality based on negotiated speed, protocol, and error/drop signals.
- **Write-Cache Policy Indicator**: Shows whether a connected USB drive is configured for `Quick Removal` or `Write Cache ON`.
- **Built-In Storage Benchmark (`Bench`)**: 64 MB sequential + 4K random write/read benchmark.
- **Fake Flash Drive Quick-Check (`Check`)**: 32 MB SHA-256 write/readback integrity check to catch spoofed-capacity USB drives.
- **S.M.A.R.T. Health & Temperature**: Reads drive temperature and reliability counters via `MSFT_StorageReliabilityCounter`.
- **USB Malware Auto-Scan & On-Demand `Scan`**: Automatically scans newly plugged-in USB pen drives, external HDDs, and external SSDs (toggleable via `Auto-Scan: ON/OFF` or the tray menu) using an instant USB root red-flag check (`autorun.inf`, hidden `.lnk`/script worms, double-extension & folder-spoofing `.exe` decoys) plus Windows Defender targeted CLI scanning (`MpCmdRun.exe`).
- **Safe Eject**: One-click safe hardware ejection via `CM_Request_Device_EjectW`.

### Peripheral Polling & Input Testers
- **Mouse Polling Rate & Jitter Tester (`Mouse`)**: Raw Input live Hz, average/peak polling rate, and frame-interval jitter measurement.
- **Controller Polling Rate, Drift & Circularity (`Pad Hz`)**: Raw Input HID gamepad/joystick polling rate plus live dual-stick drift and circularity radar.
- **Keyboard Tester (`Keys`)**: Raw Input scan rate, switch chatter detection (`< 35 ms`), and NKRO rollover verification.

### Utilities, Logging & Automation
- **Disconnect & Brownout Event Timeline**: Tracks plug/unplug and brownout events with CSV export.
- **Floating Always-on-Top Mini HUD (`Ctrl+Shift+U`)**: Compact live write/read overlay accessible via global hotkey.
- **System Tray & Alerts**: Minimize to tray with throttle and disconnect balloon alerts.
- **One-Click AC USB Selective Suspend Toggle**: Quickly toggle Windows AC USB selective suspend for troubleshooting.
- **Network Live Link Speed & Diagnostics (`Net`)**: Supports both **Ethernet** (100 Mbps–10 Gbps, 100 Mbps speed-drop warning, USB-Ethernet tagging, EEE power-saving check) and **Wi-Fi** (`netsh wlan` radio generation Wi-Fi 5/6/6E/7, 2.4/5/6 GHz band, channel, signal %, and 2.4 GHz / weak-signal warnings), plus live Down/Up Mbps sparkline, packet error/discard deltas, and Router vs. Internet (`1.1.1.1`) ping/jitter verdict.

### All-I/O One-Stop Diagnostics (Top Health Strip)
- **One-Glance All-I/O Health Strip**: Three clickable status pills (`Drivers`, `Net`, `Disks`) at the top of the main window with green/amber/gray health indicators that open each diagnostic panel directly.
- **USB Driver Health & Reset (`Drivers`)**: Lists Windows USB driver versions, providers, and WMI error codes with one-click `pnputil /restart-device` recovery.
- **Internal NVMe / SATA Storage & TRIM Inspector (`Disks`)**: Lists physical drives via `MSFT_PhysicalDisk` and `MSFT_StorageReliabilityCounter` (Bus type `NVMe`/`SATA`/`USB`, media type, size, health, S.M.A.R.T. wear/temp/hours/errors) plus Windows `TRIM` status.

---

## Quick Start

### Run the Pre-Built Release
1. Open the `Release/` folder.
2. Double-click **`IOFlint.exe`**.

> **Note:** Features that restart USB drivers (`pnputil /restart-device`) or toggle Windows AC power settings will prompt for administrator privileges when used.

### Keyboard Shortcuts
| Shortcut | Action |
| :--- | :--- |
| `Ctrl+F` | Open / focus live port search bar |
| `Ctrl+Shift+U` | Toggle floating Always-on-Top Mini HUD (global hotkey) |

---

## Build from Source

### Requirements
- Windows 10/11 with **.NET SDK 8.0+** (or Visual Studio 2022 with .NET desktop development workload).

### Option 1: One-Click Build Script
Double-click **`build.bat`** in the project root. It compiles `src\IOFlint.sln` in `Release` configuration and updates `Release\IOFlint.exe`.

### Option 2: Command Line
```bat
dotnet build src\IOFlint.sln -c Release
```
The compiled executable is placed in `src\bin\Release\net48\IOFlint.exe`.

### Option 3: Visual Studio
Open `src\IOFlint.sln`, set configuration to **Release | Any CPU**, and press **Build (`Ctrl+Shift+B`)**.

---

## Project Structure

```text
IOFlint_Final_Project/
├── Release/
│   └── IOFlint.exe                # Ready-to-run final Windows executable
├── src/
│   ├── IOFlint.sln                # Visual Studio / .NET solution
│   ├── IOFlint.csproj             # .NET Framework 4.8 WinForms project file
│   ├── app.ico                     # Multi-resolution application icon (16px–256px)
│   ├── Properties/
│   │   └── AssemblyInfo.cs         # Version & Windows file metadata
│   ├── Program.cs                  # Application entry point
│   ├── Live.cs                     # Main live controller, tray icon, hotkeys, exports
│   ├── Map.cs                      # Custom-drawn dark topology map, badges, search UI
│   ├── Reader.cs                   # Windows SetupAPI / WMI USB topology & device enumeration
│   ├── Scan.cs / Controller.cs / Port.cs / Socket.cs
│   │                               # Core USB topology data models
│   ├── UsbSpeedMonitor.cs          # Live USB write/read engine, UASP/BOT, benchmark, SMART, fake-flash check
│   ├── UsbMalwareScanner.cs        # USB root red-flag heuristics & Windows Defender MpCmdRun targeted scanner
│   ├── PollingTesterForm.cs        # Raw Input mouse polling rate & jitter tester
│   ├── ControllerTesterForm.cs     # Raw Input HID controller polling, stick drift & circularity radar
│   ├── KeyboardTesterForm.cs       # Raw Input keyboard scan rate, chatter & NKRO tester
│   ├── EthernetMonitorForm.cs      # Ethernet & Wi-Fi link speed, band/signal, errors, ping & EEE diagnostics
│   ├── StorageBusForm.cs           # Internal NVMe / SATA bus, S.M.A.R.T. reliability & TRIM checker
│   ├── EventLogForm.cs             # USB disconnect & brownout timeline viewer
│   ├── MiniHudForm.cs              # Always-on-top live speed mini HUD
│   ├── Report.cs                   # Text & HTML diagnostic report builder
│   ├── UserPrefs.cs                # Persistent port nicknames, baselines & settings
│   └── DarkWindow.cs               # Native Win32 dark title bar & explorer scrollbar helpers
├── build.bat                       # Windows one-click Release build script
├── README.md                       # Project documentation
├── CHANGELOG.md                    # Version history
└── .gitignore                      # Standard .NET / Visual Studio ignore rules
```
