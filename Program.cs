using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace StayFocusedWindows;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class FocusConfig
{
    public List<string> BlockedApps { get; set; } = ["chrome.exe", "msedge.exe"];
    public List<string> BlockedSites { get; set; } = ["instagram.com", "www.instagram.com"];
    public string Quote { get; set; } = "you've developed nothing";
    public string Mode { get; set; } = "normal";
    public long StrictUntil { get; set; }
    public long QuickBlockUntil { get; set; }
    public bool HostsEnabled { get; set; }

    public bool StrictActive => Mode == "strict" && StrictUntil > Clock.Now();
    public bool BlockingActive => StrictActive || QuickBlockUntil > Clock.Now();
    public long RemainingSeconds => Math.Max(StrictUntil, QuickBlockUntil) - Clock.Now();

    public static FocusConfig Load()
    {
        Storage.AppDir.Create();
        if (!Storage.ConfigPath.Exists)
        {
            var created = new FocusConfig();
            created.Save();
            return created;
        }

        var json = File.ReadAllText(Storage.ConfigPath.FullName);
        var config = JsonSerializer.Deserialize<FocusConfig>(json) ?? new FocusConfig();
        config.BlockedApps = config.BlockedApps.Select(NormalizeProcessName).Where(static item => item.Length > 0).Distinct().ToList();
        config.BlockedSites = config.BlockedSites.Select(static item => item.Trim().ToLowerInvariant()).Where(static item => item.Length > 0).Distinct().ToList();

        if (config.StrictUntil <= Clock.Now())
        {
            config.Mode = "normal";
            config.StrictUntil = 0;
        }

        if (config.QuickBlockUntil <= Clock.Now())
        {
            config.QuickBlockUntil = 0;
        }

        return config;
    }

    public void Save()
    {
        Storage.AppDir.Create();
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Storage.ConfigPath.FullName, json);
    }

    public static string NormalizeProcessName(string value)
    {
        var clean = value.Trim().ToLowerInvariant();
        if (clean.Length > 0 && !clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            clean += ".exe";
        }

        return clean;
    }
}

internal static class Storage
{
    public static DirectoryInfo AppDir { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "StayFocusedWindows"));

    public static FileInfo ConfigPath { get; } = new(Path.Combine(AppDir.FullName, "config.json"));
}

internal static class Clock
{
    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static string FormatRemaining(long seconds)
    {
        seconds = Math.Max(0, seconds);
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalDays >= 1)
        {
            return $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes}m";
        }

        if (span.TotalHours >= 1)
        {
            return $"{(int)span.TotalHours}h {span.Minutes}m";
        }

        return $"{span.Minutes}m {span.Seconds}s";
    }
}

internal sealed class MainForm : Form
{
    private readonly ListBox _apps = new();
    private readonly ListBox _sites = new();
    private readonly Label _mode = new();
    private readonly Label _status = new();
    private readonly TextBox _quote = new();
    private readonly System.Windows.Forms.Timer _monitorTimer = new();
    private readonly System.Windows.Forms.Timer _uiTimer = new();
    private BlockOverlay? _overlay;
    private FocusConfig _config = FocusConfig.Load();
    private bool _monitorEnabled = true;

    public MainForm()
    {
        Text = "Stay Focused Windows";
        MinimumSize = new Size(860, 620);
        Size = new Size(1020, 720);
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
        Font = new Font("Segoe UI", 10);

        BuildUi();
        RefreshUi();

        _monitorTimer.Interval = 500;
        _monitorTimer.Tick += (_, _) => MonitorActiveWindow();
        _monitorTimer.Start();

        _uiTimer.Interval = 1000;
        _uiTimer.Tick += (_, _) => RefreshUi();
        _uiTimer.Start();
    }

    private void BuildUi()
    {
        var shell = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Palette.Background,
            Padding = new Padding(24),
            RowCount = 2,
            ColumnCount = 1
        };
        shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(shell);

        var title = new Label
        {
            Text = "Stay Focused Windows",
            AutoSize = true,
            Font = new Font("Segoe UI", 24, FontStyle.Bold),
            ForeColor = Palette.Text,
            BackColor = Palette.Background
        };
        shell.Controls.Add(title, 0, 0);

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Palette.Background,
            Padding = new Padding(0, 18, 0, 0)
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        shell.Controls.Add(body, 0, 1);

        var left = Card();
        left.RowCount = 7;
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        body.Controls.Add(left, 0, 0);

