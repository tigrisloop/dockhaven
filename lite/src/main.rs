#![windows_subsystem = "windows"]

mod settings;

use settings::Settings;
use std::{
    cell::{Cell, RefCell},
    ffi::{c_void, OsStr, OsString},
    mem::{size_of, size_of_val},
    os::windows::ffi::{OsStrExt, OsStringExt},
    path::{Path, PathBuf},
    ptr::{null, null_mut},
};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::{Dwm::*, Gdi::*},
    System::{
        LibraryLoader::{GetModuleHandleW, GetProcAddress},
        Threading::*,
    },
    UI::{Accessibility::*, Controls::Dialogs::*, Controls::*, Shell::*, WindowsAndMessaging::*},
};

const FIRST_APP: usize = 100;
const MENU_BUTTON: usize = 1;
const OVERFLOW_BUTTON: usize = 2;
const REFRESH_TIMER: usize = 1;
const HIDE_TIMER: usize = 2;
const REFRESH: u32 = WM_APP + 1;

thread_local! {
    static DOCK: Cell<HWND> = const { Cell::new(null_mut()) };
    static STATE: RefCell<Option<Dock>> = const { RefCell::new(None) };
}

fn window_dpi(window: HWND) -> i32 {
    unsafe {
        let user32 = GetModuleHandleW(wide("user32.dll").as_ptr());
        if let Some(address) = GetProcAddress(user32, b"GetDpiForWindow\0".as_ptr()) {
            let get_dpi: unsafe extern "system" fn(HWND) -> u32 = std::mem::transmute(address);
            return get_dpi(window).max(96) as i32;
        }
        let dc = GetDC(window);
        if dc.is_null() {
            return 96;
        }
        let dpi = GetDeviceCaps(dc, LOGPIXELSX as i32).max(96);
        ReleaseDC(window, dc);
        dpi
    }
}

fn wide(value: impl AsRef<OsStr>) -> Vec<u16> {
    value.as_ref().encode_wide().chain([0]).collect()
}

fn error(owner: HWND, message: &str) {
    unsafe {
        MessageBoxW(
            owner,
            wide(message).as_ptr(),
            wide("Dockhaven Lite").as_ptr(),
            MB_OK | MB_ICONWARNING,
        )
    };
}

#[derive(Clone, PartialEq, Eq)]
struct App {
    path: Option<PathBuf>,
    name: String,
    window: HWND,
    pid: u32,
    pinned: bool,
}

fn app_name(path: &Path) -> String {
    path.file_stem()
        .unwrap_or(path.as_os_str())
        .to_string_lossy()
        .into_owned()
}

fn same_path(a: &Path, b: &Path) -> bool {
    let a: Vec<u16> = a.as_os_str().encode_wide().collect();
    let b: Vec<u16> = b.as_os_str().encode_wide().collect();
    unsafe {
        windows_sys::Win32::Globalization::CompareStringOrdinal(
            a.as_ptr(),
            a.len() as i32,
            b.as_ptr(),
            b.len() as i32,
            1,
        ) == 2
    }
}

unsafe extern "system" fn collect_window(window: HWND, list: LPARAM) -> BOOL {
    unsafe {
        if IsWindowVisible(window) == 0 || window == GetShellWindow() {
            return 1;
        }
        let style = GetWindowLongPtrW(window, GWL_EXSTYLE) as u32;
        if style & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) != 0
            || (style & WS_EX_APPWINDOW == 0 && !GetWindow(window, GW_OWNER).is_null())
        {
            return 1;
        }
        let mut title = [0; 256];
        let length = GetWindowTextW(window, title.as_mut_ptr(), title.len() as i32);
        if length == 0 {
            return 1;
        }
        let mut cloaked = 0u32;
        DwmGetWindowAttribute(
            window,
            DWMWA_CLOAKED as u32,
            (&mut cloaked as *mut u32).cast(),
            size_of_val(&cloaked) as u32,
        );
        if cloaked != 0 {
            return 1;
        }
        let mut pid = 0;
        GetWindowThreadProcessId(window, &mut pid);
        if pid == 0 || pid == GetCurrentProcessId() {
            return 1;
        }
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        let path = if process.is_null() {
            None
        } else {
            let mut buffer = [0; 32768];
            let mut count = buffer.len() as u32;
            let result = QueryFullProcessImageNameW(process, 0, buffer.as_mut_ptr(), &mut count);
            CloseHandle(process);
            (result != 0).then(|| PathBuf::from(OsString::from_wide(&buffer[..count as usize])))
        };
        let path = path.filter(|path| {
            path.file_name().map_or(true, |name| {
                !name.eq_ignore_ascii_case("ApplicationFrameHost.exe")
            })
        });
        let name = path
            .as_deref()
            .map(app_name)
            .unwrap_or_else(|| String::from_utf16_lossy(&title[..length as usize]));
        let list = &mut *(list as *mut Vec<App>);
        if let Some(existing) = path.as_deref().and_then(|path| {
            list.iter_mut().find(|app| {
                app.path
                    .as_deref()
                    .is_some_and(|saved| same_path(saved, path))
            })
        }) {
            if existing.window.is_null() {
                existing.window = window;
                existing.pid = pid;
            }
        } else {
            list.push(App {
                path,
                name,
                window,
                pid,
                pinned: false,
            });
        }
        1
    }
}

