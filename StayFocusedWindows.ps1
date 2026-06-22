$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class WinApi {
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint processAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder text, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr handle);

    [DllImport("shell32.dll", SetLastError = true)]
    public static extern bool IsUserAnAdmin();
}
"@

$AppName = "Stay Focused Windows"
$AppDir = Join-Path $env:APPDATA "StayFocusedWindows"
$ConfigPath = Join-Path $AppDir "config.json"
$HostsPath = Join-Path $env:SystemRoot "System32\drivers\etc\hosts"
$HostsBegin = "# STAY_FOCUSED_WINDOWS_BEGIN"
$HostsEnd = "# STAY_FOCUSED_WINDOWS_END"
$Script:Config = $null
$Script:Overlay = $null
$Script:MonitorEnabled = $true
$Script:ForceClosingOverlay = $false

function Get-NowSeconds {
    return [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
}

function Format-Remaining([int64]$Seconds) {
    if ($Seconds -lt 0) { $Seconds = 0 }
    $span = [TimeSpan]::FromSeconds($Seconds)
    if ($span.TotalDays -ge 1) { return "{0}d {1}h {2}m" -f [int]$span.TotalDays, $span.Hours, $span.Minutes }
    if ($span.TotalHours -ge 1) { return "{0}h {1}m" -f [int]$span.TotalHours, $span.Minutes }
    return "{0}m {1}s" -f $span.Minutes, $span.Seconds
}

function Normalize-AppName([string]$Name) {
    $clean = $Name.Trim().ToLowerInvariant()
    if ($clean -and -not $clean.EndsWith(".exe")) { $clean += ".exe" }
    return $clean
}

function Save-Config {
    if (-not (Test-Path $AppDir)) { New-Item -ItemType Directory -Path $AppDir | Out-Null }
    $Script:Config | ConvertTo-Json -Depth 6 | Set-Content -Path $ConfigPath -Encoding UTF8
}

function Load-Config {
    if (-not (Test-Path $AppDir)) { New-Item -ItemType Directory -Path $AppDir | Out-Null }
    if (-not (Test-Path $ConfigPath)) {
        $Script:Config = [pscustomobject]@{
            blockedApps = @("chrome.exe", "msedge.exe")
            blockedSites = @("instagram.com", "www.instagram.com")
            quote = "you've developed nothing"
            mode = "normal"
            strictUntil = 0
            quickBlockUntil = 0
            hostsEnabled = $false
        }
        Save-Config
        return
    }

    $Script:Config = Get-Content -Path $ConfigPath -Raw | ConvertFrom-Json
    $Script:Config.blockedApps = @($Script:Config.blockedApps | ForEach-Object { Normalize-AppName $_ } | Where-Object { $_ } | Select-Object -Unique)
    $Script:Config.blockedSites = @($Script:Config.blockedSites | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ } | Select-Object -Unique)
    if ([int64]$Script:Config.strictUntil -le (Get-NowSeconds)) {
        $Script:Config.mode = "normal"
        $Script:Config.strictUntil = 0
    }
    if ([int64]$Script:Config.quickBlockUntil -le (Get-NowSeconds)) {
        $Script:Config.quickBlockUntil = 0
    }
}

function Test-StrictActive {
    return $Script:Config.mode -eq "strict" -and [int64]$Script:Config.strictUntil -gt (Get-NowSeconds)
}

function Test-BlockingActive {
    return (Test-StrictActive) -or [int64]$Script:Config.quickBlockUntil -gt (Get-NowSeconds)
}

function Get-RemainingSeconds {
    return ([Math]::Max([int64]$Script:Config.strictUntil, [int64]$Script:Config.quickBlockUntil) - (Get-NowSeconds))
}

