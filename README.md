# Stay Focused Windows

A small Windows focus blocker inspired by the Android Stay Focused app.

## What works in this first version

- Add blocked Windows apps by process name, such as `chrome.exe`, `msedge.exe`, `discord.exe`, or `steam.exe`.
- Start quick focus blocks or strict timer sessions.
- Show a full-screen always-on-top block screen with a custom motivational message.
- Optionally block websites through the Windows `hosts` file when the app is run as administrator.

## Important Windows limitation

Android can grant an app device-admin privileges. Normal Windows desktop apps do not get an equivalent "cannot disable or uninstall me" power. This app can make distraction annoying and visible, and strict mode refuses to stop from inside the app until the timer ends, but an admin user can still kill it from Task Manager or remove it.

For stronger enforcement later, the next steps are a background Windows service, startup registration, optional Task Scheduler relaunch, and admin-protected settings.

## Run

```powershell
.\run.ps1
```

Run PowerShell as administrator before launching if you want the `Apply hosts` website blocking button to work.

The runnable no-SDK app is `StayFocusedWindows.ps1`. A C# WinForms version is also included for the next packaging step, but it needs the .NET SDK to build.

## Notes

Browser website blocking through `hosts` works best with exact domains. For Instagram, keep both:

- `instagram.com`
- `www.instagram.com`

The app stores its settings in:

```text
%APPDATA%\StayFocusedWindows\config.json
```