struct Button {
    window: HWND,
    images: HIMAGELIST,
}

impl Drop for Button {
    fn drop(&mut self) {
        unsafe {
            DestroyWindow(self.window);
            if self.images != 0 {
                ImageList_Destroy(self.images);
            }
        }
    }
}

struct Dock {
    file: PathBuf,
    settings: Settings,
    apps: Vec<App>,
    buttons: Vec<Button>,
    collapsed: bool,
}

impl Dock {
    fn refresh(&mut self, window: HWND, force: bool) {
        let mut apps: Vec<_> = self
            .settings
            .pins
            .iter()
            .map(|path| App {
                name: app_name(path),
                path: Some(path.clone()),
                window: null_mut(),
                pid: 0,
                pinned: true,
            })
            .collect();
        unsafe { EnumWindows(Some(collect_window), (&mut apps as *mut Vec<App>) as LPARAM) };
        // Keep running buttons in place as Windows changes foreground order.
        let pinned = self.settings.pins.len();
        apps[pinned..].sort_by(|a, b| {
            a.name
                .cmp(&b.name)
                .then_with(|| a.path.cmp(&b.path))
                .then_with(|| a.window.cmp(&b.window))
        });
        let same_buttons = apps.len() == self.apps.len()
            && apps.iter().zip(&self.apps).all(|(a, b)| {
                a.name == b.name
                    && a.path == b.path
                    && a.pinned == b.pinned
                    && a.window.is_null() == b.window.is_null()
            });
        self.apps = apps;
        if force || !same_buttons {
            self.layout(window);
        }
    }

    fn layout(&mut self, window: HWND) {
        unsafe {
            let mut area: RECT = std::mem::zeroed();
            if SystemParametersInfoW(SPI_GETWORKAREA, 0, (&mut area as *mut RECT).cast(), 0) == 0 {
                return;
            }
            let dpi = window_dpi(window);
            let scale = |pixels| pixels * dpi / 96;
            let padding = scale(5);
            let menu_width = scale(64);
            let app_width = scale(if self.settings.compact { 96 } else { 132 });
            let height = scale(if self.settings.compact { 34 } else { 44 });
            let available = area.right - area.left - padding * 2;
            let mut visible = ((available - menu_width).max(0) / app_width) as usize;
            let overflow = self.apps.len() > visible;
            if overflow {
                visible = ((available - menu_width * 2).max(0) / app_width) as usize;
            }
            visible = visible.min(self.apps.len());
            let width =
                padding * 2 + visible as i32 * app_width + menu_width * (1 + i32::from(overflow));
            let shown_height = if self.collapsed { scale(4) } else { height };
            let x = area.left + (area.right - area.left - width) / 2;
            let y = if self.settings.top {
                area.top
            } else {
                area.bottom - shown_height
            };
            SetWindowPos(
                window,
                HWND_TOPMOST,
                x,
                y,
                width,
                shown_height,
                SWP_NOACTIVATE,
            );

            self.buttons.clear();
            if self.collapsed {
                return;
            }
            let row_height = height - padding * 2;
            for (index, app) in self.apps.iter().take(visible).enumerate() {
                let label = if app.window.is_null() {
                    app.name.clone()
                } else {
                    format!("{} •", app.name)
                };
                let button = add_button(
                    window,
                    FIRST_APP + index,
                    &label,
                    padding + index as i32 * app_width,
                    padding,
                    app_width - 1,
                    row_height,
                    app.path.as_deref(),
                    scale(16),
                );
                self.buttons.push(button);
            }
            let mut x = padding + visible as i32 * app_width;
            if overflow {
                self.buttons.push(add_button(
                    window,
                    OVERFLOW_BUTTON,
                    "More",
                    x,
                    padding,
                    menu_width,
                    row_height,
                    None,
                    0,
                ));
                x += menu_width;
            }
            self.buttons.push(add_button(
                window,
                MENU_BUTTON,
                "Dock",
                x,
                padding,
                menu_width,
                row_height,
                None,
                0,
            ));
        }
    }