function Get-ActiveProcessName {
    $hwnd = [WinApi]::GetForegroundWindow()
    if ($hwnd -eq [IntPtr]::Zero) { return "" }
    [uint32]$pid = 0
    [void][WinApi]::GetWindowThreadProcessId($hwnd, [ref]$pid)
    if ($pid -eq 0) { return "" }
    $handle = [WinApi]::OpenProcess(0x1000, $false, $pid)
    if ($handle -eq [IntPtr]::Zero) { return "" }
    try {
        $builder = New-Object System.Text.StringBuilder 32767
        [int]$size = $builder.Capacity
        if (-not [WinApi]::QueryFullProcessImageName($handle, 0, $builder, [ref]$size)) { return "" }
        return ([IO.Path]::GetFileName($builder.ToString())).ToLowerInvariant()
    }
    finally {
        [void][WinApi]::CloseHandle($handle)
    }
}

function Show-Prompt([string]$Title, [string]$Message) {
    $form = New-Object Windows.Forms.Form
    $form.Text = $Title
    $form.Size = New-Object Drawing.Size 430, 170
    $form.StartPosition = "CenterParent"
    $form.BackColor = [Drawing.Color]::FromArgb(17, 24, 39)
    $form.ForeColor = [Drawing.Color]::White
    $form.FormBorderStyle = "FixedDialog"
    $form.MaximizeBox = $false
    $form.MinimizeBox = $false

    $label = New-Object Windows.Forms.Label
    $label.Text = $Message
    $label.Dock = "Top"
    $label.Height = 44
    $label.Padding = New-Object Windows.Forms.Padding 12

    $input = New-Object Windows.Forms.TextBox
    $input.Dock = "Top"
    $input.Margin = New-Object Windows.Forms.Padding 12

    $buttons = New-Object Windows.Forms.FlowLayoutPanel
    $buttons.Dock = "Bottom"
    $buttons.Height = 48
    $buttons.FlowDirection = "RightToLeft"
    $ok = New-Object Windows.Forms.Button
    $ok.Text = "OK"
    $ok.DialogResult = "OK"
    $cancel = New-Object Windows.Forms.Button
    $cancel.Text = "Cancel"
    $cancel.DialogResult = "Cancel"
    $buttons.Controls.Add($ok)
    $buttons.Controls.Add($cancel)

    $form.Controls.Add($buttons)
    $form.Controls.Add($input)
    $form.Controls.Add($label)
    $form.AcceptButton = $ok
    $form.CancelButton = $cancel
    if ($form.ShowDialog() -eq "OK") { return $input.Text }
    return $null
}

function New-Button([string]$Text, [scriptblock]$OnClick) {
    $button = New-Object Windows.Forms.Button
    $button.Text = $Text
    $button.AutoSize = $true
    $button.BackColor = [Drawing.Color]::FromArgb(37, 99, 235)
    $button.ForeColor = [Drawing.Color]::White
    $button.FlatStyle = "Flat"
    $button.FlatAppearance.BorderSize = 0
    $button.Padding = New-Object Windows.Forms.Padding 10, 6, 10, 6
    $button.Margin = New-Object Windows.Forms.Padding 0, 0, 8, 8
    $button.Add_Click($OnClick)
    return $button
}

function Apply-HostsBlock {
    $existing = if (Test-Path $HostsPath) { Get-Content -Path $HostsPath -Raw } else { "" }
    $start = $existing.IndexOf($HostsBegin)
    $end = $existing.IndexOf($HostsEnd)
    if ($start -ge 0 -and $end -ge 0) {
        $end += $HostsEnd.Length
        $existing = $existing.Substring(0, $start) + $existing.Substring($end)
    }
    $lines = @($HostsBegin) + @($Script:Config.blockedSites | ForEach-Object { "127.0.0.1 $_" }) + @($HostsEnd)
    ($existing.TrimEnd() + [Environment]::NewLine + [Environment]::NewLine + ($lines -join [Environment]::NewLine) + [Environment]::NewLine) |
        Set-Content -Path $HostsPath -Encoding ASCII
    Start-Process -FilePath "ipconfig" -ArgumentList "/flushdns" -WindowStyle Hidden -Wait
}

