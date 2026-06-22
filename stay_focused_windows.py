import ctypes
import json
import os
import subprocess
import sys
import time
import tkinter as tk
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from tkinter import messagebox, simpledialog, ttk


APP_NAME = "Stay Focused Windows"
APP_DIR = Path(os.getenv("APPDATA", Path.home())) / "StayFocusedWindows"
CONFIG_PATH = APP_DIR / "config.json"
HOSTS_PATH = Path(os.environ.get("SystemRoot", r"C:\Windows")) / "System32" / "drivers" / "etc" / "hosts"
HOSTS_BEGIN = "# STAY_FOCUSED_WINDOWS_BEGIN"
HOSTS_END = "# STAY_FOCUSED_WINDOWS_END"

PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
MAX_PATH = 32767


def now_ts() -> int:
    return int(time.time())


def format_remaining(seconds: int) -> str:
    seconds = max(0, seconds)
    days, seconds = divmod(seconds, 86400)
    hours, seconds = divmod(seconds, 3600)
    minutes, seconds = divmod(seconds, 60)
    if days:
        return f"{days}d {hours}h {minutes}m"
    if hours:
        return f"{hours}h {minutes}m"
    return f"{minutes}m {seconds}s"


def normalize_process_name(value: str) -> str:
    value = value.strip().lower()
    if value and not value.endswith(".exe"):
        value += ".exe"
    return value


def is_admin() -> bool:
    try:
        return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception:
        return False


def active_process_name() -> str:
    hwnd = ctypes.windll.user32.GetForegroundWindow()
    if not hwnd:
        return ""

    pid = ctypes.c_ulong()
    ctypes.windll.user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    if not pid.value:
        return ""

    kernel32 = ctypes.windll.kernel32
    handle = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid.value)
    if not handle:
        return ""

    try:
        buffer = ctypes.create_unicode_buffer(MAX_PATH)
        size = ctypes.c_ulong(MAX_PATH)
        ok = kernel32.QueryFullProcessImageNameW(handle, 0, buffer, ctypes.byref(size))
        if not ok:
            return ""
        return Path(buffer.value).name.lower()
    finally:
        kernel32.CloseHandle(handle)


@dataclass
class Config:
    blocked_apps: list[str] = field(default_factory=lambda: ["chrome.exe", "msedge.exe"])
    blocked_sites: list[str] = field(default_factory=lambda: ["instagram.com", "www.instagram.com"])
    quote: str = "you've developed nothing"
    mode: str = "normal"
    strict_until: int = 0
    quick_block_until: int = 0
    overlay_close_allowed: bool = True
    hosts_enabled: bool = False

    @classmethod
    def load(cls) -> "Config":
        APP_DIR.mkdir(parents=True, exist_ok=True)
        if not CONFIG_PATH.exists():
            config = cls()
            config.save()
            return config
        with CONFIG_PATH.open("r", encoding="utf-8") as handle:
            data = json.load(handle)
        config = cls()
        for key in config.__dataclass_fields__:
            if key in data:
                setattr(config, key, data[key])
        config.blocked_apps = [normalize_process_name(item) for item in config.blocked_apps if item.strip()]
        config.blocked_sites = [item.strip().lower() for item in config.blocked_sites if item.strip()]
        if config.strict_until <= now_ts():
            config.mode = "normal"
            config.strict_until = 0
        if config.quick_block_until <= now_ts():
            config.quick_block_until = 0
        return config

    def save(self) -> None:
        APP_DIR.mkdir(parents=True, exist_ok=True)
        with CONFIG_PATH.open("w", encoding="utf-8") as handle:
            json.dump(self.__dict__, handle, indent=2)

    @property
    def strict_active(self) -> bool:
        return self.mode == "strict" and self.strict_until > now_ts()

    @property
    def blocking_active(self) -> bool:
        return self.strict_active or self.quick_block_until > now_ts()

    @property
    def remaining_seconds(self) -> int:
        return max(self.strict_until, self.quick_block_until) - now_ts()