    fn update(&mut self, window: HWND, next: Settings) {
        if let Err(problem) = settings::save(&self.file, &next) {
            error(window, &format!("Could not save Lite settings. {problem}"));
            return;
        }
        self.settings = next;
        self.collapsed = false;
        self.refresh(window, true);
        unsafe {
            if self.settings.auto_hide {
                SetTimer(window, HIDE_TIMER, 250, None);
            } else {
                KillTimer(window, HIDE_TIMER);
            }
        }
    }

    fn activate(&self, window: HWND, index: usize) {
        let Some(app) = self.apps.get(index) else {
            return;
        };
        unsafe {
            let mut current_pid = 0;
            GetWindowThreadProcessId(app.window, &mut current_pid);
            if app.pid != 0 && app.pid == current_pid {
                if IsIconic(app.window) != 0 {
                    ShowWindowAsync(app.window, SW_RESTORE);
                }
                SetForegroundWindow(app.window);
            } else if let Some(path) = &app.path {
                let target = wide(path);
                let directory = path.parent().map(wide);
                let result = ShellExecuteW(
                    window,
                    null(),
                    target.as_ptr(),
                    null(),
                    directory
                        .as_ref()
                        .map_or(null(), |directory| directory.as_ptr()),
                    SW_SHOWNORMAL,
                );
                if result as isize <= 32 {
                    error(window, &format!("Could not open {}.", path.display()));
                }
            }
        }
    }

    fn menu(&mut self, window: HWND, button: HWND, index: Option<usize>, overflow: bool) {
        unsafe {
            let menu = CreatePopupMenu();
            if menu.is_null() {
                return;
            }
            let add = |id, label: &str, checked| {
                AppendMenuW(
                    menu,
                    MF_STRING | if checked { MF_CHECKED } else { 0 },
                    id,
                    wide(label).as_ptr(),
                );
            };
            if overflow {
                let first = self.buttons.len().saturating_sub(2);
                for (index, app) in self.apps.iter().enumerate().skip(first) {
                    add(FIRST_APP + index, &app.name, !app.window.is_null());
                }
            } else {
                if let Some(app) = index
                    .and_then(|index| self.apps.get(index))
                    .filter(|app| app.path.is_some())
                {
                    add(
                        7,
                        if app.pinned {
                            "Unpin app"
                        } else {
                            "Pin running app"
                        },
                        false,
                    );
                }
                add(1, "Pin an executable…", false);
                add(2, "Dock at top", self.settings.top);
                add(3, "Auto-hide", self.settings.auto_hide);
                add(4, "Compact buttons", self.settings.compact);
                add(5, "Exit Dockhaven Lite", false);
            }
            let mut anchor: RECT = std::mem::zeroed();
            GetWindowRect(button, &mut anchor);
            let alignment = if self.settings.top {
                TPM_TOPALIGN
            } else {
                TPM_BOTTOMALIGN
            };
            let y = if self.settings.top {
                anchor.bottom
            } else {
                anchor.top
            };
            let command = TrackPopupMenu(
                menu,
                TPM_RETURNCMD | TPM_NONOTIFY | alignment | TPM_RIGHTBUTTON,
                anchor.left,
                y,
                0,
                window,
                null(),
            ) as usize;
            DestroyMenu(menu);
            PostMessageW(window, WM_NULL, 0, 0);
            let mut next = self.settings.clone();
            match command {
                1 => {
                    let Some(path) = choose_executable(window) else {
                        return;
                    };
                    if next.pins.iter().any(|pin| same_path(pin, &path)) {
                        return;
                    }
                    next.pins.push(path);
                }
                2 => next.top = !next.top,
                3 => next.auto_hide = !next.auto_hide,
                4 => next.compact = !next.compact,
                5 => {
                    PostMessageW(window, WM_CLOSE, 0, 0);
                    return;
                }
                7 => {
                    let Some(path) = index
                        .and_then(|index| self.apps.get(index))
                        .and_then(|app| app.path.clone())
                    else {
                        return;
                    };
                    if next.pins.iter().any(|pin| same_path(pin, &path)) {
                        next.pins.retain(|pin| !same_path(pin, &path));
                    } else {
                        next.pins.push(path);
                    }
                }
                FIRST_APP.. => {
                    self.activate(window, command - FIRST_APP);
                    return;
                }
                _ => return,
            }
            self.update(window, next);
        }
    }
}

