# BatteryBar

Lightweight Windows 10/11 taskbar & system-tray battery monitor written in **C# (.NET 8)** for wireless mice, keyboards, and gamepads — featuring **1% battery precision** from raw cell voltage for CompX/VXE mice.

## Features

- **Per-Device Taskbar Boxes:** Displays each connected device in its own customizable box next to the system tray (hides automatically when no devices are connected or during fullscreen games/videos).
- **Live Appearance Controls:** Adjust background transparency (`0%–100%`), border transparency (`0%–100%`), corner radius, inter-box spacing, padding, font size, and color theme (`Dark`, `Black`, `Light`) with real-time live preview.
- **Icon-Only Mode for Unsupported Devices:** Optional `Show unsupported devices` setting displays only the device icon (`⌨️` / `🎮`) with no fake percentage or `--%` clutter, while hiding disconnected/standby receivers.
- **1% Precision on VXE / ATK / CompX Mice:** Many CompX mouse firmwares quantize their reported percentage byte to steps of 5% (`80%`, `85%`, ...), while also transmitting the exact battery voltage in millivolts (`mV`). BatteryBar reads the raw voltage (`mV`) and maps it through a smoothed Li-Po discharge curve to show **every single integer percentage (`0%–100%`)**.
- **Multi-Provider Architecture:**
  - `CompxHidProvider` — VXE Dragonfly R1 / R1 SE+ / ATK / VGN 2.4 GHz receivers (`0x3554`, `0x373B`).
  - `RealtekMchoseProvider` — Realtek-based MCHOSE 2.4 GHz receivers (`0BDA:4762` A5 Ultra / G3 8K, `3837:100C`) via HID Feature Report `0x11`.
  - `WindowsPnpBatteryProvider` — Native Windows Bluetooth/PnP battery properties (`DEVPKEY_Device_BatteryPlusCharging`).
  - `BleGattBatteryProvider` — Direct BLE GATT Battery Service (`0x180F` / `0x2A19`) polling with deduplication and `bluetoothAliases` support.
  - `CustomJsonHidProvider` — Extensible `devices.json` rules for HID devices (e.g. GameSir Nova 2 Lite `0xFF7A`) + Sony DualShock 4 / DualSense USB & Bluetooth battery reporting.
- **Built-in HID & BLE Diagnostics:** Inspect vendor HID interfaces (`UsagePage >= 0xFF00`), run passive HID sniffing, test OnMicro `0xFFB5` (`B5-01`), or run `BatteryBar.exe --probe` / `--ble-dump` from the terminal.

## Will This Work With Any Device? (Compatibility & Limitations)

Because wireless peripherals do not share a single universal battery standard, compatibility depends on how a device connects:

