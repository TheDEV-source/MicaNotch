# Mica Notch

A compact Windows 11 desktop companion inspired by adaptive notch interfaces. Mica Notch is an original project and is not affiliated with Bloom.

## What’s new in v2.1.2

- Media refresh errors no longer leave old track details on screen. A cover-art-only error keeps the current track and retries the artwork later.
- Corrected the About screen’s fallback version string.

## What’s new in v2.1.1

- Media shows a clear fallback when a player provides neither artist nor album information.
- Updated the app and About version to v2.1.1.

## What’s new in v2.1.0

- The Today action card now recognizes a paused focus session and offers a one-click resume, keeping focus visible alongside media and upcoming plans.
- Updated the app and About version to v2.1.0.

## What’s new in v2.0.0

- The Today dashboard now adapts its main action to what is happening: an active focus session, current media, the next planned item, or a one-click focus start.
- Smart glance is now presented as a useful optional feature instead of an experimental Beta setting. Existing preferences are preserved during the upgrade.
- The About screen and app package now identify this major release as v2.0.0.

## What’s new in v1.6.0

- Promoted media and glance improvements from the 1.5 beta into a stable release.

## What’s new in v1.5.0

- Media mode reads the active Windows media session and shows the track, artist, playback state, progress, and cover art when the player provides them.
- Added an optional compact glance line for a running focus timer, the next planned item, or current media.
- Added a 760 ms motion preset and a Reduce motion setting that also disables the ambient pulse.
- Added an opt-in Beta mode for experimental glance features. Beta builds are distributed separately as GitHub prereleases.
- Started a separate native Rust preview in [`../MicaNotchRust`](../MicaNotchRust/README.md); it is not a replacement for this app yet.

## What’s new in v1.3.1

- Smoother expand/collapse timing with ease-in/ease-out motion, matching fade and content glide, and responsive reversals.
- Fixed a startup-time settings event that could prevent the window from appearing.

## What’s new in v1.3.2

- Corrected weather temperature units for metric and US regions.
- Improved `.ics` imports for all-day events, local times, time zones, folded lines, and escaped event titles.
- Dropped items now stay as captures without producing an overdue reminder; invalid task times show a clear message.
- Fixed the first low-battery alert being cleared during startup.
- Mode visibility now covers all ten modes, prevents hiding every mode, and skips hidden modes when cycling.
- Turning clipboard capture off pauses and hides history; use Clear history to erase its local file.

## What’s new in v1.3.3

- Active mode is highlighted, and keyboard focus is visible on buttons.
- Planner controls wrap to fit the available panel width; press Enter in the title field to save an item.
- Pin shortcuts with Enter, remove pinned shortcuts from their right-click menu, and get clearer action feedback.
- Added a custom violet Mica tray icon and the app version to About.
- Changing notch/pill style updates the collapsed width and position immediately.

## What’s new in v1.4.0

- Reworked the notch into a layered glass surface with a branded accent mark, softly lit edges, and a smoother expanded card.
- Added a gentle ambient glow, a scale-and-slide open/close reveal, and short crossfade transitions between modes.
- Refined the dark surfaces and mode navigation while preserving the existing layout, modes, and preferences.

## What’s new in v1.4.1

- Accent changes now recolor the active mode immediately.
- Made the ambient logo glow independent from the shadow effect so it remains smooth across WPF rendering configurations.
- Accent color changes update the shadow from a safe effect copy.

## What’s new in v1.3

- Ten switchable modes: Today, Media, Planner, Focus, Notes, Controls, Clipboard, Launch, Alerts, and Settings.
- A top-edge notch or floating-pill layout, smoother resize/position animation, hover-to-open, tray controls, and launch-at-sign-in option.
- Local calendar and task planner with month navigation, due times, reminders, and `.ics` import.
- Focus timer with presets and completion alerts; current time, date, battery, optional manually requested weather, and next planner item on Today.
- Media transport keys, volume controls, pinned app shortcuts, Windows Settings shortcuts for display, Wi-Fi, Bluetooth, and notifications.
- Optional local clipboard history, search and pin; clipboard capture is off until enabled.
- Drag text, links, and files onto the notch to capture them into the local planner.
- Smart local alerts, quiet hours, keyboard shortcuts, mouse-wheel mode switching, accent colors, mode visibility/order, and display selection.

## Feature notes

Mica Notch stores notes, planner items, settings, alerts, pinned shortcuts, and clipboard history in `%LOCALAPPDATA%\MicaNotch`. Clipboard capture starts off; turning it off pauses capture and hides saved items, while **Clear history** erases them. Weather is requested only when you enter a city and press the weather button. Notification previews are hidden by default.

Media details depend on the player publishing them to Windows. Media transport buttons send standard Windows media keys. Wi-Fi, Bluetooth, display/brightness, and Windows notification options open their Windows Settings pages; they are not changed directly by the app. Live activity coverage currently includes focus sessions, planner reminders, and captured items; it does not monitor downloads or file transfers. Notifications are Mica Notch’s own alert list and tray tips, not a reader for Windows notification history.

## Build

Requires Windows and the .NET 8 SDK with the Windows Desktop runtime.

```powershell
dotnet build .\MicaNotch.csproj -c Release
```

The project targets the Windows 10.0.19041 API contract for Windows media integration. Restore Windows SDK references from nuget.org before building. The app is framework-dependent; install the .NET 8 Windows Desktop Runtime if Windows says it is missing. Settings and local content are stored in `%LOCALAPPDATA%\MicaNotch`.

## Inspiration

Bloom’s Island inspired the general idea of a compact notch that expands into useful modes. This project has its own name, layout, colors, and code.

## License

This original implementation is offered under the MIT License. See [LICENSE](LICENSE).

