# Mica Notch

A small, original Windows 11 desktop companion inspired by the idea of an adaptive top-edge notch. It is not affiliated with Bloom. It now opens in a top-edge notch shape, with a floating-pill option in Settings.

## What it does

- Sits at the top-center of the primary display and opens when hovered.
- Offers a top-edge notch or floating-pill appearance.
- Shows the current time, date, and battery status.
- Includes a working focus timer with 25, 5, and 15 minute presets.
- Includes a quick note that is saved locally in the current Windows profile.
- Shows a save indicator and character count while notes are edited.
- Folds away when the pointer leaves, unless pinned open.
- Adds a system-tray icon for show/hide, quick focus, and exit actions.
- Smoothly animates both panel size and position when opening or folding.
- Saves appearance, hover behavior, start-hidden, and animation-pacing settings locally.
- Press `Esc` to fold the panel, or `Ctrl+Q` to close the app.

The `×` button hides the panel to the system tray. Left-click the tray icon to show or hide it, or right-click for the menu. Choose **Exit** in the menu to quit. In Settings, choose a notch or pill, enable or disable hover-to-open, start hidden in the tray, and pick Smooth, Balanced, or Quick animation pacing.

The focus timer measures elapsed time with a monotonic clock, so short UI pauses do not make the countdown drift. The time display follows the Windows short-time format, and unknown battery readings are shown as unavailable rather than as a full battery.

Mica Notch does not replace the Windows taskbar or change system settings. The first version does not connect to music services, Wi-Fi, Bluetooth, brightness, or weather.

## Build

Requires Windows and the .NET 8 SDK with the Windows Desktop runtime.

```powershell
dotnet build .\MicaNotch.csproj -c Release
```

The included `NuGet.Config` clears package sources because the project has no external NuGet dependencies.

The app is a framework-dependent WPF application. The build output is under `bin\Release\net8.0-windows\`. The release ZIP contains the app and its runtime files; install the .NET 8 Windows Desktop Runtime if Windows says it is missing. Settings and notes are stored in `%LOCALAPPDATA%\MicaNotch`.

## Inspiration

Bloom's Island inspired the general idea of a compact notch that expands into useful modes. This project is a clean implementation with its own name, layout, colors, and code.

## License

This original implementation is offered under the MIT License. See [LICENSE](LICENSE).