### Works Automatically (Brand-Agnostic)
- **Standard Bluetooth / BLE Peripherals:** Any Bluetooth keyboard, mouse, controller, or headset that exposes battery via Windows PnP (`DEVPKEY_Device_BatteryPlusCharging`) or the standard **BLE GATT Battery Service (`0x180F` / `0x2A19`)**. *(Granularity depends on the device's own firmware — e.g., if the firmware sends steps of 10%, Windows receives steps of 10%.)*
- **Sony DualShock 4 & DualSense Controllers:** Supported natively over USB and Bluetooth HID.

### Supported 2.4 GHz Receivers (Protocol-Specific)
- **CompX / Nordic 2.4 GHz Mice (`devices.json`):** Tested live on **VXE Dragonfly R1 Wireless** (`3554:F58A`); also includes IDs for **VXE R1 SE+** (`373B:1085`) and `3554:F58B`. Reads raw `mV` cell voltage for 1% precision.
- **Realtek / MCHOSE 2.4 GHz Mice (`devices.json`):** Experimental/community-protocol support for **MCHOSE A5 Ultra / G3 8K** (`0BDA:4762`) and `3837:100C` (`0xFF01` Feature Report `0x11`).
- **Custom JSON HID Devices (`devices.json`):** Includes community protocol rules for **GameSir Nova 2 Lite / T4N2** (`3537:1098`, `3537:100F`).

### Current Limitations (What Will Not Report Battery Yet)
- **Other Proprietary 2.4 GHz Dongles:** Brands like **Logitech (`HID++`)**, **Razer**, **Corsair**, **SteelSeries**, **Attack Shark**, and **Ajazz** each use proprietary 2.4 GHz HID protocols and do not yet have dedicated providers in this release.
- **Hardware That Does Not Broadcast Battery Over 2.4 GHz:** Some budget/white-label receivers (such as the OnMicro `HS6209` `32C2:0018` in **Hawk H255** or the `3537:1040` XInput dongle in **GameSir Nova Lite**) do not transmit live battery telemetry from the device to the 2.4 GHz receiver. For those devices, switch to Bluetooth (if supported) or enable **Show unsupported devices** to display an icon-only indicator.
- **Proprietary Bluetooth Audio Headsets:** Headsets that use vendor-private SPP/RFCOMM protocols instead of Windows PnP or BLE `0x180F` are not detected.

### Tested Hardware Matrix

| Device | Connection | Support Status | Notes |
| --- | --- | --- | --- |
| **VXE Dragonfly R1 Wireless** (`3554:F58A`) | 2.4 GHz Dongle | **Full (1% precision)** | Reads raw cell voltage (`mV`) via HID `0xFF02` and keeps last value cached during mouse sleep. |
| **MCHOSE A5 Ultra / Realtek** (`0BDA:4762`) | 2.4 GHz Dongle | **Added (Community protocol)** | Queries `0xFF01` 65-byte Feature Report `0x11` (`XOR 0xFF`); awaiting live verification on physical hardware. |
| **Hawk H255 / `BT5.0 KB`** | Bluetooth (BLE) | **Full (FW steps)** | Reads live battery via BLE GATT `0x180F` (`0x2A19`). Firmware only sends 10% steps with no voltage characteristic. |
| **Hawk H255** (`32C2:0018`, `HS6209`) | 2.4 GHz Dongle | **Hardware limited (Icon-only)** | Verified via `B5-01`/`B5-05` & passive sniff: firmware keeps `0x38` static across charge levels and emits no battery telemetry over 2.4 GHz. |
| **GameSir Nova 2 Lite / T4N2** (`3537:1098`) | 2.4 GHz Dongle | **JSON rule included** | Configured for `0xFF7A` (`00 01 01`), not verified locally on physical hardware. |
| **GameSir Nova Lite** (`3537:1040`) | 2.4 GHz Dongle | **Firmware limited (Icon-only)** | Shown when powered on (`3537:1040`), hidden when standby (`3537:2106`). Dongle emulates XInput (`Type=1` stub) and ignores `0xFF7A` `00 01 01` queries. |

## Build, Test & Publish

Requires **.NET 8 SDK** on Windows 10/11:

```powershell
dotnet test BatteryBar.sln -c Release
dotnet build BatteryBar.sln -c Release
```

Publish a standalone single-file executable:

```powershell
dotnet publish src/BatteryBar/BatteryBar.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Run quick CLI diagnostics:

```powershell
.\publish\BatteryBar.exe --probe
.\publish\BatteryBar.exe --ble-dump
```

## Contributing New Devices (`devices.json` / `IBatteryProvider`)

- **No-code additions:** Add new CompX `VID/PID` entries, custom HID polling rules, or Bluetooth display-name aliases directly in `src/BatteryBar/devices.json`.
- **New protocols:** Implement `IBatteryProvider` in `src/BatteryBar/Services/Providers/` (e.g., Logitech `HID++` or Razer).
- **Reporting hardware:** Open a GitHub issue with the output from **HID Tanılama** (`Copy Report` / `--probe` / `--ble-dump`).

## License

MIT License — see [LICENSE](LICENSE).
