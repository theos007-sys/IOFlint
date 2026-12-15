# Changelog

## Final Release
- Populated complete Windows executable assembly metadata (`1.0.0.0` / `Final`), Visual Studio solution (`IOFlint.sln`), build script (`build.bat`), and full project documentation.
- Added **Ethernet Live Link Speed & Diagnostics** (`Net` panel & tray): negotiated link speed with 100 Mbps speed-drop warning, USB-Ethernet tagging, live Download/Upload Mbps sparkline, packet error/drop counters, Router vs. Internet ping/jitter verdict, and NIC EEE power-saving check.
- Upgraded **Mouse** and **Controller** polling rate testers to dedicated background Raw Input threads with 250 ms QPC sliding-window math for accurate 1K / 4K / 8K Hz reporting.
- Added **USB Driver Health & Reset** (`Drivers` panel) with WMI error code inspection and one-click `pnputil /restart-device`.
- Added **Per-Controller Power-Budget Bars** (mA draw tracking).
- Added **Cable Grader** (`A+` to `F`) and **Write-Cache Policy** indicator (`Quick Removal` vs `Write Cache ON`).
- Added **32 MB SHA-256 Fake Flash Drive Quick-Check** (`Check`).
- Added **`Ctrl+F` Live Port Search** and **Auto-CSV on drive plug-in**.
- Removed theme switcher to preserve the clean native dark UI; excluded System Timer Resolution hooks to avoid input jitter.

## v3.0
- Added **Dual-Stick Drift & Circularity Radar** to the Controller Tester.
- Added **Keyboard Tester** (Raw Input scan rate, switch chatter `< 35 ms`, NKRO).
- Added **Port A / B Comparison** (`Compare`), **Disconnect & Brownout Event Timeline**, and **Safe Eject** (`CM_Request_Device_EjectW`).
- Added **S.M.A.R.T. Temperature & Health** (`MSFT_StorageReliabilityCounter`), full-page **PNG / HTML Snapshot Export**, global **`Ctrl+Shift+U` Mini HUD hotkey**, **Start with Windows (`--tray`)**, and throttle/disconnect balloon alerts.

## v2.1
- Added **Controller Polling Rate Tester** (`Pad Hz`) using Raw Input HID Gamepad/Joystick events with friendly device names.

## v2.0
- Added **UASP/BOT Detection**, drive-to-port correlation, and bottleneck warnings.
- Added **Mouse Polling Rate & Jitter Tester** (`Mouse`), per-controller bandwidth/contention badges, and built-in **64 MB Sequential + 4K Benchmark** (`Bench`).
- Added plug-in auto-highlight & auto-scroll, port nicknames, saved baseline drift detection, floating **Mini HUD**, system tray mode, CSV speed logging, and one-click AC USB selective suspend toggle.

## v1.1
- Added live 500 ms USB write/read/peak speed monitor (`UsbSpeedMonitor`) with 30-second sparkline and header status pill for USBSTOR and UASP drives.

## v1.0
- Initial USB port topology mapper with custom multi-resolution application icon.