        var right = Card();
        right.RowCount = 8;
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.Controls.Add(right, 1, 0);

        left.Controls.Add(CardLabel("Dashboard", 18, true), 0, 0);
        _mode.AutoSize = true;
        _mode.ForeColor = Palette.Muted;
        _mode.BackColor = Palette.Card;
        _mode.Margin = new Padding(0, 6, 0, 18);
        left.Controls.Add(_mode, 0, 1);

        var actions = new FlowLayoutPanel { AutoSize = true, BackColor = Palette.Card, Margin = new Padding(0, 0, 0, 18) };
        actions.Controls.Add(Button("Quick Block 30 min", (_, _) => StartQuickBlock(30)));
        actions.Controls.Add(Button("Strict 1 day", (_, _) => StartStrictDays(1)));
        actions.Controls.Add(Button("Strict 30 days", (_, _) => StartStrictDays(30)));
        left.Controls.Add(actions, 0, 2);

        left.Controls.Add(CardLabel("Blocked apps (.exe names)", 13, true), 0, 3);
        left.Controls.Add(ListWithButtons(_apps, ("Add", AddApp), ("Remove", RemoveApp)), 0, 4);

        left.Controls.Add(CardLabel("Blocked websites", 13, true), 0, 5);
        left.Controls.Add(ListWithButtons(_sites, ("Add", AddSite), ("Remove", RemoveSite), ("Apply hosts", ApplyHosts), ("Clear hosts", ClearHosts)), 0, 6);

        right.Controls.Add(CardLabel("Block screen text", 15, true), 0, 0);
        _quote.Multiline = true;
        _quote.Height = 105;
        _quote.Dock = DockStyle.Top;
        _quote.BackColor = Palette.Background;
        _quote.ForeColor = Palette.Text;
        _quote.BorderStyle = BorderStyle.FixedSingle;
        _quote.Margin = new Padding(0, 10, 0, 10);
        right.Controls.Add(_quote, 0, 1);
        right.Controls.Add(Button("Save Quote", (_, _) => SaveQuote()), 0, 2);

        right.Controls.Add(CardLabel("Strict mode reality check", 15, true), 0, 3);
        right.Controls.Add(CardLabel("Windows does not expose Android-style device admin protection to ordinary desktop apps. This app can refuse to stop its own strict session and cover blocked apps, but Task Manager/admin users can still kill or remove it.", 10, false), 0, 4);