class HostsBlocker:
    @staticmethod
    def render_block(sites: list[str]) -> str:
        lines = [HOSTS_BEGIN]
        for site in sites:
            clean = site.strip().lower()
            if clean:
                lines.append(f"127.0.0.1 {clean}")
        lines.append(HOSTS_END)
        return "\n".join(lines)

    @classmethod
    def apply(cls, sites: list[str]) -> None:
        existing = HOSTS_PATH.read_text(encoding="utf-8", errors="ignore") if HOSTS_PATH.exists() else ""
        cleaned = cls.remove_from_text(existing).rstrip()
        block = cls.render_block(sites)
        HOSTS_PATH.write_text(f"{cleaned}\n\n{block}\n", encoding="utf-8")

    @classmethod
    def remove(cls) -> None:
        existing = HOSTS_PATH.read_text(encoding="utf-8", errors="ignore")
        HOSTS_PATH.write_text(cls.remove_from_text(existing).rstrip() + "\n", encoding="utf-8")

    @staticmethod
    def remove_from_text(text: str) -> str:
        start = text.find(HOSTS_BEGIN)
        end = text.find(HOSTS_END)
        if start == -1 or end == -1:
            return text
        end += len(HOSTS_END)
        return text[:start] + text[end:]


class BlockOverlay:
    def __init__(self, app: "StayFocusedApp") -> None:
        self.app = app
        self.window: tk.Toplevel | None = None
        self.reason_var = tk.StringVar()
        self.timer_var = tk.StringVar()

    def show(self, process_name: str) -> None:
        if self.window and self.window.winfo_exists():
            self.reason_var.set(self.reason_text(process_name))
            self.refresh_timer()
            self.window.lift()
            return

        self.window = tk.Toplevel(self.app.root)
        self.window.title(APP_NAME)
        self.window.attributes("-fullscreen", True)
        self.window.attributes("-topmost", True)
        self.window.configure(bg="#304177")
        self.window.protocol("WM_DELETE_WINDOW", self.try_close)
        self.window.bind("<Escape>", lambda _event: self.try_close())

        shell = tk.Frame(self.window, bg="#304177")
        shell.pack(fill="both", expand=True)

        top = tk.Frame(shell, bg="#304177")
        top.pack(fill="x", padx=52, pady=(54, 20))

        logo = tk.Label(
            top,
            text="SF",
            fg="white",
            bg="#2563eb",
            font=("Segoe UI", 24, "bold"),
            width=4,
            height=2,
        )
        logo.pack(side="left")

        close = tk.Button(
            top,
            text="X",
            command=self.try_close,
            fg="white",
            bg="#17204f",
            activebackground="#11183d",
            activeforeground="white",
            borderwidth=0,
            font=("Segoe UI", 24),
            width=4,
            height=2,
        )
        close.pack(side="right")

        quote = tk.Label(
            shell,
            text=self.app.config.quote,
            fg="#f8fafc",
            bg="#304177",
            justify="left",
            wraplength=900,
            font=("Segoe UI", 42, "bold"),
        )
        quote.pack(anchor="w", padx=52, pady=(70, 0))

        spacer = tk.Frame(shell, bg="#304177")
        spacer.pack(fill="both", expand=True)

        separator = tk.Frame(shell, bg="#79a6b7", height=4)
        separator.pack(fill="x", padx=52, pady=(0, 40))

        bottom = tk.Frame(shell, bg="#304177")
        bottom.pack(fill="x", padx=52, pady=(0, 58))

        app_icon = tk.Label(
            bottom,
            text="!",
            fg="white",
            bg="#7aa8b5",
            font=("Segoe UI", 26, "bold"),
            width=3,
            height=2,
        )
        app_icon.pack(side="left", padx=(0, 24))

        text_box = tk.Frame(bottom, bg="#304177")
        text_box.pack(side="left", fill="x", expand=True)

        self.reason_var.set(self.reason_text(process_name))
        tk.Label(
            text_box,
            textvariable=self.reason_var,
            fg="#f8fafc",
            bg="#304177",
            justify="left",
            wraplength=1000,
            font=("Segoe UI", 24, "bold"),
        ).pack(anchor="w")

        tk.Label(
            text_box,
            textvariable=self.timer_var,
            fg="#dbeafe",
            bg="#304177",
            justify="left",
            font=("Segoe UI", 18),
        ).pack(anchor="w", pady=(8, 0))

        self.refresh_timer()

    def reason_text(self, process_name: str) -> str:
        name = process_name or "This app"
        return f"{name} is blocked because your focus session is active."

    def refresh_timer(self) -> None:
        if not self.window or not self.window.winfo_exists():
            return
        if self.app.config.blocking_active:
            self.timer_var.set(f"Time remaining: {format_remaining(self.app.config.remaining_seconds)}")
        else:
            self.timer_var.set("Close the blocked app to continue.")
        self.window.after(1000, self.refresh_timer)

    def hide(self) -> None:
        if self.window and self.window.winfo_exists():
            self.window.destroy()
        self.window = None

    def try_close(self) -> None:
        if self.app.config.strict_active:
            messagebox.showwarning(APP_NAME, "Strict mode is active. The block screen cannot be closed yet.")
            return
        self.hide()


