use std::sync::atomic::{AtomicBool, Ordering};
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, RECT, WPARAM};
use windows::Win32::Graphics::Gdi::{
    BeginPaint, COLORREF, CreateSolidBrush, DeleteObject, EndPaint, FillRect, HBRUSH, HGDIOBJ,
    PAINTSTRUCT, RoundRect, SelectObject, SetBkMode, SetTextColor, TRANSPARENT, TextOutW,
};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::WindowsAndMessaging::{
    CS_HREDRAW, CS_VREDRAW, CreateWindowExW, DefWindowProcW, DispatchMessageW, GetMessageW,
    GetSystemMetrics, GetWindowRect, HWND_TOPMOST, LWA_COLORKEY, MSG, PostQuitMessage,
    RegisterClassW, SM_CXSCREEN, SW_SHOW, SWP_NOACTIVATE, SWP_SHOWWINDOW,
    SetLayeredWindowAttributes, SetTimer, SetWindowPos, ShowWindow, TranslateMessage, WM_DESTROY,
    WM_LBUTTONUP, WM_PAINT, WM_TIMER, WNDCLASSW, WS_EX_LAYERED, WS_EX_TOOLWINDOW, WS_EX_TOPMOST,
    WS_POPUP,
};
use windows::core::w;

static EXPANDED: AtomicBool = AtomicBool::new(false);
const COMPACT_WIDTH: i32 = 380;
const COMPACT_HEIGHT: i32 = 76;
const EXPANDED_WIDTH: i32 = 760;
const EXPANDED_HEIGHT: i32 = 600;

fn main() -> windows::core::Result<()> {
    unsafe {
        let instance = GetModuleHandleW(None)?;
        let class = WNDCLASSW {
            style: CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc: Some(window_proc),
            hInstance: instance.into(),
            lpszClassName: w!("MicaNotchRustWindow"),
            hbrBackground: HBRUSH::default(),
            ..Default::default()
        };
        RegisterClassW(&class);

        let screen_width = GetSystemMetrics(SM_CXSCREEN);
        let hwnd = CreateWindowExW(
            WS_EX_TOPMOST | WS_EX_LAYERED | WS_EX_TOOLWINDOW,
            w!("MicaNotchRustWindow"),
            w!("Mica Notch · Rust beta"),
            WS_POPUP,
            (screen_width - COMPACT_WIDTH) / 2,
            0,
            COMPACT_WIDTH,
            COMPACT_HEIGHT,
            None,
            None,
            Some(instance.into()),
            None,
        )?;
        SetLayeredWindowAttributes(hwnd, COLORREF(0), 0, LWA_COLORKEY)?;
        ShowWindow(hwnd, SW_SHOW);

        let mut message = MSG::default();
        while GetMessageW(&mut message, None, 0, 0).into() {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }
    Ok(())
}

unsafe extern "system" fn window_proc(
    hwnd: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    unsafe {
        match message {
            WM_LBUTTONUP => {
                let expanded = !EXPANDED.load(Ordering::Relaxed);
                EXPANDED.store(expanded, Ordering::Relaxed);
                let _ = SetTimer(hwnd, 1, 16, None);
                LRESULT(0)
            }
            WM_TIMER => {
                let mut rect = RECT::default();
                let _ = GetWindowRect(hwnd, &mut rect);
                let expanded = EXPANDED.load(Ordering::Relaxed);
                let target_width = if expanded {
                    EXPANDED_WIDTH
                } else {
                    COMPACT_WIDTH
                };
                let target_height = if expanded {
                    EXPANDED_HEIGHT
                } else {
                    COMPACT_HEIGHT
                };
                let width = rect.right - rect.left;
                let height = rect.bottom - rect.top;
                let next_width = approach(width, target_width);
                let next_height = approach(height, target_height);
                let left = (GetSystemMetrics(SM_CXSCREEN) - next_width) / 2;
                let _ = SetWindowPos(
                    hwnd,
                    Some(HWND_TOPMOST),
                    left,
                    0,
                    next_width,
                    next_height,
                    SWP_NOACTIVATE | SWP_SHOWWINDOW,
                );
                if next_width == target_width && next_height == target_height {
                    let _ = windows::Win32::UI::WindowsAndMessaging::KillTimer(hwnd, 1);
                }
                let _ = windows::Win32::Graphics::Gdi::InvalidateRect(Some(hwnd), None, false);
                LRESULT(0)
            }
            WM_PAINT => {
                paint_notch(hwnd);
                LRESULT(0)
            }
            WM_DESTROY => {
                PostQuitMessage(0);
                LRESULT(0)
            }
            _ => DefWindowProcW(hwnd, message, wparam, lparam),
        }
    }
}

fn approach(current: i32, target: i32) -> i32 {
    let distance = target - current;
    if distance.abs() <= 2 {
        target
    } else {
        current + (distance as f32 * 0.24).round() as i32
    }
}

unsafe fn paint_notch(hwnd: HWND) {
    unsafe {
        let mut paint = PAINTSTRUCT::default();
        let dc = BeginPaint(hwnd, &mut paint);
        let width = paint.rcPaint.right;
        let height = paint.rcPaint.bottom;

        // Black is the layered window's transparent color key.
        let background = CreateSolidBrush(COLORREF(0));
        let body = CreateSolidBrush(COLORREF(0x00252220));
        FillRect(dc, &paint.rcPaint, background);
        let old_brush = SelectObject(dc, HGDIOBJ(body.0));
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, COLORREF(0x00F7F4FF));
        RoundRect(dc, 0, 0, width, height, 42, 42);

        let mut time = windows::Win32::Foundation::SYSTEMTIME::default();
        windows::Win32::System::SystemInformation::GetLocalTime(&mut time);
        let label = if EXPANDED.load(Ordering::Relaxed) {
            format!(
                "Mica Notch · Rust beta     {:02}:{:02}     Click to fold",
                time.wHour, time.wMinute
            )
        } else {
            format!(
                "MICA NOTCH     {:02}:{:02}     •     click to open",
                time.wHour, time.wMinute
            )
        };
        let text: Vec<u16> = label.encode_utf16().collect();
        TextOutW(dc, 28, 28, &text);

        SelectObject(dc, old_brush);
        let _ = DeleteObject(HGDIOBJ(body.0));
        let _ = DeleteObject(HGDIOBJ(background.0));
        EndPaint(hwnd, &paint);
    }
}