        var strictActions = new FlowLayoutPanel { AutoSize = true, BackColor = Palette.Card, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 14, 0, 10) };
        strictActions.Controls.Add(Button("Start custom strict timer", (_, _) => CustomStrict()));
        strictActions.Controls.Add(Button("Pause normal blocking", (_, _) => PauseNormal()));
        strictActions.Controls.Add(Button("Resume normal blocking", (_, _) => ResumeNormal()));
        right.Controls.Add(strictActions, 0, 5);

        _status.AutoSize = true;
        _status.ForeColor = Palette.Muted;
        _status.BackColor = Palette.Card;
        _status.MaximumSize = new Size(330, 0);
        right.Controls.Add(_status, 0, 7);
    }

    private static TableLayoutPanel Card()
    {
        return new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Palette.Card,
            Padding = new Padding(18),
            Margin = new Padding(0, 0, 14, 0),
            ColumnCount = 1
        };
    }

    private static Label CardLabel(string text, int size, bool bold)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            MaximumSize = new Size(540, 0),
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = bold ? Palette.Text : Palette.Muted,
            BackColor = Palette.Card,
            Margin = new Padding(0, 4, 0, 8)
        };
    }

    private static Button Button(string text, EventHandler click)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            BackColor = Palette.Button,
            ForeColor = Palette.Text,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 8),
            Padding = new Padding(10, 6, 10, 6)
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += click;
        return button;
    }

    private static Control ListWithButtons(ListBox list, params (string Text, EventHandler Handler)[] buttons)
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Palette.Card,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, 16)
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        list.Dock = DockStyle.Fill;
        list.BackColor = Palette.Background;
        list.ForeColor = Palette.Text;
        list.BorderStyle = BorderStyle.None;
        list.IntegralHeight = false;
        panel.Controls.Add(list, 0, 0);

        var side = new FlowLayoutPanel { AutoSize = true, BackColor = Palette.Card, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        foreach (var item in buttons)
        {
            side.Controls.Add(Button(item.Text, item.Handler));
        }
        panel.Controls.Add(side, 1, 0);
        return panel;
    }

    private void RefreshUi()
    {
        _config = FocusConfig.Load();
        Refill(_apps, _config.BlockedApps);
        Refill(_sites, _config.BlockedSites);
        _quote.Text = _quote.Focused ? _quote.Text : _config.Quote;

        if (_config.StrictActive)
        {
            var until = DateTimeOffset.FromUnixTimeSeconds(_config.StrictUntil).LocalDateTime.ToString("dd MMM yyyy, h:mm tt");
            _mode.Text = $"Strict mode active until {until} ({Clock.FormatRemaining(_config.RemainingSeconds)} left)";
        }
        else if (_config.QuickBlockUntil > Clock.Now())
        {
            _mode.Text = $"Quick block active ({Clock.FormatRemaining(_config.RemainingSeconds)} left)";
        }
        else
        {
            _mode.Text = _monitorEnabled ? "Normal mode active" : "Normal blocking paused";
        }

        _status.Text = $"Config: {Storage.ConfigPath.FullName}{Environment.NewLine}Hosts access: running as {(WindowsSecurity.IsAdmin() ? "admin" : "not admin")}";
    }

    private static void Refill(ListBox list, List<string> values)
    {
        var selected = list.SelectedItem as string;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var value in values)
        {
            list.Items.Add(value);
        }
        if (selected is not null && list.Items.Contains(selected))
        {
            list.SelectedItem = selected;
        }
        list.EndUpdate();
    }

    private void AddApp()
    {
        var value = Prompt.Show("Enter process name, e.g. chrome.exe", "Add blocked app");
        if (string.IsNullOrWhiteSpace(value)) return;
        var app = FocusConfig.NormalizeProcessName(value);
        if (!_config.BlockedApps.Contains(app))
        {
            _config.BlockedApps.Add(app);
            _config.Save();
        }
    }

    private void RemoveApp()
    {
        if (_apps.SelectedItem is not string item) return;
        _config.BlockedApps.Remove(item);
        _config.Save();
    }

    private void AddSite()
    {
        var value = Prompt.Show("Enter domain, e.g. instagram.com", "Add blocked website");
        if (string.IsNullOrWhiteSpace(value)) return;
        var site = value.Trim().ToLowerInvariant();
        if (!_config.BlockedSites.Contains(site))
        {
            _config.BlockedSites.Add(site);
            _config.Save();
        }
    }

    private void RemoveSite()
    {
        if (_sites.SelectedItem is not string item) return;
        _config.BlockedSites.Remove(item);
        _config.Save();
    }

    private void SaveQuote()
    {
        _config.Quote = string.IsNullOrWhiteSpace(_quote.Text) ? "Stop. Go back to what matters." : _quote.Text.Trim();
        _config.Save();
        MessageBox.Show("Block screen text saved.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void StartQuickBlock(int minutes)
    {
        _config.QuickBlockUntil = Clock.Now() + minutes * 60L;
        _config.Save();
    }

    private void StartStrictDays(int days)
    {
        var result = MessageBox.Show($"Start strict mode for {days} day(s)? You cannot stop it inside this app until the timer ends.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (result != DialogResult.Yes) return;
        _config.Mode = "strict";
        _config.StrictUntil = Clock.Now() + days * 86400L;
        _config.Save();
    }

    private void CustomStrict()
    {
        var value = Prompt.Show("Strict mode length in days", "Custom strict timer");
        if (int.TryParse(value, out var days) && days is >= 1 and <= 365)
        {
            StartStrictDays(days);
        }
    }

    private void PauseNormal()
    {
        if (_config.StrictActive)
        {
            MessageBox.Show("Strict mode is active. Normal blocking cannot be paused yet.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _monitorEnabled = false;
        _overlay?.CloseOverlay(force: true);
    }

    private void ResumeNormal() => _monitorEnabled = true;

    private void ApplyHosts()
    {
        if (!WindowsSecurity.IsAdmin())
        {
            MessageBox.Show("Run this app as administrator to edit the Windows hosts file.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            HostsBlocker.Apply(_config.BlockedSites);
            _config.HostsEnabled = true;
            _config.Save();
            HostsBlocker.FlushDns();
            MessageBox.Show("Website blocking applied to the hosts file.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Could not update hosts file:{Environment.NewLine}{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ClearHosts()
    {
        if (!WindowsSecurity.IsAdmin())
        {
            MessageBox.Show("Run this app as administrator to edit the Windows hosts file.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            HostsBlocker.Remove();
            _config.HostsEnabled = false;
            _config.Save();
            HostsBlocker.FlushDns();
            MessageBox.Show("Website blocking removed from the hosts file.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Could not update hosts file:{Environment.NewLine}{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void MonitorActiveWindow()
    {
        _config = FocusConfig.Load();
        var processName = ActiveWindow.ProcessName();
        var blocked = _config.BlockedApps.Contains(processName);
        var shouldBlock = blocked && (_monitorEnabled || _config.StrictActive || _config.QuickBlockUntil > Clock.Now());

        if (shouldBlock)
        {
            _overlay ??= new BlockOverlay(this);
            _overlay.ShowBlock(processName, _config);
        }
        else if (_overlay is not null)
        {
            _overlay.CloseOverlay(force: true);
            _overlay = null;
        }
    }
}

internal sealed class BlockOverlay : Form
{
    private readonly Label _reason = new();
    private readonly Label _timer = new();
    private readonly System.Windows.Forms.Timer _refresh = new();
    private FocusConfig _config = new();
    private bool _forceClose;

    public BlockOverlay(Form owner)
    {
        Owner = owner;
        FormBorderStyle = FormBorderStyle.None;
        WindowState = FormWindowState.Maximized;
        TopMost = true;
        BackColor = Color.FromArgb(48, 65, 119);
        ForeColor = Palette.Text;
        KeyPreview = true;

        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 150, BackColor = BackColor, Padding = new Padding(52, 42, 52, 0), ColumnCount = 2 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(top);

        top.Controls.Add(new Label
        {
            Text = "SF",
            AutoSize = false,
            Size = new Size(100, 78),
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 24, FontStyle.Bold)
        }, 0, 0);

        top.Controls.Add(MainFormButton("X", (_, _) => TryCloseOverlay()), 1, 0);

        var quote = new Label
        {
            Dock = DockStyle.Top,
            Height = 260,
            Padding = new Padding(52, 60, 52, 0),
            TextAlign = ContentAlignment.TopLeft,
            BackColor = BackColor,
            ForeColor = Palette.Text,
            Font = new Font("Segoe UI", 42, FontStyle.Bold)
        };
        Controls.Add(quote);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 190,
            BackColor = BackColor,
            Padding = new Padding(52, 26, 52, 48),
            ColumnCount = 2
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(bottom);

        bottom.Controls.Add(new Label
        {
            Text = "!",
            Size = new Size(96, 86),
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.FromArgb(122, 168, 181),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 26, FontStyle.Bold),
            Margin = new Padding(0, 12, 26, 0)
        }, 0, 0);

        var text = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, BackColor = BackColor, WrapContents = false };
        _reason.AutoSize = true;
        _reason.MaximumSize = new Size(1100, 0);
        _reason.Font = new Font("Segoe UI", 24, FontStyle.Bold);
        _reason.ForeColor = Palette.Text;
        _reason.BackColor = BackColor;
        _timer.AutoSize = true;
        _timer.Font = new Font("Segoe UI", 18);
        _timer.ForeColor = Color.FromArgb(219, 234, 254);
        _timer.BackColor = BackColor;
        text.Controls.Add(_reason);
        text.Controls.Add(_timer);
        bottom.Controls.Add(text, 1, 0);

        var separator = new Panel { Dock = DockStyle.Bottom, Height = 4, BackColor = Color.FromArgb(121, 166, 183), Margin = new Padding(52, 0, 52, 0) };
        Controls.Add(separator);

        _refresh.Interval = 1000;
        _refresh.Tick += (_, _) => RefreshTimer();
        _refresh.Start();

        FormClosing += (_, args) =>
        {
            if (_config.StrictActive)
            {
                args.Cancel = true;
                MessageBox.Show("Strict mode is active. The block screen cannot be closed yet.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Escape)
            {
                TryCloseOverlay();
            }
        };

        void SetQuote(string value) => quote.Text = value;
        QuoteSetter = SetQuote;
    }

    private Action<string> QuoteSetter { get; }

    public void ShowBlock(string processName, FocusConfig config)
    {
        _config = config;
        Text = "Stay Focused Windows";
        QuoteSetter(config.Quote);
        _reason.Text = $"{(string.IsNullOrEmpty(processName) ? "This app" : processName)} is blocked because your focus session is active.";
        RefreshTimer();
        if (!Visible)
        {
            Show(Owner);
        }
        Activate();
        BringToFront();
    }

    public void CloseOverlay(bool force)
    {
        if (force)
        {
            _forceClose = true;
        }
        Close();
        _forceClose = false;
    }

    private void TryCloseOverlay()
    {
            if (_config.StrictActive && !_forceClose)
        {
            MessageBox.Show("Strict mode is active. The block screen cannot be closed yet.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        Close();
    }

    private void RefreshTimer()
    {
        _timer.Text = _config.BlockingActive
            ? $"Time remaining: {Clock.FormatRemaining(_config.RemainingSeconds)}"
            : "Close the blocked app to continue.";
    }

    private static Button MainFormButton(string text, EventHandler click)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(92, 78),
            BackColor = Color.FromArgb(23, 32, 79),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 22),
            Margin = new Padding(0)
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += click;
        return button;
    }
}

internal static class ActiveWindow
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder text, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    public static string ProcessName()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return "";
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return "";

        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return "";

        try
        {
            var builder = new StringBuilder(32767);
            var size = builder.Capacity;
            if (!QueryFullProcessImageName(handle, 0, builder, ref size)) return "";
            return Path.GetFileName(builder.ToString()).ToLowerInvariant();
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}

internal static class HostsBlocker
{
    private const string Begin = "# STAY_FOCUSED_WINDOWS_BEGIN";
    private const string End = "# STAY_FOCUSED_WINDOWS_END";

    private static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "System32",
        "drivers",
        "etc",
        "hosts");

    public static void Apply(IReadOnlyCollection<string> sites)
    {
        var existing = File.Exists(HostsPath) ? File.ReadAllText(HostsPath) : "";
        var cleaned = RemoveBlock(existing).TrimEnd();
        var lines = new List<string> { Begin };
        lines.AddRange(sites.Select(static site => $"127.0.0.1 {site}"));
        lines.Add(End);
        File.WriteAllText(HostsPath, $"{cleaned}{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, lines)}{Environment.NewLine}");
    }

    public static void Remove()
    {
        if (!File.Exists(HostsPath)) return;
        var existing = File.ReadAllText(HostsPath);
        File.WriteAllText(HostsPath, RemoveBlock(existing).TrimEnd() + Environment.NewLine);
    }

    public static void FlushDns()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ipconfig",
                Arguments = "/flushdns",
                CreateNoWindow = true,
                UseShellExecute = false
            })?.WaitForExit(3000);
        }
        catch
        {
            // DNS will refresh eventually even if flushing fails.
        }
    }

    private static string RemoveBlock(string text)
    {
        var start = text.IndexOf(Begin, StringComparison.Ordinal);
        var end = text.IndexOf(End, StringComparison.Ordinal);
        if (start < 0 || end < 0) return text;
        end += End.Length;
        return text[..start] + text[end..];
    }
}

internal static class WindowsSecurity
{
    [DllImport("shell32.dll", SetLastError = true)]
    private static extern bool IsUserAnAdmin();

    public static bool IsAdmin()
    {
        try
        {
            return IsUserAnAdmin();
        }
        catch
        {
            return false;
        }
    }
}

internal static class Prompt
{
    public static string? Show(string message, string title)
    {
        using var form = new Form
        {
            Text = title,
            Size = new Size(420, 170),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Palette.Background,
            ForeColor = Palette.Text,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false
        };

        var label = new Label
        {
            Text = message,
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(14, 12, 14, 0),
            ForeColor = Palette.Text
        };
        var input = new TextBox
        {
            Dock = DockStyle.Top,
            Margin = new Padding(14),
            BackColor = Color.White,
            ForeColor = Color.Black
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Height = 48,
            Padding = new Padding(10)
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        form.Controls.Add(buttons);
        form.Controls.Add(input);
        form.Controls.Add(label);
        form.AcceptButton = ok;
        form.CancelButton = cancel;

        return form.ShowDialog() == DialogResult.OK ? input.Text : null;
    }
}

internal static class Palette
{
    public static Color Background { get; } = Color.FromArgb(17, 24, 39);
    public static Color Card { get; } = Color.FromArgb(31, 41, 55);
    public static Color Text { get; } = Color.FromArgb(249, 250, 251);
    public static Color Muted { get; } = Color.FromArgb(156, 163, 175);
    public static Color Button { get; } = Color.FromArgb(37, 99, 235);
}