function Clear-HostsBlock {
    if (-not (Test-Path $HostsPath)) { return }
    $existing = Get-Content -Path $HostsPath -Raw
    $start = $existing.IndexOf($HostsBegin)
    $end = $existing.IndexOf($HostsEnd)
    if ($start -ge 0 -and $end -ge 0) {
        $end += $HostsEnd.Length
        ($existing.Substring(0, $start) + $existing.Substring($end)).TrimEnd() + [Environment]::NewLine |
            Set-Content -Path $HostsPath -Encoding ASCII
    }
    Start-Process -FilePath "ipconfig" -ArgumentList "/flushdns" -WindowStyle Hidden -Wait
}

function Show-Overlay([string]$ProcessName) {
    if ($Script:Overlay -and -not $Script:Overlay.IsDisposed) {
        $Script:Overlay.Tag.reason.Text = "$ProcessName is blocked because your focus session is active."
        $Script:Overlay.Activate()
        return
    }

    $overlay = New-Object Windows.Forms.Form
    $overlay.Text = $AppName
    $overlay.FormBorderStyle = "None"
    $overlay.WindowState = "Maximized"
    $overlay.TopMost = $true
    $overlay.BackColor = [Drawing.Color]::FromArgb(48, 65, 119)
    $overlay.ForeColor = [Drawing.Color]::White
    $overlay.KeyPreview = $true

    $top = New-Object Windows.Forms.TableLayoutPanel
    $top.Dock = "Top"
    $top.Height = 150
    $top.Padding = New-Object Windows.Forms.Padding 52, 42, 52, 0
    $top.ColumnCount = 2
    $top.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "Percent", 100))
    $top.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "AutoSize"))

    $logo = New-Object Windows.Forms.Label
    $logo.Text = "SF"
    $logo.Size = New-Object Drawing.Size 100, 78
    $logo.TextAlign = "MiddleCenter"
    $logo.BackColor = [Drawing.Color]::FromArgb(37, 99, 235)
    $logo.Font = New-Object Drawing.Font "Segoe UI", 24, ([Drawing.FontStyle]::Bold)

    $close = New-Button "X" {
        if (Test-StrictActive) {
            [Windows.Forms.MessageBox]::Show("Strict mode is active. The block screen cannot be closed yet.", $AppName, "OK", "Warning") | Out-Null
        } else {
            $Script:Overlay.Close()
        }
    }
    $close.Size = New-Object Drawing.Size 92, 78
    $close.Font = New-Object Drawing.Font "Segoe UI", 22

    $top.Controls.Add($logo, 0, 0)
    $top.Controls.Add($close, 1, 0)
    $overlay.Controls.Add($top)

    $quote = New-Object Windows.Forms.Label
    $quote.Text = $Script:Config.quote
    $quote.Dock = "Top"
    $quote.Height = 280
    $quote.Padding = New-Object Windows.Forms.Padding 52, 70, 52, 0
    $quote.Font = New-Object Drawing.Font "Segoe UI", 42, ([Drawing.FontStyle]::Bold)
    $quote.ForeColor = [Drawing.Color]::FromArgb(248, 250, 252)
    $overlay.Controls.Add($quote)

    $bottom = New-Object Windows.Forms.TableLayoutPanel
    $bottom.Dock = "Bottom"
    $bottom.Height = 190
    $bottom.Padding = New-Object Windows.Forms.Padding 52, 26, 52, 48
    $bottom.ColumnCount = 2
    $bottom.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "AutoSize"))
    $bottom.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "Percent", 100))

    $bang = New-Object Windows.Forms.Label
    $bang.Text = "!"
    $bang.Size = New-Object Drawing.Size 96, 86
    $bang.TextAlign = "MiddleCenter"
    $bang.BackColor = [Drawing.Color]::FromArgb(122, 168, 181)
    $bang.Font = New-Object Drawing.Font "Segoe UI", 26, ([Drawing.FontStyle]::Bold)
    $bang.Margin = New-Object Windows.Forms.Padding 0, 12, 26, 0

    $textPanel = New-Object Windows.Forms.FlowLayoutPanel
    $textPanel.Dock = "Fill"
    $textPanel.FlowDirection = "TopDown"
    $textPanel.WrapContents = $false
    $textPanel.BackColor = $overlay.BackColor

    $reason = New-Object Windows.Forms.Label
    $reason.Text = "$ProcessName is blocked because your focus session is active."
    $reason.AutoSize = $true
    $reason.MaximumSize = New-Object Drawing.Size 1100, 0
    $reason.Font = New-Object Drawing.Font "Segoe UI", 24, ([Drawing.FontStyle]::Bold)
    $reason.ForeColor = [Drawing.Color]::FromArgb(248, 250, 252)

    $timerLabel = New-Object Windows.Forms.Label
    $timerLabel.AutoSize = $true
    $timerLabel.Font = New-Object Drawing.Font "Segoe UI", 18
    $timerLabel.ForeColor = [Drawing.Color]::FromArgb(219, 234, 254)

    $textPanel.Controls.Add($reason)
    $textPanel.Controls.Add($timerLabel)
    $bottom.Controls.Add($bang, 0, 0)
    $bottom.Controls.Add($textPanel, 1, 0)
    $overlay.Controls.Add($bottom)

    $refresh = New-Object Windows.Forms.Timer
    $refresh.Interval = 1000
    $refresh.Add_Tick({
        Load-Config
        if (Test-BlockingActive) {
            $timerLabel.Text = "Time remaining: " + (Format-Remaining (Get-RemainingSeconds))
        } else {
            $timerLabel.Text = "Close the blocked app to continue."
        }
    })
    $refresh.Start()
    if (Test-BlockingActive) {
        $timerLabel.Text = "Time remaining: " + (Format-Remaining (Get-RemainingSeconds))
    } else {
        $timerLabel.Text = "Close the blocked app to continue."
    }

    $overlay.Tag = [pscustomobject]@{ reason = $reason; timer = $timerLabel; refresh = $refresh }
    $overlay.Add_FormClosing({
        if ((Test-StrictActive) -and -not $Script:ForceClosingOverlay) {
            $_.Cancel = $true
            [Windows.Forms.MessageBox]::Show("Strict mode is active. The block screen cannot be closed yet.", $AppName, "OK", "Warning") | Out-Null
        }
    })
    $overlay.Add_KeyDown({
        if ($_.KeyCode -eq "Escape" -and -not (Test-StrictActive)) { $Script:Overlay.Close() }
    })

    $Script:Overlay = $overlay
    $overlay.Show()
}