#[allow(clippy::too_many_arguments)]
fn add_button(
    owner: HWND,
    id: usize,
    label: &str,
    x: i32,
    y: i32,
    width: i32,
    height: i32,
    path: Option<&Path>,
    icon_size: i32,
) -> Button {
    unsafe {
        let window = CreateWindowExW(
            0,
            wide("BUTTON").as_ptr(),
            wide(label.replace('&', "&&")).as_ptr(),
            WS_CHILD | WS_VISIBLE | WS_TABSTOP | BS_PUSHBUTTON as u32,
            x,
            y,
            width,
            height,
            owner,
            id as HMENU,
            GetModuleHandleW(null()),
            null(),
        );
        SendMessageW(
            window,
            WM_SETFONT,
            GetStockObject(DEFAULT_GUI_FONT) as WPARAM,
            0,
        );
        let mut images = 0;
        if let Some(path) = path {
            let mut icon: SHFILEINFOW = std::mem::zeroed();
            SHGetFileInfoW(
                wide(path).as_ptr(),
                0,
                &mut icon,
                size_of::<SHFILEINFOW>() as u32,
                SHGFI_ICON | SHGFI_SMALLICON,
            );
            if !icon.hIcon.is_null() {
                images = ImageList_Create(icon_size, icon_size, ILC_COLOR32 | ILC_MASK, 1, 0);
                if images != 0 {
                    ImageList_ReplaceIcon(images, -1, icon.hIcon);
                    let arrangement = BUTTON_IMAGELIST {
                        himl: images,
                        margin: RECT {
                            left: 6,
                            top: 0,
                            right: 3,
                            bottom: 0,
                        },
                        uAlign: BUTTON_IMAGELIST_ALIGN_LEFT,
                    };
                    SendMessageW(
                        window,
                        BCM_SETIMAGELIST,
                        0,
                        (&arrangement as *const BUTTON_IMAGELIST) as LPARAM,
                    );
                }
                DestroyIcon(icon.hIcon);
            }
        }
        Button { window, images }
    }
}

fn choose_executable(owner: HWND) -> Option<PathBuf> {
    let mut path = vec![0; 32768];
    let filter = wide("Executables\0*.exe\0");
    let mut dialog = OPENFILENAMEW {
        lStructSize: size_of::<OPENFILENAMEW>() as u32,
        hwndOwner: owner,
        lpstrFilter: filter.as_ptr(),
        lpstrFile: path.as_mut_ptr(),
        nMaxFile: path.len() as u32,
        Flags: OFN_FILEMUSTEXIST | OFN_NOCHANGEDIR,
        ..unsafe { std::mem::zeroed() }
    };
    let result = unsafe { GetOpenFileNameW(&mut dialog) };
    if result == 0 {
        return None;
    }
    let length = path.iter().position(|&unit| unit == 0)?;
    let path = PathBuf::from(OsString::from_wide(&path[..length]));
    if path
        .extension()
        .is_some_and(|extension| extension.eq_ignore_ascii_case("exe"))
    {
        Some(path)
    } else {
        error(owner, "Select a Windows executable (.exe).");
        None
    }
}

unsafe extern "system" fn shell_event(
    _: HWINEVENTHOOK,
    event: u32,
    window: HWND,
    object: i32,
    child: i32,
    _: u32,
    _: u32,
) {
    if !window.is_null()
        && object == OBJID_WINDOW
        && child == 0
        && (event == EVENT_OBJECT_DESTROY || unsafe { GetAncestor(window, GA_ROOT) == window })
    {
        DOCK.with(|dock| unsafe { PostMessageW(dock.get(), REFRESH, 0, 0) });
    }
}

