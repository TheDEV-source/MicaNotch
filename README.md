# Mica Notch

A small, original Windows 11 desktop companion inspired by the idea of an adaptive top-edge notch. It is not affiliated with Bloom.

## What it does

- Sits at the top-center of the primary display and opens when hovered.
- Shows the current time, date, and battery status.
- Includes a working focus timer with 25, 5, and 15 minute presets.
- Includes a quick note that is saved locally in the current Windows profile.
- Folds away when the pointer leaves, unless pinned open.
- Press `Esc` to fold the panel, or `Ctrl+Q` to close the app.

Mica Notch does not replace the Windows taskbar or change system settings. The first version does not connect to music services, Wi-Fi, Bluetooth, brightness, or weather.

## Build

Requires Windows and the .NET 8 SDK with the Windows Desktop runtime.

```powershell
dotnet build .\MicaNotch.csproj -c Release
```

The included `NuGet.Config` clears package sources because the project has no external NuGet dependencies.

The app is a framework-dependent WPF application. The build output is under `bin\Release\net8.0-windows\`.

## Inspiration

Bloom's Island inspired the general idea of a compact notch that expands into useful modes. This project is a clean implementation with its own name, layout, colors, and code.

## License

This original implementation is offered under the MIT License. See [LICENSE](LICENSE).

