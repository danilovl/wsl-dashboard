using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace WslDashboard.Views;

/// <summary>
/// Background mode: a tray icon keeps the app alive when the window is closed, polling continues,
/// and a Windows notification appears when WSL or something inside it goes down.
/// </summary>
public partial class MainWindow
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "WslDashboard";

    /// <summary>"--background" on the command line: start hidden in the tray (used by "Start with Windows").</summary>
    public static bool StartInBackground { get; set; }

    private Forms.NotifyIcon? _tray;
    private bool _exiting;
    private bool _trayHintShown;

    /// <summary>Was WSL healthy at the previous refresh; null until the first result.</summary>
    private bool? _healthWasOk;

    /// <summary>Runtime problems seen at the previous refresh; null = take the next list as the baseline, silently.</summary>
    private HashSet<string>? _knownProblems;

    public bool CfgMinimizeToTray { get => Get(true); set => Set(value); }
    public bool CfgNotifications { get => Get(true); set => Set(value); }
    public bool CfgStartWithWindows { get => Get(false); set => Set(value); }

    private void InitTray()
    {
        var menu = new Forms.ContextMenuStrip();
        // The texts are created when the menu opens, so they follow the current language.
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(T("Открыть WSL Dashboard", "Open WSL Dashboard"), null, (_, _) => ShowFromTray());
            menu.Items.Add(T("Обновить сейчас", "Refresh now"), null, async (_, _) => await RefreshAsync());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(T("Выход", "Exit"), null, (_, _) => ExitApp());
        };

        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "WSL Dashboard",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowFromTray(); };
        _tray.BalloonTipClicked += (_, _) => ShowFromTray();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>"Exit" button of the header: quits for real, unlike the window's close button.</summary>
    private void Exit_Click(object sender, RoutedEventArgs e) => ExitApp();

    private void ExitApp()
    {
        _exiting = true;
        Close();
    }

    /// <summary>Closing the window only hides it while "keep running in the tray" is on.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting && _tray != null && _settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                ShowBalloon(T("WSL Dashboard работает в фоне", "WSL Dashboard keeps running"),
                    T("Значок в трее: клик — открыть окно, правая кнопка — выход.",
                      "Tray icon: click to open the window, right click to exit."), error: false);
            }
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.OnClosed(e);
    }

    private void ShowBalloon(string title, string text, bool error) =>
        _tray?.ShowBalloonTip(10000, title, text.Length > 250 ? text[..250] + "…" : text,
            error ? Forms.ToolTipIcon.Error : Forms.ToolTipIcon.Info);

    /// <summary>A failure notification; silent in demo mode or when notifications are turned off.</summary>
    private void NotifyFailure(string title, string text)
    {
        if (DemoMode || !_settings.Notifications) return;
        ShowBalloon(title, text, error: true);
    }

    /// <summary>Called on every health change: notifies when WSL was fine and now is not.</summary>
    private void TrackHealth(Brush brush, string text, string detail)
    {
        var ok = ReferenceEquals(brush, Palette.Ok);
        if (_healthWasOk == true && !ok) NotifyFailure("WSL: " + text, detail);

        // The overview keeps a feed of such changes.
        if (!DemoMode)
        {
            if (_healthWasOk == null) AddEvent(Palette.Off, T("Наблюдение начато", "Monitoring started"));
            else if (_healthWasOk == true && !ok) AddEvent(Palette.Bad, "WSL: " + text);
            else if (_healthWasOk == false && ok) AddEvent(Palette.Ok, T("WSL снова отвечает", "WSL responds again"));
        }
        _healthWasOk = ok;
    }

    /// <summary>Compares the current runtime problems with the previous refresh and reports the new ones.</summary>
    private void TrackProblems(List<Item> problems)
    {
        // Only failures of running things; old packages and full disks are not news on every start.
        var current = problems.Where(p => p.Kind == "problem" && ReferenceEquals(p.Brush, Palette.Bad)).ToList();
        var keys = current.Select(p => p.Name).ToHashSet();

        if (_tray != null)
            _tray.Text = problems.Count == 0
                ? T("WSL Dashboard — всё в порядке", "WSL Dashboard — everything is fine")
                : T($"WSL Dashboard — требуют внимания: {problems.Count}", $"WSL Dashboard — need attention: {problems.Count}");

        if (DemoMode)
        {
            _knownProblems = null;
            return;
        }
        if (_knownProblems != null)
        {
            var fresh = current.Where(p => !_knownProblems.Contains(p.Name)).ToList();
            if (fresh.Count > 0)
                NotifyFailure(
                    fresh.Count == 1
                        ? T($"Сбой: {fresh[0].Name}", $"Failure: {fresh[0].Name}")
                        : T($"Новых сбоев: {fresh.Count}", $"{fresh.Count} new failures"),
                    string.Join("\n", fresh.Take(4).Select(p => $"{p.Name} — {p.Info}"))
                    + (fresh.Count > 4 ? T($"\n…и ещё {fresh.Count - 4}", $"\n…and {fresh.Count - 4} more") : ""));

            foreach (var p in fresh) AddEvent(Palette.Bad, $"{p.Name} — {p.Info}");
            foreach (var name in _knownProblems.Where(k => !keys.Contains(k)))
                AddEvent(Palette.Ok, T($"{name} — восстановлено", $"{name} — recovered"));
        }
        _knownProblems = keys;
    }

    // ---------- Start with Windows ----------

    private static bool IsStartWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is string;
    }

    /// <summary>Adds or removes the app in the current user's "Run" registry key (no admin rights needed).</summary>
    private static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\" --background");
        else key.DeleteValue(RunValue, throwOnMissingValue: false);
    }
}
