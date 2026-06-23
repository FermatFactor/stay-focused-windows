# Stay Focused Windows

Stay Focused Windows is a small desktop focus blocker for Windows, inspired by the Android app Stay Focused.

The idea is simple: when you are trying to study, work, revise for exams, or avoid falling into a scroll loop, the app puts friction between you and the thing you are trying not to open. It is not trying to be a productivity dashboard with a hundred charts. The first goal is more direct than that: block distracting apps, make the interruption visible, and give strict timers enough weight that you think twice before breaking your own plan.

This is still an early prototype, but it already has the basic shape of the app:

- blocked Windows apps
- quick focus blocks
- strict timer sessions
- a full-screen block screen
- custom motivational text
- optional website blocking through the Windows hosts file

## Why This Exists

There are plenty of website blockers and focus timers for Windows, but many of them are either too soft, too easy to pause, locked behind subscriptions, or focused only on browsers. The Android version of Stay Focused is useful because it feels harder to dodge. Strict mode, timers, and the block screen create a moment where your automatic habit gets interrupted.

This project is an attempt to bring that feeling to Windows.

Windows is not Android, though, and that matters. Android can give an app device-admin permissions. A normal Windows desktop app cannot make itself impossible to uninstall or impossible to kill from Task Manager. So the honest goal is not "perfect enforcement" yet. The goal is to build the strongest practical version step by step, while being clear about what can and cannot be enforced today.

## Current Features

### App Blocking

You can add Windows programs by their process name, for example:

```text
chrome.exe
msedge.exe
discord.exe
steam.exe
telegram.exe
```

When one of those apps becomes the active foreground window, Stay Focused Windows shows a full-screen block screen over it.

This is useful for apps where the distraction is the whole app, such as games, chat apps, entertainment apps, or browsers during a strict session.

### Quick Block

Quick Block starts a short focus session immediately. The current prototype includes a 30-minute quick block button.

Use this when you do not want to configure anything deeply and just need to get through the next study sprint, coding session, lecture, assignment, or reading block.

### Strict Timer

Strict mode starts a timer and refuses to stop the session from inside the app until the timer ends.

The prototype currently supports:

- 1 day strict mode
- 30 days strict mode
- custom strict timer in days

This is meant for exam periods, project deadlines, detox periods, or any stretch where you already know you do not want an easy escape button.

### Custom Block Screen Text

The app lets you write your own message for the block screen.

This matters more than it sounds. A generic "This app is blocked" message becomes background noise. A personal message can snap you back into the reason you started the session in the first place.

Examples:

```text
You said you wanted this exam more than this scroll.
```

```text
Close this and open your notes.
```

```text
You have already made the decision. Do not renegotiate it now.
```

The default prototype text is intentionally blunt, because sometimes blunt works.

### Website Blocking

The app can block websites by writing entries to the Windows hosts file.

For example, to block Instagram, add:

```text
instagram.com
www.instagram.com
```

Then run the app as Administrator and click `Apply hosts`.

This redirects those domains to `127.0.0.1`, which means the browser will fail to open them.

To remove the website block, run the app as Administrator again and click `Clear hosts`.

## How To Run

Open PowerShell inside the project folder and run:

```powershell
.\run.ps1
```

If PowerShell blocks script execution on your machine, run:

```powershell
powershell -ExecutionPolicy Bypass -File .\run.ps1
```

If you want website blocking through the hosts file, run PowerShell as Administrator before starting the app.

## Files In This Project

```text
run.ps1
```

Small launcher script. This is the easiest way to start the app right now.

```text
StayFocusedWindows.ps1
```

The current runnable Windows app. It uses PowerShell with Windows Forms, so it can run without installing the .NET SDK.

```text
Program.cs
StayFocusedWindows.csproj
```

The C# WinForms version. This is the better long-term direction for packaging and maintainability, but it needs the .NET SDK to build.

```text
stay_focused_windows.py
```

An earlier Python prototype kept for reference. The PowerShell version is the current recommended version.

## Settings Location

The app stores its settings here:

```text
%APPDATA%\StayFocusedWindows\config.json
```

This file stores blocked apps, blocked websites, strict timer state, quick block state, and the custom block screen quote.

## Daily Use Cases

### Studying For Exams

Before a study block, add the apps you usually waste time in. For many people this is the browser, Discord, Steam, Telegram, WhatsApp Desktop, or anything entertainment-related.

Then start a quick block for a short session, or strict mode if you are entering an exam period and want the rules to stay in place for days.

This works best when you decide the block before the craving starts. If you wait until you are already scrolling, you are negotiating with the worst version of your attention.

### Social Media Detox

Add social websites like Instagram, X/Twitter, Reddit, or YouTube to the blocked sites list.

For some services you may need more than one domain. For example:

```text
instagram.com
www.instagram.com
```

YouTube may need:

```text
youtube.com
www.youtube.com
m.youtube.com
```

Then apply the hosts block as Administrator.

This is good for "I do not want this website to open at all" use cases. It is not yet good for "allow exactly 30 minutes per day, then block" because that requires live browser activity tracking.

### Work Sessions

If you use your browser for work, blocking the whole browser may be too aggressive. In that case, keep the browser unblocked and use website blocking instead.

For example, you can allow Chrome for documentation, email, or college portals, while blocking Instagram or YouTube through hosts entries.