unsafe extern "system" fn window_proc(
    window: HWND,
    message: u32,
    wparam: WPARAM,
    lparam: LPARAM,
) -> LRESULT {
    if message == WM_DESTROY {
        unsafe { PostQuitMessage(0) };
        return 0;
    }

    let handled = STATE.with(|state| {
        let Ok(mut state) = state.try_borrow_mut() else {
            return false;
        };
        let Some(dock) = state.as_mut() else {
            return false;
        };
        unsafe {
            match message {
                REFRESH => {
                    SetTimer(window, REFRESH_TIMER, 100, None);
                }
                WM_TIMER if wparam == REFRESH_TIMER => {
                    KillTimer(window, REFRESH_TIMER);
                    dock.refresh(window, false);
                }
                WM_TIMER if wparam == HIDE_TIMER => {
                    let mut point: POINT = std::mem::zeroed();
                    let mut rect: RECT = std::mem::zeroed();
                    if GetCursorPos(&mut point) != 0
                        && GetWindowRect(window, &mut rect) != 0
                        && PtInRect(&rect, point) == 0
                    {
                        KillTimer(window, HIDE_TIMER);
                        dock.collapsed = true;
                        dock.layout(window);
                    }
                }
                WM_MOUSEMOVE if dock.collapsed => {
                    dock.collapsed = false;
                    dock.layout(window);
                    SetTimer(window, HIDE_TIMER, 250, None);
                }
                WM_DISPLAYCHANGE | WM_DPICHANGED | WM_SETTINGCHANGE => dock.layout(window),
                WM_COMMAND => {
                    let id = wparam & 0xffff;
                    match id {
                        MENU_BUTTON | OVERFLOW_BUTTON => {
                            dock.menu(window, lparam as HWND, None, id == OVERFLOW_BUTTON)
                        }
                        FIRST_APP.. => dock.activate(window, id - FIRST_APP),
                        _ => return false,
                    }
                }
                WM_CONTEXTMENU => {
                    let clicked = wparam as HWND;
                    let id = GetDlgCtrlID(clicked) as usize;
                    dock.menu(window, clicked, id.checked_sub(FIRST_APP), false);
                }
                _ => return false,
            }
        }
        true
    });
    if handled {
        0
    } else {
        unsafe { DefWindowProcW(window, message, wparam, lparam) }
    }
}

fn main() {
    let file = std::env::var_os("DOCKHAVEN_LITE_DATA")
        .map(PathBuf::from)
        .or_else(|| {
            std::env::var_os("LOCALAPPDATA")
                .map(|value| PathBuf::from(value).join("Dockhaven Lite"))
        });
    let Some(file) = file
        .filter(|file| file.is_absolute())
        .map(|folder| folder.join("settings.json"))
    else {
        error(null_mut(), "The Lite settings folder could not be located.");
        return;
    };

    unsafe {
        let mutex = CreateMutexW(null(), 0, wide(r"Local\DockhavenLite").as_ptr());
        if mutex.is_null() {
            error(null_mut(), "Could not start Dockhaven Lite.");
            return;
        }
        if GetLastError() == ERROR_ALREADY_EXISTS {
            CloseHandle(mutex);
            return;
        }
        let result = run(file);
        CloseHandle(mutex);
        if let Err(message) = result {
            error(null_mut(), &message);
        }
    }
}

unsafe fn run(file: PathBuf) -> Result<(), String> {
    let settings = settings::load(&file)
        .map_err(|problem| format!("Could not read {}. {problem}", file.display()))?;
    unsafe {
        InitCommonControls();
        let instance = GetModuleHandleW(null());
        let class = wide("DockhavenLiteDock");
        let definition = WNDCLASSW {
            lpfnWndProc: Some(window_proc),
            hInstance: instance,
            hCursor: LoadCursorW(null_mut(), IDC_ARROW),
            hbrBackground: (COLOR_WINDOW + 1) as _,
            lpszClassName: class.as_ptr(),
            ..std::mem::zeroed()
        };
        if RegisterClassW(&definition) == 0 {
            return Err("Could not register the dock window.".into());
        }
        let window = CreateWindowExW(
            WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            class.as_ptr(),
            wide("Dockhaven Lite").as_ptr(),
            WS_POPUP | WS_BORDER | WS_CLIPCHILDREN,
            0,
            0,
            1,
            1,
            null_mut(),
            null_mut(),
            instance,
            null::<c_void>(),
        );
        if window.is_null() {
            return Err("Could not create the dock window.".into());
        }
        DOCK.set(window);
        let hook = SetWinEventHook(
            EVENT_OBJECT_DESTROY,
            EVENT_OBJECT_HIDE,
            null_mut(),
            Some(shell_event),
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS,
        );
        if hook.is_null() {
            DestroyWindow(window);
            return Err("Could not subscribe to Windows app events.".into());
        }
        let mut dock = Dock {
            file,
            settings,
            apps: Vec::new(),
            buttons: Vec::new(),
            collapsed: false,
        };
        dock.collapsed = dock.settings.auto_hide;
        dock.refresh(window, true);
        STATE.replace(Some(dock));
        ShowWindow(window, SW_SHOWNOACTIVATE);
        let mut message: MSG = std::mem::zeroed();
        loop {
            let result = GetMessageW(&mut message, null_mut(), 0, 0);
            if result <= 0 {
                break;
            }
            if IsDialogMessageW(window, &message) == 0 {
                TranslateMessage(&message);
                DispatchMessageW(&message);
            }
        }
        UnhookWinEvent(hook);
        Ok(())
    }
}