class StayFocusedApp:
    def __init__(self) -> None:
        self.config = Config.load()
        self.root = tk.Tk()
        self.root.title(APP_NAME)
        self.root.geometry("920x680")
        self.root.minsize(760, 560)
        self.root.configure(bg="#111827")
        self.overlay = BlockOverlay(self)
        self.status_var = tk.StringVar()
        self.mode_var = tk.StringVar()
        self.apps_var = tk.StringVar()
        self.sites_var = tk.StringVar()
        self.quote_var = tk.StringVar(value=self.config.quote)
        self.monitor_enabled = True

        self.build_ui()
        self.refresh_ui()
        self.monitor()

    def build_ui(self) -> None:
        style = ttk.Style()
        style.theme_use("clam")
        style.configure("TFrame", background="#111827")
        style.configure("Card.TFrame", background="#1f2937")
        style.configure("TLabel", background="#111827", foreground="#f9fafb", font=("Segoe UI", 11))
        style.configure("Muted.TLabel", background="#111827", foreground="#9ca3af", font=("Segoe UI", 10))
        style.configure("Card.TLabel", background="#1f2937", foreground="#f9fafb", font=("Segoe UI", 11))
        style.configure("Title.TLabel", background="#111827", foreground="#f9fafb", font=("Segoe UI", 24, "bold"))
        style.configure("Accent.TButton", font=("Segoe UI", 11, "bold"))

        header = ttk.Frame(self.root, padding=(26, 24, 26, 12))
        header.pack(fill="x")
        ttk.Label(header, text=APP_NAME, style="Title.TLabel").pack(anchor="w")
        ttk.Label(
            header,
            text="A Windows focus blocker inspired by strict phone blockers. It can enforce friction, but Windows cannot make a user-space app truly undeletable.",
            style="Muted.TLabel",
        ).pack(anchor="w", pady=(4, 0))

        main = ttk.Frame(self.root, padding=(26, 10, 26, 26))
        main.pack(fill="both", expand=True)
        main.columnconfigure(0, weight=2)
        main.columnconfigure(1, weight=1)
        main.rowconfigure(0, weight=1)

        left = ttk.Frame(main, style="Card.TFrame", padding=20)
        left.grid(row=0, column=0, sticky="nsew", padx=(0, 14))
        right = ttk.Frame(main, style="Card.TFrame", padding=20)
        right.grid(row=0, column=1, sticky="nsew")

        ttk.Label(left, text="Dashboard", style="Card.TLabel", font=("Segoe UI", 18, "bold")).pack(anchor="w")
        ttk.Label(left, textvariable=self.mode_var, style="Card.TLabel").pack(anchor="w", pady=(8, 18))

        controls = ttk.Frame(left, style="Card.TFrame")
        controls.pack(fill="x", pady=(0, 18))
        ttk.Button(controls, text="Quick Block 30 min", command=lambda: self.start_quick_block(30), style="Accent.TButton").pack(side="left", padx=(0, 10))
        ttk.Button(controls, text="Strict 1 day", command=lambda: self.start_strict_days(1)).pack(side="left", padx=(0, 10))
        ttk.Button(controls, text="Strict 30 days", command=lambda: self.start_strict_days(30)).pack(side="left")

        ttk.Label(left, text="Blocked apps (.exe names)", style="Card.TLabel", font=("Segoe UI", 13, "bold")).pack(anchor="w")
        apps_frame = ttk.Frame(left, style="Card.TFrame")
        apps_frame.pack(fill="both", expand=True, pady=(8, 16))
        self.apps_list = tk.Listbox(apps_frame, height=8, bg="#111827", fg="#f9fafb", selectbackground="#2563eb", borderwidth=0, highlightthickness=0, font=("Segoe UI", 11))
        self.apps_list.pack(side="left", fill="both", expand=True)
        apps_buttons = ttk.Frame(apps_frame, style="Card.TFrame")
        apps_buttons.pack(side="left", fill="y", padx=(10, 0))
        ttk.Button(apps_buttons, text="Add", command=self.add_app).pack(fill="x", pady=(0, 8))
        ttk.Button(apps_buttons, text="Remove", command=self.remove_app).pack(fill="x")

        ttk.Label(left, text="Blocked websites", style="Card.TLabel", font=("Segoe UI", 13, "bold")).pack(anchor="w")
        sites_frame = ttk.Frame(left, style="Card.TFrame")
        sites_frame.pack(fill="both", expand=True, pady=(8, 0))
        self.sites_list = tk.Listbox(sites_frame, height=7, bg="#111827", fg="#f9fafb", selectbackground="#2563eb", borderwidth=0, highlightthickness=0, font=("Segoe UI", 11))
        self.sites_list.pack(side="left", fill="both", expand=True)
        sites_buttons = ttk.Frame(sites_frame, style="Card.TFrame")
        sites_buttons.pack(side="left", fill="y", padx=(10, 0))
        ttk.Button(sites_buttons, text="Add", command=self.add_site).pack(fill="x", pady=(0, 8))
        ttk.Button(sites_buttons, text="Remove", command=self.remove_site).pack(fill="x", pady=(0, 8))
        ttk.Button(sites_buttons, text="Apply hosts", command=self.apply_hosts).pack(fill="x", pady=(0, 8))
        ttk.Button(sites_buttons, text="Clear hosts", command=self.clear_hosts).pack(fill="x")

        ttk.Label(right, text="Block screen text", style="Card.TLabel", font=("Segoe UI", 15, "bold")).pack(anchor="w")
        quote_entry = tk.Text(right, height=5, wrap="word", bg="#111827", fg="#f9fafb", insertbackground="#f9fafb", borderwidth=0, font=("Segoe UI", 12))
        quote_entry.insert("1.0", self.config.quote)
        quote_entry.pack(fill="x", pady=(10, 10))
        ttk.Button(right, text="Save Quote", command=lambda: self.save_quote(quote_entry.get("1.0", "end").strip())).pack(anchor="w")

        ttk.Separator(right).pack(fill="x", pady=20)
        ttk.Label(right, text="Strict mode reality check", style="Card.TLabel", font=("Segoe UI", 15, "bold")).pack(anchor="w")
        ttk.Label(
            right,
            text="Windows does not expose Android-style device admin protection to ordinary desktop apps. This app can refuse to stop its own strict session and cover blocked apps, but Task Manager/admin users can still kill or remove it.",
            style="Card.TLabel",
            wraplength=300,
        ).pack(anchor="w", pady=(8, 14))
        ttk.Button(right, text="Start custom strict timer", command=self.custom_strict).pack(fill="x", pady=(0, 10))
        ttk.Button(right, text="Pause normal blocking", command=self.pause_normal).pack(fill="x", pady=(0, 10))
        ttk.Button(right, text="Resume normal blocking", command=self.resume_normal).pack(fill="x")

        ttk.Separator(right).pack(fill="x", pady=20)
        ttk.Label(right, textvariable=self.status_var, style="Card.TLabel", wraplength=300).pack(anchor="w")

    def refresh_ui(self) -> None:
        self.apps_list.delete(0, "end")
        for app in self.config.blocked_apps:
            self.apps_list.insert("end", app)
        self.sites_list.delete(0, "end")
        for site in self.config.blocked_sites:
            self.sites_list.insert("end", site)
        if self.config.strict_active:
            until = datetime.fromtimestamp(self.config.strict_until).strftime("%d %b %Y, %I:%M %p")
            self.mode_var.set(f"Strict mode active until {until} ({format_remaining(self.config.remaining_seconds)} left)")
        elif self.config.quick_block_until > now_ts():
            self.mode_var.set(f"Quick block active ({format_remaining(self.config.remaining_seconds)} left)")
        elif self.monitor_enabled:
            self.mode_var.set("Normal mode active")
        else:
            self.mode_var.set("Normal blocking paused")
        admin_text = "admin" if is_admin() else "not admin"
        self.status_var.set(f"Config: {CONFIG_PATH}\nHosts access: running as {admin_text}")
        self.root.after(1000, self.refresh_ui)

    def add_app(self) -> None:
        value = simpledialog.askstring(APP_NAME, "Enter process name, e.g. chrome.exe")
        if not value:
            return
        app = normalize_process_name(value)
        if app not in self.config.blocked_apps:
            self.config.blocked_apps.append(app)
            self.config.save()
            self.refresh_ui()

    def remove_app(self) -> None:
        selection = self.apps_list.curselection()
        if not selection:
            return
        del self.config.blocked_apps[selection[0]]
        self.config.save()
        self.refresh_ui()

    def add_site(self) -> None:
        value = simpledialog.askstring(APP_NAME, "Enter domain, e.g. instagram.com")
        if not value:
            return
        site = value.strip().lower()
        if site and site not in self.config.blocked_sites:
            self.config.blocked_sites.append(site)
            self.config.save()
            self.refresh_ui()

    def remove_site(self) -> None:
        selection = self.sites_list.curselection()
        if not selection:
            return
        del self.config.blocked_sites[selection[0]]
        self.config.save()
        self.refresh_ui()

    def save_quote(self, value: str) -> None:
        self.config.quote = value or "Stop. Go back to what matters."
        self.config.save()
        messagebox.showinfo(APP_NAME, "Block screen text saved.")

    def start_quick_block(self, minutes: int) -> None:
        self.config.quick_block_until = now_ts() + minutes * 60
        self.config.save()
        self.refresh_ui()

    def start_strict_days(self, days: int) -> None:
        if not messagebox.askyesno(APP_NAME, f"Start strict mode for {days} day(s)? You cannot stop it inside this app until the timer ends."):
            return
        self.config.mode = "strict"
        self.config.strict_until = now_ts() + days * 86400
        self.config.save()
        self.refresh_ui()

    def custom_strict(self) -> None:
        days = simpledialog.askinteger(APP_NAME, "Strict mode length in days", minvalue=1, maxvalue=365)
        if days:
            self.start_strict_days(days)

    def pause_normal(self) -> None:
        if self.config.strict_active:
            messagebox.showwarning(APP_NAME, "Strict mode is active. Normal blocking cannot be paused yet.")
            return
        self.monitor_enabled = False
        self.overlay.hide()

    def resume_normal(self) -> None:
        self.monitor_enabled = True

    def apply_hosts(self) -> None:
        if not is_admin():
            messagebox.showwarning(APP_NAME, "Run this app as administrator to edit the Windows hosts file.")
            return
        try:
            HostsBlocker.apply(self.config.blocked_sites)
        except OSError as exc:
            messagebox.showerror(APP_NAME, f"Could not update hosts file:\n{exc}")
            return
        self.config.hosts_enabled = True
        self.config.save()
        flush_dns()
        messagebox.showinfo(APP_NAME, "Website blocking applied to the hosts file.")

    def clear_hosts(self) -> None:
        if not is_admin():
            messagebox.showwarning(APP_NAME, "Run this app as administrator to edit the Windows hosts file.")
            return
        try:
            HostsBlocker.remove()
        except OSError as exc:
            messagebox.showerror(APP_NAME, f"Could not update hosts file:\n{exc}")
            return
        self.config.hosts_enabled = False
        self.config.save()
        flush_dns()
        messagebox.showinfo(APP_NAME, "Website blocking removed from the hosts file.")

    def monitor(self) -> None:
        self.config = Config.load()
        process_name = active_process_name()
        blocked = process_name in self.config.blocked_apps
        should_block = blocked and (self.monitor_enabled or self.config.strict_active or self.config.quick_block_until > now_ts())
        if should_block:
            self.overlay.show(process_name)
        elif self.overlay.window and self.overlay.window.winfo_exists() and not self.config.strict_active:
            self.overlay.hide()
        self.root.after(500, self.monitor)

    def run(self) -> None:
        self.root.mainloop()


def flush_dns() -> None:
    try:
        subprocess.run(["ipconfig", "/flushdns"], check=False, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except OSError:
        pass


def main() -> None:
    if sys.platform != "win32":
        print("Stay Focused Windows only supports Windows.")
        return
    app = StayFocusedApp()
    app.run()


if __name__ == "__main__":
    main()
