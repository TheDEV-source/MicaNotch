# Mica Notch Rust preview

This is a separate, experimental native Windows implementation. It currently draws a transparent, always-on-top notch, shows the local clock, and smoothly expands or folds when clicked. It does not replace the stable .NET app.

## Build

Install Rust and the Visual Studio C++ Build Tools with the Windows SDK, then run `cargo run --release` in this folder. Rust toolchain files are kept outside this project in the workspace-local `.cargo` and `.rustup` directories.

The Rust preview is intentionally small while the app foundations are validated. Tray controls, settings, and Windows media-session integration are the next Rust milestones.