This is not perfect yet because the current app blocks domains, not specific paths. Blocking `youtube.com` blocks all of YouTube, not only Shorts.

### Late Night Shutdown

You can use strict mode as a hard stop at night. Add the apps or sites that usually keep you awake, then start a strict timer before the danger zone begins.

This is not a sleep tracker or bedtime routine app. It is just a wall. Sometimes a wall is enough.

### Gaming Control

Add game launchers or game executables:

```text
steam.exe
epicgameslauncher.exe
riotclientservices.exe
```

For individual games, you may need to add the actual game process name. You can find it in Task Manager while the game is running.

## Website Time Limits: What Is Missing Today

The current prototype can block a website, but it does not yet count how long you have spent on a site during the day.

For a feature like "allow Instagram for 30 minutes daily, then block it", the app needs to know when Instagram is actually active. That is more complicated than it sounds on Windows.

A rough version could watch the active browser window title, but that is unreliable. Browser titles do not always include the full URL, and different browsers behave differently.

A better version needs a browser extension.

The likely future design is:

- a Chrome/Edge extension reads the active tab domain
- the extension reports the active domain to the Windows app
- the Windows app counts active seconds per domain per day
- once the daily limit is reached, the Windows app applies a block
- the usage count resets each day

Private windows are important here. If the extension is not allowed in incognito/private mode, private browsing can become a loophole. A serious version should either require the extension to be enabled in private windows or block private browsing paths where possible.

## Known Setbacks And Limitations

### Windows Does Not Have Android-Style Device Admin

This is the biggest limitation.

On Android, an app with device-admin permissions can make itself hard to uninstall or disable. On Windows, a normal desktop app does not get that kind of control. A user with enough access can still:

- close the app
- kill it from Task Manager
- delete the project folder
- edit the settings file
- remove hosts-file entries

So this prototype is a friction tool, not a tamper-proof parental-control system.

### Hosts Blocking Is Domain-Based

The hosts file blocks domains, not individual pages.

That means this works:

```text
instagram.com
```

But this does not work as a precise hosts-file rule:

```text
youtube.com/shorts
```

Windows hosts entries do not understand URL paths. They only understand hostnames.

### Some Sites Use Many Domains

Large platforms often use multiple domains for login, media, embeds, APIs, and CDNs. Blocking only one domain may not fully block every part of the service.

This can be improved over time by adding presets for common sites.

### DNS-over-HTTPS Can Bypass Hosts In Some Cases

Some browsers and network setups use DNS-over-HTTPS. Hosts-file blocking usually still works for normal browsing, but advanced DNS settings can create weird edge cases.

If a site is not blocking as expected, browser DNS settings are one of the first things to check.

### The App Is Not Yet A Background Service

Right now the app runs as a normal desktop app. If it is not open, it is not monitoring foreground apps.

A stronger future version should include:

- startup launch
- background service
- watchdog relaunch
- tray icon
- admin-protected settings

### Strict Mode Is Strict Inside The App, Not Against The Whole Operating System

Strict mode currently means the app will not let you stop the session through its own UI until the timer ends.

It does not yet mean the app is impossible to kill externally.

That distinction matters. The current strict mode is useful for honest self-control. It is not yet hardened against deliberate bypassing.

## Future Roadmap

### Browser Extension For Accurate Site Tracking

This is the most important next step for daily site limits.

The extension would track the active tab domain and tell the Windows app what is being used. That would allow features like:

- 30 minutes of Instagram per day
- 15 minutes of Reddit per hour
- block YouTube Shorts but allow educational YouTube later if path-level control is possible through the extension
- daily usage counters
- per-site analytics

### Daily Allowances

Future versions should support rules like:

```text
Instagram: 30 minutes per day
YouTube: 45 minutes per day
Reddit: 10 launches per day
```

Once the allowance is used, the app should block the site or app until the next day.

### Schedules

Useful schedule examples:

```text
Block social media from 9 AM to 6 PM
Block games on weekdays
Allow entertainment only after 8 PM
Block everything except study apps during exam month
```

### Stronger Windows Enforcement

The project can become harder to bypass by adding:

- a Windows background service
- Task Scheduler startup
- automatic relaunch if closed
- optional admin mode
- settings lock during strict sessions
- tamper warnings

It still would not be magic, but it would become much more serious.

### Better UI

The current UI is intentionally simple. A future version should have:

- a cleaner dashboard
- app icons
- site presets
- daily usage cards
- strict mode confirmation screens
- block screen themes
- tray controls

### Packaging

The long-term app should ship as a normal Windows installer or portable `.exe`.

The C# WinForms version in this repo is the path toward that. The current PowerShell version exists because it runs immediately without requiring the .NET SDK.

## Practical Advice

This kind of app works best when you use it before you need it.

Set the rules while you still feel clear. Do not wait until you are tired, bored, anxious, or already half an hour into scrolling. The point is to make the better decision once, then let the app defend that decision later.

Also, do not try to block your entire computer on day one. Start with the apps and sites that cost you the most time. A small rule you actually keep is better than a dramatic setup you disable after two hours.

## Current Status

This is an early prototype, but it is already usable for basic blocking.

The next major milestone is accurate website usage tracking with a browser extension, because that unlocks the feature most people actually want: limited daily access instead of all-or-nothing blocking.