Load-Config

$form = New-Object Windows.Forms.Form
$form.Text = $AppName
$form.Size = New-Object Drawing.Size 1020, 720
$form.MinimumSize = New-Object Drawing.Size 860, 620
$form.StartPosition = "CenterScreen"
$form.BackColor = [Drawing.Color]::FromArgb(17, 24, 39)
$form.ForeColor = [Drawing.Color]::White
$form.Font = New-Object Drawing.Font "Segoe UI", 10

$shell = New-Object Windows.Forms.TableLayoutPanel
$shell.Dock = "Fill"
$shell.Padding = New-Object Windows.Forms.Padding 24
$shell.RowCount = 2
$shell.ColumnCount = 1
$shell.RowStyles.Add((New-Object Windows.Forms.RowStyle "AutoSize"))
$shell.RowStyles.Add((New-Object Windows.Forms.RowStyle "Percent", 100))
$form.Controls.Add($shell)

$title = New-Object Windows.Forms.Label
$title.Text = $AppName
$title.AutoSize = $true
$title.Font = New-Object Drawing.Font "Segoe UI", 24, ([Drawing.FontStyle]::Bold)
$shell.Controls.Add($title, 0, 0)

$body = New-Object Windows.Forms.TableLayoutPanel
$body.Dock = "Fill"
$body.Padding = New-Object Windows.Forms.Padding 0, 18, 0, 0
$body.ColumnCount = 2
$body.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "Percent", 64))
$body.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "Percent", 36))
$shell.Controls.Add($body, 0, 1)

