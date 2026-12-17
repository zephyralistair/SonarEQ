# Sonar EQ

[简体中文](README.zh-CN.md) · [Release notes](CHANGELOG.md) · [Development](docs/development.md) · [MIT](LICENSE)

**Keep separate SteelSeries Sonar presets for your headset and speakers.** This small Windows tray app follows the output that GG selects for Game and Chat. When you turn your headset off and GG switches to your speakers, Sonar EQ can apply your speaker presets automatically.

Sonar EQ listens for local GG events. It never queries headset battery status or launches a hardware detection tool. Media, AUX, microphone settings and the Windows default device stay under your control.

![Sonar EQ showing verified Game and Chat presets and independent speaker rules](docs/preview-en.png)

*Interface preview using simulated GG data. Windows controls may look different.*

## Get started

1. Use Windows 11 with .NET Framework 4.8 or later in the 4.x family. Open SteelSeries GG, enable Sonar in Classic mode, and configure [automatic output switching](https://support.steelseries.com/hc/en-us/articles/34430664112909-Sound-Device-Manager). Check that GG itself switches devices.
2. Extract the portable ZIP to a permanent folder and run `SonarEQ.exe`. No compiler, installer or administrator rights are required. Builds are unsigned. Run only copies you trust.
3. Choose two device names or distinctive parts of their names. Use the dropdowns to pick presets that already exist in **each channel**. Leave any preset blank to skip that combination.
4. Click **Save and apply**. Turn your headset off and on. Check the two status lines for the device and preset reported by GG.

| Output | Device name contains | Game preset | Chat preset |
| --- | --- | --- | --- |
| Headset | Nova 5 | Arctis | Arctis |
| Speakers | Realtek | Edifier | Edifier |

These are examples. You can use different preset names, including non-English names. Device matching ignores case. If both rules match, neither matches, or a preset name is ambiguous, the app leaves that output alone. Use distinct output names. If your headset and speakers share a single GameDAC endpoint, switching between them may be invisible to the app.

## Controls

| Control | Behavior |
| --- | --- |
| **Read presets** | Reads GG’s current Game and Chat devices and selected presets without changing them. Works while paused. |
| **Sync now** | Reloads GG’s preset list and applies the saved rules. Unsaved edits are ignored. |
| **Compatibility mode** | Adds a routing check every 30 seconds for GG versions that miss notifications. Off by default. |
| **Start at sign-in** | Opt in and save to create a shortcut in your own Windows Startup folder. Existing manual shortcuts remain under your control. |
| **Tray icon** | Left-click for settings. Right-click to sync, pause or exit. Saving settings resumes switching. |

After the first save, closing the window hides it in the tray. Later launches start in the tray. The interface follows the Windows display language, with Simplified Chinese for Chinese locales and English otherwise.

## When GG displays an old preset

A successful write can precede a GG screen refresh. Sonar EQ checks the selected preset IDs after writing and retries the read once if necessary. **Verified** means GG returned the intended preset ID at that time. It does not measure the audio signal.

- Click **Read presets** to check the current selection without reapplying anything.
- If the output itself is still wrong, check GG’s device priorities. If the output is correct and the preset is wrong, check the names in each channel and select **Sync now**.
- If manual sync works but automatic changes go missing, enable compatibility mode. Avoid running another automatic preset switcher alongside this one.

## Updating, privacy and removal

Exit the old copy from the tray and replace the executable in place. Existing 0.1.0 settings load automatically from `%LOCALAPPDATA%\SonarEQ\settings.json`. If you previously made a shortcut in `shell:startup`, keep that shortcut and skip the new opt-in.

The app uses local loopback connections to GG. It does not upload data, record audio or write directly to the Sonar database. To remove it, turn off its sign-in option and save, exit the tray app, delete the portable folder and optionally remove the settings file. Remove any shortcut you created manually. Your GG presets are preserved.

## Project notes

This is an independent project using an undocumented GG interface. It is not affiliated with SteelSeries. GG updates may change compatibility.

The idea was inspired by [SonarSwitcher](https://github.com/michroucka/SonarSwitcher). The [SteelSeries-NET-API notes](https://github.com/DataNext27/SteelSeries-NET-API/blob/b123fa837fd892b4c2846c02f43d292f2e6f7ed4/docs/ARCHITECTURE.md) informed the event handling. Neither project is bundled.

**AI assistance.** ChatGPT helped write the implementation, tests and documentation. The maintainer described the development setting as *ChatGPT 6.3 Astra 极高* and tested the initial version with a Nova 5.

Distributed under the [MIT License](LICENSE).