$left = New-Object Windows.Forms.TableLayoutPanel
$left.Dock = "Fill"
$left.Padding = New-Object Windows.Forms.Padding 18
$left.BackColor = [Drawing.Color]::FromArgb(31, 41, 55)
$left.RowCount = 7
0..6 | ForEach-Object { $left.RowStyles.Add((New-Object Windows.Forms.RowStyle "AutoSize")) }
$left.RowStyles[4].SizeType = "Percent"; $left.RowStyles[4].Height = 50
$left.RowStyles[6].SizeType = "Percent"; $left.RowStyles[6].Height = 50
$body.Controls.Add($left, 0, 0)

$right = New-Object Windows.Forms.TableLayoutPanel
$right.Dock = "Fill"
$right.Padding = New-Object Windows.Forms.Padding 18
$right.Margin = New-Object Windows.Forms.Padding 14, 0, 0, 0
$right.BackColor = [Drawing.Color]::FromArgb(31, 41, 55)
$right.RowCount = 8
0..7 | ForEach-Object { $right.RowStyles.Add((New-Object Windows.Forms.RowStyle "AutoSize")) }
$body.Controls.Add($right, 1, 0)

function New-CardLabel([string]$Text, [int]$Size, [bool]$Bold = $false) {
    $label = New-Object Windows.Forms.Label
    $label.Text = $Text
    $label.AutoSize = $true
    $label.MaximumSize = New-Object Drawing.Size 540, 0
    $label.BackColor = [Drawing.Color]::FromArgb(31, 41, 55)
    $label.ForeColor = if ($Bold) { [Drawing.Color]::White } else { [Drawing.Color]::FromArgb(156, 163, 175) }
    $label.Font = New-Object Drawing.Font "Segoe UI", $Size, ($(if ($Bold) { [Drawing.FontStyle]::Bold } else { [Drawing.FontStyle]::Regular }))
    $label.Margin = New-Object Windows.Forms.Padding 0, 4, 0, 8
    return $label
}

$modeLabel = New-CardLabel "" 10
$left.Controls.Add((New-CardLabel "Dashboard" 18 $true), 0, 0)
$left.Controls.Add($modeLabel, 0, 1)

$actions = New-Object Windows.Forms.FlowLayoutPanel
$actions.AutoSize = $true
$actions.BackColor = $left.BackColor
$actions.Controls.Add((New-Button "Quick Block 30 min" { $Script:Config.quickBlockUntil = (Get-NowSeconds) + 1800; Save-Config }))
$actions.Controls.Add((New-Button "Strict 1 day" {
    if ([Windows.Forms.MessageBox]::Show("Start strict mode for 1 day? You cannot stop it inside this app until the timer ends.", $AppName, "YesNo", "Warning") -eq "Yes") {
        $Script:Config.mode = "strict"; $Script:Config.strictUntil = (Get-NowSeconds) + 86400; Save-Config
    }
}))
$actions.Controls.Add((New-Button "Strict 30 days" {
    if ([Windows.Forms.MessageBox]::Show("Start strict mode for 30 days? You cannot stop it inside this app until the timer ends.", $AppName, "YesNo", "Warning") -eq "Yes") {
        $Script:Config.mode = "strict"; $Script:Config.strictUntil = (Get-NowSeconds) + (30 * 86400); Save-Config
    }
}))
$left.Controls.Add($actions, 0, 2)

$appsList = New-Object Windows.Forms.ListBox
$appsList.Dock = "Fill"
$appsList.BackColor = [Drawing.Color]::FromArgb(17, 24, 39)
$appsList.ForeColor = [Drawing.Color]::White
$appsList.BorderStyle = "None"
$sitesList = New-Object Windows.Forms.ListBox
$sitesList.Dock = "Fill"
$sitesList.BackColor = [Drawing.Color]::FromArgb(17, 24, 39)
$sitesList.ForeColor = [Drawing.Color]::White
$sitesList.BorderStyle = "None"

function New-ListPanel($List, $Buttons) {
    $panel = New-Object Windows.Forms.TableLayoutPanel
    $panel.Dock = "Fill"
    $panel.BackColor = [Drawing.Color]::FromArgb(31, 41, 55)
    $panel.ColumnCount = 2
    $panel.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "Percent", 100))
    $panel.ColumnStyles.Add((New-Object Windows.Forms.ColumnStyle "AutoSize"))
    $panel.Controls.Add($List, 0, 0)
    $side = New-Object Windows.Forms.FlowLayoutPanel
    $side.AutoSize = $true
    $side.FlowDirection = "TopDown"
    $side.WrapContents = $false
    $side.BackColor = $panel.BackColor
    foreach ($button in $Buttons) { $side.Controls.Add($button) }
    $panel.Controls.Add($side, 1, 0)
    return $panel
}

$left.Controls.Add((New-CardLabel "Blocked apps (.exe names)" 13 $true), 0, 3)
$left.Controls.Add((New-ListPanel $appsList @(
    (New-Button "Add" { $v = Show-Prompt "Add blocked app" "Enter process name, e.g. chrome.exe"; if ($v) { $app = Normalize-AppName $v; if ($Script:Config.blockedApps -notcontains $app) { $Script:Config.blockedApps += $app; Save-Config } } }),
    (New-Button "Remove" { if ($appsList.SelectedItem) { $Script:Config.blockedApps = @($Script:Config.blockedApps | Where-Object { $_ -ne $appsList.SelectedItem }); Save-Config } })
)), 0, 4)

$left.Controls.Add((New-CardLabel "Blocked websites" 13 $true), 0, 5)
$left.Controls.Add((New-ListPanel $sitesList @(
    (New-Button "Add" { $v = Show-Prompt "Add blocked website" "Enter domain, e.g. instagram.com"; if ($v) { $site = $v.Trim().ToLowerInvariant(); if ($Script:Config.blockedSites -notcontains $site) { $Script:Config.blockedSites += $site; Save-Config } } }),
    (New-Button "Remove" { if ($sitesList.SelectedItem) { $Script:Config.blockedSites = @($Script:Config.blockedSites | Where-Object { $_ -ne $sitesList.SelectedItem }); Save-Config } }),
    (New-Button "Apply hosts" { if (-not [WinApi]::IsUserAnAdmin()) { [Windows.Forms.MessageBox]::Show("Run this app as administrator to edit the Windows hosts file.", $AppName, "OK", "Warning") | Out-Null } else { Apply-HostsBlock; [Windows.Forms.MessageBox]::Show("Website blocking applied.", $AppName) | Out-Null } }),
    (New-Button "Clear hosts" { if (-not [WinApi]::IsUserAnAdmin()) { [Windows.Forms.MessageBox]::Show("Run this app as administrator to edit the Windows hosts file.", $AppName, "OK", "Warning") | Out-Null } else { Clear-HostsBlock; [Windows.Forms.MessageBox]::Show("Website blocking removed.", $AppName) | Out-Null } })
)), 0, 6)

$quoteBox = New-Object Windows.Forms.TextBox
$quoteBox.Multiline = $true
$quoteBox.Height = 105
$quoteBox.Dock = "Top"
$quoteBox.BackColor = [Drawing.Color]::FromArgb(17, 24, 39)
$quoteBox.ForeColor = [Drawing.Color]::White
$quoteBox.Text = $Script:Config.quote
$right.Controls.Add((New-CardLabel "Block screen text" 15 $true), 0, 0)
$right.Controls.Add($quoteBox, 0, 1)
$right.Controls.Add((New-Button "Save Quote" { $Script:Config.quote = $(if ($quoteBox.Text.Trim()) { $quoteBox.Text.Trim() } else { "Stop. Go back to what matters." }); Save-Config; [Windows.Forms.MessageBox]::Show("Block screen text saved.", $AppName) | Out-Null }), 0, 2)
$right.Controls.Add((New-CardLabel "Strict mode reality check" 15 $true), 0, 3)
$right.Controls.Add((New-CardLabel "Windows does not expose Android-style device admin protection to ordinary desktop apps. This app can refuse to stop its own strict session and cover blocked apps, but Task Manager/admin users can still kill or remove it." 10 $false), 0, 4)

$strictButtons = New-Object Windows.Forms.FlowLayoutPanel
$strictButtons.AutoSize = $true
$strictButtons.FlowDirection = "TopDown"
$strictButtons.WrapContents = $false
$strictButtons.BackColor = $right.BackColor
$strictButtons.Controls.Add((New-Button "Start custom strict timer" {
    $v = Show-Prompt "Custom strict timer" "Strict mode length in days"
    [int]$days = 0
    if ([int]::TryParse($v, [ref]$days) -and $days -ge 1 -and $days -le 365) {
        if ([Windows.Forms.MessageBox]::Show("Start strict mode for $days day(s)?", $AppName, "YesNo", "Warning") -eq "Yes") {
            $Script:Config.mode = "strict"; $Script:Config.strictUntil = (Get-NowSeconds) + ($days * 86400); Save-Config
        }
    }
}))
$strictButtons.Controls.Add((New-Button "Pause normal blocking" {
    if (Test-StrictActive) {
        [Windows.Forms.MessageBox]::Show("Strict mode is active. Normal blocking cannot be paused yet.", $AppName, "OK", "Warning") | Out-Null
    } else {
        $Script:MonitorEnabled = $false
        if ($Script:Overlay) {
            $Script:ForceClosingOverlay = $true
            $Script:Overlay.Close()
            $Script:ForceClosingOverlay = $false
        }
    }
}))
$strictButtons.Controls.Add((New-Button "Resume normal blocking" { $Script:MonitorEnabled = $true }))
$right.Controls.Add($strictButtons, 0, 5)

$statusLabel = New-CardLabel "" 10
$right.Controls.Add($statusLabel, 0, 7)

$uiTimer = New-Object Windows.Forms.Timer
$uiTimer.Interval = 1000
$uiTimer.Add_Tick({
    Load-Config
    $appsList.Items.Clear(); @($Script:Config.blockedApps) | ForEach-Object { [void]$appsList.Items.Add($_) }
    $sitesList.Items.Clear(); @($Script:Config.blockedSites) | ForEach-Object { [void]$sitesList.Items.Add($_) }
    if (-not $quoteBox.Focused) { $quoteBox.Text = $Script:Config.quote }
    if (Test-StrictActive) {
        $until = [DateTimeOffset]::FromUnixTimeSeconds([int64]$Script:Config.strictUntil).LocalDateTime.ToString("dd MMM yyyy, h:mm tt")
        $modeLabel.Text = "Strict mode active until $until (" + (Format-Remaining (Get-RemainingSeconds)) + " left)"
    } elseif ([int64]$Script:Config.quickBlockUntil -gt (Get-NowSeconds)) {
        $modeLabel.Text = "Quick block active (" + (Format-Remaining (Get-RemainingSeconds)) + " left)"
    } else {
        $modeLabel.Text = if ($Script:MonitorEnabled) { "Normal mode active" } else { "Normal blocking paused" }
    }
    $statusLabel.Text = "Config: $ConfigPath`r`nHosts access: running as " + $(if ([WinApi]::IsUserAnAdmin()) { "admin" } else { "not admin" })
})
$uiTimer.Start()

$monitorTimer = New-Object Windows.Forms.Timer
$monitorTimer.Interval = 500
$monitorTimer.Add_Tick({
    Load-Config
    $processName = Get-ActiveProcessName
    $shouldBlock = $processName -and ($Script:Config.blockedApps -contains $processName) -and ($Script:MonitorEnabled -or (Test-BlockingActive))
    if ($shouldBlock) {
        Show-Overlay $processName
    } elseif ($Script:Overlay -and -not (Test-StrictActive)) {
        $Script:ForceClosingOverlay = $true
        $Script:Overlay.Close()
        $Script:ForceClosingOverlay = $false
        $Script:Overlay = $null
    } elseif ($Script:Overlay -and (Test-StrictActive) -and -not $shouldBlock) {
        $Script:ForceClosingOverlay = $true
        $Script:Overlay.Close()
        $Script:ForceClosingOverlay = $false
        $Script:Overlay = $null
    }
})
$monitorTimer.Start()
$uiTimer.Start()
$uiTimer_Tick = $null

[Windows.Forms.Application]::EnableVisualStyles()
[Windows.Forms.Application]::Run($form)
