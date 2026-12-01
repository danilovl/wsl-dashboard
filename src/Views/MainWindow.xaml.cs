using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WslDashboard.Views;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const int ListTimeoutMs = 6000;
    private const int ProbeTimeoutMs = 15000;
    private const int ActionTimeoutMs = 120000;

    private static readonly Regex KeyService = new(
        @"^(nginx|apache2|httpd|mysql|mysqld|mariadb|postgresql|php[\d.]*-fpm|redis|redis-server|memcached|cron|supervisor|docker|ssh|sshd|rabbitmq-server|elasticsearch|mongod|mailhog|varnish)$",
        RegexOptions.Compiled);

    private static readonly Regex SafeName = new(@"^[\w@.:\-]+$", RegexOptions.Compiled);

    private static readonly Regex SupervisorLine = new(
        @"^(\S+)\s+(RUNNING|STOPPED|STARTING|BACKOFF|STOPPING|EXITED|FATAL|UNKNOWN)\s*(.*)$", RegexOptions.Compiled);

    private readonly Settings _settings = Settings.Load();
    private readonly SemaphoreSlim _actionGate = new(1, 1);
    private readonly DispatcherTimer _timer = new();
    private readonly Dictionary<string, object?> _values = new();
    private readonly HashSet<FrameworkElement> _openSections = [];
    private bool _refreshing;
    private bool _distroStopped;
    private string? _home;
    private string _wslVersion = "";
    private double _ioRead, _ioWritten;
    private long _ioTime;

    public Loc L { get; } = new();
    public string[] Languages { get; } = ["RU", "EN"];

    public ObservableCollection<string> Distros { get; } = [];
    public ObservableCollection<Item> Services { get; } = [];
    public ObservableCollection<Item> InactiveServices { get; } = [];
    public ObservableCollection<Item> OtherServices { get; } = [];
    public ObservableCollection<Item> Programs { get; } = [];
    public ObservableCollection<Item> Containers { get; } = [];

    public MainWindow()
    {
        InitializeComponent();

        var language = _settings.Language is "RU" or "EN"
            ? _settings.Language
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "RU" : "EN";
        L.SetEnglish(language == "EN");
        Set(language, nameof(SelectedLanguage));

        HealthText = T("Проверка…", "Checking…");
        HealthBrush = DockerBrush = SupervisorBrush = Palette.Off;
        DockerText = SupervisorText = "—";
        StartScriptHint = "sh " + _settings.StartScript;
        StopScriptHint = "sh " + _settings.StopScript;
        ResetHeaders();

        Set(_settings.Distro, nameof(SelectedDistro));
        Set(_settings.AutoRefresh, nameof(AutoRefresh));
        DataContext = this;

        _timer.Interval = TimeSpan.FromSeconds(Math.Max(2, _settings.RefreshSeconds));
        _timer.Tick += async (_, _) =>
        {
            _lastTick = DateTime.UtcNow; // the countdown to the next refresh starts over
            if (AutoRefresh && !IsBusy) await RefreshAsync();
        };

        InitNavigation();
        InitCountdown();
        if (ScreenshotDir != null) PrepareScreenshotWindow();
        else InitTray();
        if (StartInBackground && ScreenshotDir == null)
        {
            // No window flash on start: it is minimized without a taskbar button and hidden once loaded.
            WindowState = WindowState.Minimized;
            ShowInTaskbar = false;
            ShowActivated = false;
        }

        Loaded += async (_, _) =>
        {
            if (ScreenshotDir is { } shots)
            {
                // Screenshot mode: demo data only, WSL is never touched.
                try { await SaveScreenshotsAsync(shots); }
                finally { Application.Current.Shutdown(); }
                return;
            }

            if (StartInBackground)
            {
                // Started with Windows: stay in the tray until the user opens the window.
                Hide();
                ShowInTaskbar = true;
                WindowState = WindowState.Normal;
            }

            var ver = await Wsl.RunAsync(["--version"], null, ListTimeoutMs);
            var first = ver.Output.Split('\n').FirstOrDefault(l => l.Contains(':'));
            if (ver.Ok && first != null) _wslVersion = first[(first.IndexOf(':') + 1)..].Trim();
            await RefreshAsync();

            // On app start bring WSL up ourselves if the distro is stopped.
            if (_settings.AutoStartWsl && _distroStopped && SelectedDistro is { } distro)
            {
                SetHealth(Palette.Warn, T("Запускается…", "Starting…"),
                    T($"{distro}: запускаю дистрибутив", $"{distro}: starting the distro"));
                await RunExclusiveAsync($"wsl -d {distro}  ({T("автозапуск", "autostart")})",
                    () => Wsl.RunAsync(["-d", distro, "-e", "true"], null, ActionTimeoutMs));
            }
            _lastTick = DateTime.UtcNow;
            _timer.Start();
            _countdown.Start();
        };
    }

    private string T(string ru, string en) => L.T(ru, en);

    // ---------- Binding properties ----------

    public event PropertyChangedEventHandler? PropertyChanged;

    private T Get<T>(T fallback, [CallerMemberName] string name = "") =>
        _values.TryGetValue(name, out var v) && v is T t ? t : fallback;

    private bool Set(object? value, [CallerMemberName] string name = "")
    {
        if (_values.TryGetValue(name, out var old) && Equals(old, value)) return false;
        _values[name] = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    public bool IsBusy { get => Get(false); set => Set(value); }
    public string UpdatedText { get => Get(""); set => Set(value); }

    public Brush HealthBrush { get => Get(Palette.Off); set => Set(value); }
    public string HealthText { get => Get(""); set => Set(value); }
    public string HealthDetail { get => Get(""); set => Set(value); }
    public string SysLine1 { get => Get(""); set => Set(value); }
    public string SysLine2 { get => Get(""); set => Set(value); }
    public string MemText { get => Get(""); set => Set(value); }
    public double MemPercent { get => Get(0d); set => Set(value); }
    public string DiskText { get => Get(""); set => Set(value); }
    public double DiskPercent { get => Get(0d); set => Set(value); }
    public string VmMemText { get => Get(""); set => Set(value); }

    public Brush DockerBrush { get => Get(Palette.Off); set => Set(value); }
    public string DockerText { get => Get(""); set => Set(value); }
    public string DockerDetail { get => Get(""); set => Set(value); }
    public Brush SupervisorBrush { get => Get(Palette.Off); set => Set(value); }
    public string SupervisorText { get => Get(""); set => Set(value); }
    public string SupervisorDetail { get => Get(""); set => Set(value); }

    public string ServicesHint { get => Get(""); set => Set(value); }
    public string ActiveHeader { get => Get(""); set => Set(value); }
    public string InactiveHeader { get => Get(""); set => Set(value); }
    public string ProgramsHeader { get => Get(""); set => Set(value); }
    public string ContainersHeader { get => Get(""); set => Set(value); }
    public string OtherHeader { get => Get(""); set => Set(value); }
    public string ContainersHint { get => Get(""); set => Set(value); }
    public string StartScriptHint { get => Get(""); set => Set(value); }
    public string StopScriptHint { get => Get(""); set => Set(value); }

    // Fields of the Settings dialog
    public string CfgStartScript { get => Get(""); set => Set(value); }
    public string CfgStopScript { get => Get(""); set => Set(value); }
    public string CfgRefreshSeconds { get => Get(""); set => Set(value); }
    public bool CfgAutoStart { get => Get(true); set => Set(value); }
    public bool CfgAutoRefresh { get => Get(true); set => Set(value); }
    public string CfgStatus { get => Get(""); set => Set(value); }
    public string WslCfgCurrent { get => Get(""); set => Set(value); }

    public bool AutoRefresh
    {
        get => Get(true);
        set
        {
            if (!Set(value)) return;
            _settings.AutoRefresh = value;
            _settings.Save();
        }
    }

    public string? SelectedDistro
    {
        get => Get<string?>(null);
        set
        {
            if (value == null || !Set(value)) return;
            _home = null;
            _settings.Distro = value;
            _settings.Save();
            if (!_refreshing) _ = RefreshAsync();
        }
    }

    public string? SelectedLanguage
    {
        get => Get<string?>("RU");
        set
        {
            if (value == null || !Set(value)) return;
            L.SetEnglish(value == "EN");
            _settings.Language = value;
            _settings.Save();
            ResetHeaders();
            RefreshNavigation();

            LoadWslConfigFields();
            if (!_refreshing) _ = RefreshAsync(); // status texts are rebuilt on refresh
        }
    }

    // ---------- State refresh ----------

    /// <summary>Set when a refresh was asked for while another one was running and its result must not be skipped.</summary>
    private bool _refreshAgain;

    /// <param name="afterAction">
    /// True after a command changed something: a probe that is already in flight may have read the state
    /// from before the command, so one more probe runs right after it instead of waiting for the timer.
    /// </param>
    private async Task RefreshAsync(bool afterAction = false)
    {
        if (_refreshing)
        {
            if (afterAction) _refreshAgain = true;
            return;
        }
        _refreshing = true;
        try
        {
            bool demo;
            do
            {
                // Demo mode may be toggled while a probe is in flight: redo with the new mode.
                demo = DemoMode;
                _refreshAgain = false;
                await RefreshCoreAsync();
            }
            while (demo != DemoMode || _refreshAgain);
        }
        catch (Exception ex)
        {
            SetHealth(Palette.Bad, T("Ошибка", "Error"), ex.Message);
        }
        finally
        {
            // With polling turned off the time stops moving, so say why.
            UpdatedText = T("обновлено ", "updated ") + DateTime.Now.ToString("HH:mm:ss")
                          + (AutoRefresh ? "" : T(" · автообновление выключено", " · auto-refresh is off"));
            _refreshing = false;
        }
    }

    // ---------- Demo mode ----------

    private readonly Random _demoRandom = new();

    /// <summary>Made-up data instead of probing WSL; no commands are executed in this mode.</summary>
    public bool DemoMode
    {
        get => Get(false);
        set
        {
            if (!Set(value)) return;
            ClearData();
            // Real and made-up history must not mix.
            ClearHistory();
            _healthWasOk = null;
            _ = RefreshAsync();
        }
    }

    private void ApplyDemo()
    {
        var sections = Wsl.SplitSections(Demo.Probe);
        var ms = _demoRandom.Next(140, 260);
        SetHealth(Palette.Ok, T("Работает", "Running"),
            $"{Demo.Distro}: Running · WSL 2.6.1.0 · " + T($"отклик {ms} мс", $"response {ms} ms")
            + T(" · демо-режим, данные вымышлены", " · demo mode, the data is made up"));

        Safe("overview", () =>
        {
            ApplySystem(Wsl.KeyValues(sections["sys"]));
            var gb = T("ГБ", "GB");
            VmMemText = $"{9.4 + _demoRandom.NextDouble() * 0.4:0.0} {gb}";
            _ioNow = _demoRandom.NextDouble() * 65; // disk throughput for the overview chart
            RecordHistory(Wsl.KeyValues(sections["sys"]), ms);
            ApplyDisks(sections.GetValueOrDefault("disks") ?? []);
        });

        _lastSections = sections;
        _lastDockerText = "Docker Desktop (WSL): Running";
        Safe("services", () => ApplyServices(sections));
        Safe("docker", () => ApplyDocker(sections, "Docker Desktop (WSL): Running"));
        Safe("supervisor", () =>
        {
            ApplySupervisor(sections["supervisor"]);
            ApplySupervisorGraph(sections["supervisorconf"]);
        });
        Safe("ports", () => ApplyPorts(sections["ports"]));
        Safe("packages", () => ApplyVersions(Demo.Versions));
        Safe("nginx", () =>
        {
            ApplyNginxTest(sections["nginxtest"]);
            ApplyNginx(sections["nginx"]);
        });
        _insights = Wsl.SplitSections(Demo.Insights());
        ApplyInsights();
    }

    // ---------- One broken area must not stop the others ----------

    private static readonly string? FailArea = Environment.GetEnvironmentVariable("WSL_DASHBOARD_FAIL");

    /// <summary>Areas whose data could not be processed at the last attempt: page key → error text.</summary>
    private readonly Dictionary<string, string> _areaErrors = new();

    /// <summary>
    /// Runs the processing of one area. An exception stays inside that area: the others keep refreshing,
    /// the page and the menu entry of the broken one show the error, and it is written to the log once.
    /// </summary>
    private void Safe(string area, Action apply)
    {
        try
        {
            // Test aid: WSL_DASHBOARD_FAIL=cron makes that area fail, to check that the others survive.
            if (FailArea == area) throw new InvalidOperationException("simulated failure (WSL_DASHBOARD_FAIL)");
            apply();
            _areaErrors.Remove(area);
        }
        catch (Exception ex)
        {
            if (_areaErrors.GetValueOrDefault(area) != ex.Message)
                Log(T($"✗ Раздел «{area}»: не удалось обработать данные — {ex.Message}",
                      $"✗ Area “{area}”: the data could not be processed — {ex.Message}"));
            _areaErrors[area] = ex.Message;
        }
    }

    private async Task RefreshCoreAsync()
    {
        if (DemoMode)
        {
            ApplyDemo();
            return;
        }

        var restartHint = T("Попробуйте «Перезапустить WSL».", "Try “Restart WSL”.");

        var list = await Wsl.RunAsync(["-l", "-v"], null, ListTimeoutMs);
        if (DemoMode) return;
        if (list.TimedOut)
        {
            SetHealth(Palette.Bad, T("WSL не отвечает", "WSL not responding"),
                T($"«wsl -l -v» не ответил за {ListTimeoutMs / 1000} с — похоже, WSL завис. ",
                  $"“wsl -l -v” did not answer within {ListTimeoutMs / 1000} s — WSL seems to be hung. ") + restartHint);
            ClearData();
            return;
        }

        var distros = Wsl.ParseDistros(list.Output);
        if (!list.Ok || distros.Count == 0)
        {
            SetHealth(Palette.Bad, T("WSL недоступен", "WSL unavailable"), list.Output.Trim());
            ClearData();
            return;
        }

        var names = distros.Select(d => d.Name).Where(n => !n.StartsWith("docker-desktop")).ToList();
        foreach (var gone in Distros.Except(names).ToList()) Distros.Remove(gone);
        foreach (var added in names.Except(Distros).ToList()) Distros.Add(added);

        if (SelectedDistro == null || !names.Contains(SelectedDistro))
        {
            var pick = distros.FirstOrDefault(d => d.IsDefault && names.Contains(d.Name))?.Name ?? names.FirstOrDefault();
            if (pick == null)
            {
                SetHealth(Palette.Warn, T("Нет дистрибутивов", "No distros"),
                    T("Не найдено ни одного дистрибутива Linux.", "No Linux distribution found."));
                ClearData();
                return;
            }
            SelectedDistro = pick;
        }

        var distro = SelectedDistro!;
        var info = distros.First(d => d.Name == distro);
        var dockerDesktop = distros.FirstOrDefault(d => d.Name == "docker-desktop");
        var dockerDesktopText = dockerDesktop == null ? "" : $"Docker Desktop (WSL): {dockerDesktop.State}";
        var version = _wslVersion.Length > 0 ? $" · WSL {_wslVersion}" : "";

        _distroStopped = info.State != "Running";
        if (_distroStopped)
        {
            // Polling never starts a stopped distro: only app start or the button does.
            SetHealth(Palette.Warn, T("Остановлен", "Stopped"),
                $"{distro}: {info.State}{version}. " + T("Нажмите «Запустить дистрибутив».", "Press “Start distro”."));
            ClearData();
            DockerDetail = dockerDesktopText;
            return;
        }

        var sw = Stopwatch.StartNew();
        var probe = await Wsl.RunRootAsync(distro, Wsl.ProbeScript, ProbeTimeoutMs);
        if (DemoMode) return; // switched to demo while waiting: drop the real result
        sw.Stop();

        if (probe.TimedOut)
        {
            SetHealth(Palette.Bad, T("Дистрибутив завис", "Distro is hung"),
                T($"{distro} в состоянии Running, но не ответил за {ProbeTimeoutMs / 1000} с. ",
                  $"{distro} is Running but did not answer within {ProbeTimeoutMs / 1000} s. ") + restartHint);
            ClearData();
            DockerDetail = dockerDesktopText;
            return;
        }

        var sections = Wsl.SplitSections(probe.Output);
        if (!sections.ContainsKey("end"))
        {
            SetHealth(Palette.Bad, T("Ошибка опроса", "Probe failed"), probe.Output.Trim());
            ClearData();
            return;
        }

        var slow = sw.ElapsedMilliseconds > 5000;
        SetHealth(slow ? Palette.Warn : Palette.Ok,
            slow ? T("Работает медленно", "Running slowly") : T("Работает", "Running"),
            $"{distro}: Running{version} · " + T($"отклик {sw.ElapsedMilliseconds} мс", $"response {sw.ElapsedMilliseconds} ms"));

        Safe("overview", () =>
        {
            ApplySystem(Wsl.KeyValues(sections.GetValueOrDefault("sys") ?? []));
            RecordHistory(Wsl.KeyValues(sections.GetValueOrDefault("sys") ?? []), sw.ElapsedMilliseconds);
            ApplyDisks(sections.GetValueOrDefault("disks") ?? []);
        });
        _lastSections = sections;
        _lastDockerText = dockerDesktopText;
        Safe("services", () => ApplyServices(sections));
        Safe("docker", () => ApplyDocker(sections, dockerDesktopText));
        Safe("supervisor", () =>
        {
            ApplySupervisor(sections.GetValueOrDefault("supervisor") ?? []);
            ApplySupervisorGraph(sections.GetValueOrDefault("supervisorconf") ?? []);
        });
        Safe("ports", () => ApplyPorts(sections.GetValueOrDefault("ports") ?? []));
        Safe("nginx", () =>
        {
            ApplyNginxTest(sections.GetValueOrDefault("nginxtest") ?? []);
            ApplyNginx(sections.GetValueOrDefault("nginx") ?? []);
        });
        SafeSummary();
        MaybeLoadVersions(distro);
        MaybeLoadInsights(distro);
        _ = CheckSitesAsync();
    }

    private void SetHealth(Brush brush, string text, string detail)
    {
        HealthBrush = brush;
        HealthText = text;
        HealthDetail = detail;
        TrackHealth(brush, text, detail);
    }

    private void ResetHeaders()
    {
        if (RefreshEnabled) RefreshText = L["Refresh"];
        ProgramsHeader = T("Supervisor — программы", "Supervisor — programs");
        ContainersHeader = T("Docker — контейнеры", "Docker — containers");
        OtherHeader = T("Другие запущенные сервисы", "Other running services");
    }

    private void ClearData()
    {
        ApplyNginxTest([]);
        ApplyNginx([]);
        _supervisorSignature = "";
        _lastSections = null;
        SupervisorCanvas.Children.Clear();
        SupervisorCanvas.Height = 0;
        SysLine1 = SysLine2 = MemText = DiskText = "";
        MemPercent = DiskPercent = 0;
        DockerBrush = SupervisorBrush = Palette.Off;
        DockerText = SupervisorText = "—";
        DockerDetail = SupervisorDetail = ServicesHint = ContainersHint = "";
        VmMemText =ActiveHeader = InactiveHeader = "";
        _ioTime = 0;
        ResetHeaders();
        Services.Clear();
        InactiveServices.Clear();
        OtherServices.Clear();
        Programs.Clear();
        Containers.Clear();
        ContainerGroups.Clear();
        Ports.Clear();
        SetSection(PortsHeaderButton, PortsBody, false);
        _versionsDistro = null; // re-read versions after demo mode or a WSL restart
        Disks.Clear();
        _allKeyServices = [];
        _allPrograms = [];
        Summary.Clear();
        Problems.Clear();
        ProblemsHeader = "";
        _knownProblems = null; // after an outage the next list is a new baseline, not a burst of alerts
        _areaStatus.Clear();
        RefreshNavigation();
        _insights = new();
        _insightsAt = default;
        foreach (var list in new[] { Processes, DockerStats, DiskItems, Databases, CronJobs, ProjectItems }) list.Clear();
        foreach (var (header, body) in new (FrameworkElement, FrameworkElement)[] { (ProcessesHeaderButton, ProcessesBody), (DiskUsageHeaderButton, DiskUsageBody), (DatabasesHeaderButton, DatabasesBody), (CronHeaderButton, CronBody), (ProjectsHeaderButton, ProjectsBody) })
            SetSection(header, body, false);
    }

    private void ApplySystem(Dictionary<string, string> sys)
    {
        var uptime = long.TryParse(sys.GetValueOrDefault("uptime"), out var sec) ? FormatUptime(sec) : "?";
        SysLine1 = $"{sys.GetValueOrDefault("os")} · {T("ядро", "kernel")} {sys.GetValueOrDefault("kernel")}";
        SysLine2 = $"{T("хост", "host")} {sys.GetValueOrDefault("host")} · init {sys.GetValueOrDefault("init")} · {T("аптайм", "uptime")} {uptime} · load {sys.GetValueOrDefault("load")}";
        var gb = T("ГБ", "GB");

        var mem = (sys.GetValueOrDefault("mem") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (mem.Length == 2 && double.TryParse(mem[0], out var totalKb) && double.TryParse(mem[1], out var availKb) && totalKb > 0)
        {
            var usedKb = totalKb - availKb;
            MemPercent = usedKb / totalKb * 100;
            MemText = $"{usedKb / 1048576:0.0} / {totalKb / 1048576:0.0} {gb}";
        }

        var disk = (sys.GetValueOrDefault("disk") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (disk.Length == 2 && double.TryParse(disk[0], out var size) && double.TryParse(disk[1], out var used) && size > 0)
        {
            DiskPercent = used / size * 100;
            DiskText = $"{used / 1073741824:0.0} / {size / 1073741824:0.0} {gb}";
        }

        ApplyDiskIo(sys.GetValueOrDefault("io"));
        ApplyVmMemory();
    }

    /// <summary>Disk throughput for the overview chart: difference of /proc/diskstats sector counters between two probes.</summary>
    private void ApplyDiskIo(string? io)
    {
        var p = (io ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var inv = CultureInfo.InvariantCulture;
        if (p.Length != 2 || !double.TryParse(p[0], inv, out var read) || !double.TryParse(p[1], inv, out var written)) return;

        var now = Stopwatch.GetTimestamp();
        if (_ioTime != 0 && read >= _ioRead && written >= _ioWritten)
        {
            var seconds = Stopwatch.GetElapsedTime(_ioTime, now).TotalSeconds;
            const double sector = 512.0 / 1048576; // one sector in MB
            if (seconds > 0.2) _ioNow = (read - _ioRead + written - _ioWritten) * sector / seconds;
        }
        (_ioRead, _ioWritten, _ioTime) = (read, written, now);
    }

    /// <summary>How much Windows memory the WSL virtual machine really holds (the vmmemWSL process).</summary>
    private void ApplyVmMemory()
    {
        long bytes = 0;
        foreach (var name in new[] { "vmmemWSL", "vmmem" })
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try { bytes += proc.WorkingSet64; } catch { /* access denied */ }
                proc.Dispose();
            }
            if (bytes > 0) break;
        }
        VmMemText = bytes > 0 ? $"{bytes / 1073741824.0:0.0} {T("ГБ", "GB")}" : T("нет данных", "no data");
    }

    private string FormatUptime(long sec)
    {
        var t = TimeSpan.FromSeconds(sec);
        if (t.TotalDays >= 1) return T($"{(int)t.TotalDays} д {t.Hours} ч", $"{(int)t.TotalDays} d {t.Hours} h");
        if (t.TotalHours >= 1) return T($"{t.Hours} ч {t.Minutes} мин", $"{t.Hours} h {t.Minutes} min");
        return T($"{t.Minutes} мин", $"{t.Minutes} min");
    }

    private void ApplyServices(Dictionary<string, List<string>> sections)
    {
        var key = new List<Item>();
        var other = new List<Item>();

        var sysv = sections.GetValueOrDefault("sysv") ?? [];
        if (sysv.Count > 0)
        {
            // Distro without systemd: only "service --status-all" is available.
            foreach (var line in sysv)
            {
                var m = Regex.Match(line, @"^\s*\[\s*([+\-?])\s*\]\s+(\S+)");
                if (!m.Success) continue;
                var running = m.Groups[1].Value == "+";
                var item = new Item
                {
                    Name = m.Groups[2].Value,
                    Kind = "service",
                    State = running ? "running" : m.Groups[1].Value == "?" ? "unknown" : "stopped",
                    Brush = running ? Palette.Ok : Palette.Off,
                };
                if (KeyService.IsMatch(item.Name)) key.Add(item);
                else if (running) other.Add(item);
            }
        }
        else
        {
            var enabled = new Dictionary<string, string>();
            foreach (var line in sections.GetValueOrDefault("unitfiles") ?? [])
            {
                var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 2 && p[0].EndsWith(".service") && !p[0].Contains('@'))
                    enabled[p[0][..^8]] = p[1];
            }

            var seen = new HashSet<string>();
            foreach (var line in sections.GetValueOrDefault("units") ?? [])
            {
                var p = line.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length < 4 || !p[0].EndsWith(".service") || p[1] == "not-found") continue;
                var name = p[0][..^8];
                seen.Add(name);
                var (active, sub) = (p[2], p[3]);
                var desc = p.Length > 4 ? p[4].Trim() : "";
                var isKey = KeyService.IsMatch(name);
                if (!isKey && !(active == "active" && sub == "running")) continue;

                var item = new Item
                {
                    Name = name,
                    Kind = "service",
                    State = active == "active" ? $"active ({sub})" : active,
                    Info = enabled.TryGetValue(name, out var en) ? $"{desc} · {en}" : desc,
                    Version = ServiceVersion(name),
                    Brush = active switch
                    {
                        "active" => Palette.Ok,
                        "failed" => Palette.Bad,
                        "activating" or "deactivating" or "reloading" => Palette.Warn,
                        _ => Palette.Off,
                    },
                };
                (isKey ? key : other).Add(item);
            }

            // Installed but not loaded into systemd (stopped and not enabled).
            foreach (var (name, en) in enabled)
            {
                if (seen.Contains(name) || !KeyService.IsMatch(name) || en is "masked" or "alias") continue;
                key.Add(new Item { Name = name, Kind = "service", State = "inactive", Info = en, Brush = Palette.Off });
            }
        }

        _allKeyServices = key;
        var allActive = key.Count(i => ReferenceEquals(i.Brush, Palette.Ok));
        var shown = key.Where(i => Pass(_serviceFilter, i.Brush)).ToList();
        var activeKey = shown.Where(i => ReferenceEquals(i.Brush, Palette.Ok)).OrderBy(i => i.Name).ToList();
        var inactiveKey = shown.Except(activeKey).OrderBy(i => i.Name).ToList();

        Sync(Services, activeKey);
        Sync(InactiveServices, inactiveKey);
        Sync(OtherServices, other.OrderBy(i => i.Name).ToList());

        ActiveHeader = activeKey.Count > 0 ? T($"Активные ({activeKey.Count})", $"Active ({activeKey.Count})") : "";
        InactiveHeader = inactiveKey.Count > 0 ? T($"Не активные ({inactiveKey.Count})", $"Not active ({inactiveKey.Count})") : "";
        OtherHeader = T($"Другие запущенные сервисы ({other.Count})", $"Other running services ({other.Count})");

        var failed = key.Count(i => ReferenceEquals(i.Brush, Palette.Bad));
        ServicesHint = key.Count == 0
            ? T("Ключевые сервисы (nginx, mysql, cron…) не найдены.", "No key services (nginx, mysql, cron…) found.")
            : T($"Запущено {allActive} из {key.Count}", $"{allActive} of {key.Count} running")
              + (failed > 0 ? T($" · с ошибкой: {failed}", $" · failed: {failed}") : "");
    }

    private void ApplyDocker(Dictionary<string, List<string>> sections, string dockerDesktopText)
    {
        var docker = Wsl.KeyValues(sections.GetValueOrDefault("docker") ?? []);
        var containers = new List<Item>();
        ContainersHint = "";

        if (docker.GetValueOrDefault("installed") != "1")
        {
            DockerBrush = Palette.Off;
            DockerText = T("Не установлен", "Not installed");
            DockerDetail = T("Команда docker не найдена в дистрибутиве. ", "The docker command was not found in the distro. ") + dockerDesktopText;
        }
        else
        {
            var info = (docker.GetValueOrDefault("info") ?? "").Split('|');
            if (info.Length == 4 && info[0].Length > 0)
            {
                foreach (var line in sections.GetValueOrDefault("containers") ?? [])
                {
                    var p = line.Split('|');
                    if (p.Length < 4) continue;
                    containers.Add(new Item
                    {
                        Name = p[0],
                        Kind = "container",
                        State = p[2],
                        Info = $"{p[1]} · {p[3]}",
                        Group = p.Length > 4 ? p[4].Trim() : "",
                        WorkDir = p.Length > 5 ? p[5].Trim() : "",
                        Brush = p[2] switch
                        {
                            "running" => Palette.Ok,
                            "restarting" or "paused" or "created" => Palette.Warn,
                            "dead" => Palette.Bad,
                            _ => Palette.Off,
                        },
                    });
                }

                // "docker info" counters can be stale, so count from the real list.
                var running = containers.Count(c => c.State == "running");
                DockerBrush = Palette.Ok;
                DockerText = T("Работает", "Running");
                DockerDetail = T($"Engine {info[0]} · запущено контейнеров {running} из {containers.Count} · образов {info[3]}",
                                   $"Engine {info[0]} · {running} of {containers.Count} containers running · {info[3]} images")
                               + (dockerDesktopText.Length > 0 ? "\n" + dockerDesktopText : "");
                ContainersHint = containers.Count == 0 ? T("Контейнеров нет.", "No containers.") : "";
            }
            else
            {
                DockerBrush = Palette.Bad;
                DockerText = T("Не отвечает", "Not responding");
                DockerDetail = T("Клиент docker есть, но демон недоступен (Docker Desktop не запущен?). ",
                                 "The docker client exists but the daemon is unreachable (is Docker Desktop running?). ") + dockerDesktopText;
            }
        }

        var up = containers.Count(c => c.State == "running");
        ContainersHeader = T("Docker — контейнеры", "Docker — containers")
                           + (containers.Count == 0 ? "" : T($" (запущено {up} из {containers.Count})", $" ({up} of {containers.Count} running)"));

        // CPU, memory and sizes come from the background probe; without a daemon they would be stale.
        var dockerRunning = ReferenceEquals(DockerBrush, Palette.Ok);
        var usage = dockerRunning ? ContainerUsages() : [];
        AddContainerUsage(containers, usage);
        ApplyDockerTiles(dockerRunning, usage, up);

        Sync(Containers, containers.OrderBy(c => c.State != "running").ThenBy(c => c.Name).ToList());
        SyncContainerGroups(containers, usage);
    }

    public ObservableCollection<ContainerGroup> ContainerGroups { get; } = [];


    // ---------- Section filters ----------

    private string _serviceFilter = "all";
    private string _programFilter = "all";
    private string _containerFilter = "all";
    private Dictionary<string, List<string>>? _lastSections;
    private string _lastDockerText = "";


    /// <summary>Search text of the Docker section: matches container name, image, state or compose project.</summary>
    public string ContainerSearch
    {
        get => Get("");
        set { if (Set(value) && _lastSections is { } s) ApplyDocker(s, _lastDockerText); }
    }

    /// <summary>Search text of the Supervisor section: matches program name, state or details.</summary>
    public string ProgramSearch
    {
        get => Get("");
        set
        {
            if (!Set(value) || _lastSections is not { } s) return;
            ApplySupervisor(s.GetValueOrDefault("supervisor") ?? []);
            ApplySupervisorGraph(s.GetValueOrDefault("supervisorconf") ?? []);
        }
    }

    private static bool Matches(string search, Item item)
    {
        var text = search.Trim();
        return text.Length == 0 || new[] { item.Name, item.Info, item.State, item.Group }
            .Any(v => v.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private bool ShowContainer(Item c) => Pass(_containerFilter, c.Brush) && Matches(ContainerSearch, c);
    /// <summary>Filter values: all | active (green) | inactive (anything not green) | problem (red or yellow).</summary>
    private static bool Pass(string filter, Brush brush) => filter switch
    {
        "active" => ReferenceEquals(brush, Palette.Ok),
        "inactive" => !ReferenceEquals(brush, Palette.Ok),
        "problem" => ReferenceEquals(brush, Palette.Bad) || ReferenceEquals(brush, Palette.Warn),
        _ => true,
    };

    /// <summary>A filter chip was selected: GroupName names the section, Tag holds the filter value.</summary>
    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string value } chip) return;
        switch (chip.GroupName)
        {
            case "services": _serviceFilter = value; break;
            case "programs": _programFilter = value; break;
            case "containers": _containerFilter = value; break;
        }

        // Re-apply the last probe result so the lists change at once, without asking WSL again.
        if (_lastSections is not { } sections) return;
        ApplyServices(sections);
        ApplyDocker(sections, _lastDockerText);
        ApplySupervisor(sections.GetValueOrDefault("supervisor") ?? []);
        ApplySupervisorGraph(sections.GetValueOrDefault("supervisorconf") ?? []);
    }
    public ObservableCollection<DiskUsage> Disks { get; } = [];

    private List<(string Title, string Path, double Megabytes)> _virtualDisks = [];
    private DateTime _virtualDisksAt;

    /// <summary>The .vhdx files of WSL and Docker Desktop; re-read once a minute (registry + file sizes).</summary>
    private List<(string Title, string Path, double Megabytes)> VirtualDisksNow()
    {
        if (DemoMode) return Demo.VirtualDisks;
        if (DateTime.UtcNow - _virtualDisksAt > TimeSpan.FromMinutes(1))
        {
            _virtualDisks = FindVirtualDisks();
            _virtualDisksAt = DateTime.UtcNow;
        }
        return _virtualDisks;
    }

    /// <summary>
    /// Lines "mount size used" in bytes: "/" plus the Windows drives mounted under /mnt.
    /// "/" is not a real drive: it is the distro's ext4.vhdx, a file on one of the Windows drives. Its size is
    /// only the limit the file may grow to; in practice it can grow only while that Windows drive has room.
    /// So the WSL disk is shown against the space it can really use, and the drive that holds the file says so,
    /// instead of both looking like two independent disks.
    /// </summary>
    private void ApplyDisks(List<string> lines)
    {
        var gb = T("ГБ", "GB");
        static double Gb(double bytes) => bytes / 1073741824;

        var entries = new List<(string Mount, double Size, double Used)>();
        foreach (var line in lines)
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // df reports "/" again for every /mnt/x folder that is not a mounted drive.
            if (p.Length != 3 || entries.Any(e => e.Mount == p[0])) continue;
            if (!double.TryParse(p[1], out var size) || !double.TryParse(p[2], out var used) || size <= 0) continue;
            entries.Add((p[0], size, used));
        }

        // Which Windows drive holds which virtual disk ("/mnt/c" → its .vhdx files).
        var vdisks = VirtualDisksNow();
        static string MountOf(string windowsPath) =>
            windowsPath.Length > 2 && windowsPath[1] == ':' ? "/mnt/" + char.ToLowerInvariant(windowsPath[0]) : "";
        var distro = SelectedDistro ?? "";
        var own = vdisks.FirstOrDefault(v => v.Title.Contains($"· {distro} ("));
        if (own.Path == null && DemoMode) own = vdisks.FirstOrDefault(v => v.Title.StartsWith("WSL"));

        var shown = new List<DiskUsage>();
        var windowsHeaderDone = false;
        foreach (var (mount, size, used) in entries)
        {
            string title, text, note, header = "", limit = "";
            double percent;
            if (mount == "/")
            {
                // Room left = what the virtual disk may still grow by, but never more than the free space of its drive.
                var room = size - used;
                var host = own.Path != null ? entries.FirstOrDefault(e => e.Mount == MountOf(own.Path)) : default;
                var limitedBy = "";
                if (host.Mount != null && host.Size - host.Used < room)
                {
                    room = host.Size - host.Used;
                    limitedBy = host.Mount;
                }
                limit = limitedBy;
                var capacity = used + Math.Max(room, 0);
                percent = used / capacity * 100;
                title = T($"{distro} (/) · виртуальный диск", $"{distro} (/) · virtual disk");
                text = $"{Gb(used):0.0} / {Gb(capacity):0.0} {gb}";
                header = T("WSL", "WSL");
                note = own.Path != null
                    ? T($"файл {System.IO.Path.GetFileName(own.Path)} на {char.ToUpperInvariant(own.Path[0])}: — {own.Megabytes / 1024:0.0} {gb}; " +
                        $"может вырасти до {Gb(size):0} {gb}, но не больше, чем свободно на {char.ToUpperInvariant(own.Path[0])}:",
                        $"file {System.IO.Path.GetFileName(own.Path)} on {char.ToUpperInvariant(own.Path[0])}: — {own.Megabytes / 1024:0.0} {gb}; " +
                        $"may grow to {Gb(size):0} {gb}, but not beyond the free space of {char.ToUpperInvariant(own.Path[0])}:")
                    : T($"может вырасти до {Gb(size):0} {gb}", $"may grow to {Gb(size):0} {gb}");
            }
            else
            {
                var letter = mount.StartsWith("/mnt/") && mount.Length == 6 ? char.ToUpperInvariant(mount[5]) + ":" : mount;
                percent = used / size * 100;
                title = T($"Диск {letter} ({mount})", $"Drive {letter} ({mount})");
                text = $"{Gb(used):0.0} / {Gb(size):0.0} {gb}";
                if (!windowsHeaderDone) header = T("ДИСКИ WINDOWS", "WINDOWS DRIVES");
                windowsHeaderDone = true;
                // The space of the virtual disks is already counted in "used" here: say so, it is the same bytes.
                var held = vdisks.Where(v => MountOf(v.Path) == mount && v.Megabytes >= 512).ToList(); // skip tiny service disks
                note = held.Count == 0 ? ""
                    : T("в том числе диски WSL / Docker: ", "includes WSL / Docker disks: ")
                      + string.Join(", ", held.Select(v => $"{ShortDiskName(v.Title)} {v.Megabytes / 1024:0.0} {gb}"));
            }

            var disk = Disks.FirstOrDefault(d => d.Name == mount && d.Title == title)
                       ?? new DiskUsage { Name = mount, Title = title };
            disk.Percent = percent;
            disk.Text = text;
            disk.Header = header;
            disk.Note = note;
            disk.LimitedBy = limit;
            shown.Add(disk);
        }

        // Rebuild only when the set or order changed; otherwise the bound objects were updated in place.
        if (!Disks.SequenceEqual(shown))
        {
            Disks.Clear();
            foreach (var disk in shown) Disks.Add(disk);
        }
    }

    /// <summary>"WSL · Ubuntu (ext4.vhdx)" → "Ubuntu"; "Docker Desktop (docker_data.vhdx)" → "Docker Desktop".</summary>
    private static string ShortDiskName(string title)
    {
        var name = title.StartsWith("WSL · ") ? title[6..] : title;
        var bracket = name.IndexOf(" (", StringComparison.Ordinal);
        return bracket > 0 ? name[..bracket] : name;
    }

    /// <summary>Groups containers by compose project; groups with running containers go first, "no project" last.</summary>
    private void SyncContainerGroups(List<Item> containers, Dictionary<string, ContainerUsage> usage)
    {
        // Counters use all containers of a group; a group with nothing left after filtering is hidden.
        var groups = containers.GroupBy(c => c.Group).Where(g => g.Any(c => ShowContainer(c)))
            .OrderBy(g => g.Key.Length == 0)
            .ThenBy(g => g.All(c => c.State != "running"))
            .ThenBy(g => g.Key)
            .ToList();

        for (var i = ContainerGroups.Count - 1; i >= 0; i--)
            if (groups.All(g => g.Key != ContainerGroups[i].Name))
                ContainerGroups.RemoveAt(i);

        for (var i = 0; i < groups.Count; i++)
        {
            var source = groups[i];
            var group = ContainerGroups.FirstOrDefault(g => g.Name == source.Key);
            if (group == null)
            {
                // Groups start collapsed; the user expands the ones they need.
                group = new ContainerGroup { Name = source.Key };
                ContainerGroups.Insert(Math.Min(i, ContainerGroups.Count), group);
            }
            else if (ContainerGroups.IndexOf(group) != i)
            {
                ContainerGroups.Move(ContainerGroups.IndexOf(group), i);
            }

            var total = source.Count();
            var running = source.Count(c => c.State == "running");
            group.Title = source.Key.Length > 0 ? source.Key : T("Без проекта", "No project");
            group.Summary = T($"запущено {running} из {total}", $"{running} of {total} running") + GroupUsage(source, usage);
            group.Brush = running == total ? Palette.Ok : running > 0 ? Palette.Warn : Palette.Off;
            if (ContainerSearch.Trim().Length > 0) group.IsOpen = true; // show what the search found

            // Where "docker compose up" was run: inside the WSL file system, on a Windows
            // drive mounted into WSL (/mnt/c/...), or from Windows itself (C:\...).
            var dir = source.Select(c => c.WorkDir).FirstOrDefault(d => d.Length > 0) ?? "";
            group.Path = dir;
            if (dir.Length == 0)
            {
                group.Origin = "";
            }
            else if (dir.StartsWith("/mnt/") && dir.Length > 6 && dir[6] == '/')
            {
                group.Origin = T("WSL · диск Windows", "WSL · Windows drive");
                group.OriginBrush = Palette.Windows;
            }
            else if (dir.StartsWith('/'))
            {
                group.Origin = "WSL";
                group.OriginBrush = Palette.Wsl;
            }
            else
            {
                group.Origin = "Windows";
                group.OriginBrush = Palette.Windows;
            }
            Sync(group.Items, source.Where(c => ShowContainer(c)).OrderBy(c => c.State != "running").ThenBy(c => c.Name).ToList());
        }
    }

    private void GroupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ContainerGroup group }) group.IsOpen = !group.IsOpen;
    }

    private async void Group_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ContainerGroup group, Tag: string action }) return;
        if (!SafeName.IsMatch(group.Name))
        {
            Log(T("Недопустимое имя: ", "Invalid name: ") + group.Name);
            return;
        }
        var command = $"docker compose -p {group.Name} {action}";
        await RunInDistroAsync("sudo " + command, command);
    }

    private void ApplySupervisor(List<string> lines)
    {
        var programs = new List<Item>();
        var installed = lines.FirstOrDefault() == "installed=1";
        var body = lines.Skip(1).ToList();

        foreach (var line in body)
        {
            var m = SupervisorLine.Match(line);
            if (!m.Success) continue;
            var state = m.Groups[2].Value;
            programs.Add(new Item
            {
                Name = m.Groups[1].Value,
                Kind = "supervisor",
                State = state,
                Info = m.Groups[3].Value.Trim(),
                Brush = state switch
                {
                    "RUNNING" => Palette.Ok,
                    "STARTING" or "STOPPING" or "BACKOFF" => Palette.Warn,
                    "FATAL" or "EXITED" or "UNKNOWN" => Palette.Bad,
                    _ => Palette.Off,
                },
            });
        }

        var running = programs.Count(p => p.State == "RUNNING");
        if (!installed)
        {
            SupervisorBrush = Palette.Off;
            SupervisorText = T("Не установлен", "Not installed");
            SupervisorDetail = "";
        }
        else if (programs.Count > 0)
        {
            var bad = programs.Count(p => ReferenceEquals(p.Brush, Palette.Bad));
            SupervisorBrush = bad > 0 ? Palette.Bad : running == programs.Count ? Palette.Ok : Palette.Warn;
            SupervisorText = bad > 0 ? T("Есть ошибки", "Has errors")
                : running == programs.Count ? T("Работает", "Running") : T("Частично", "Partially");
            SupervisorDetail = T($"Программ запущено {running} из {programs.Count}", $"{running} of {programs.Count} programs running")
                               + (bad > 0 ? T($" · с ошибкой: {bad}", $" · failed: {bad}") : "");
        }
        else if (body.Count == 0)
        {
            SupervisorBrush = Palette.Ok;
            SupervisorText = T("Работает", "Running");
            SupervisorDetail = T("Программ не настроено.", "No programs configured.");
        }
        else
        {
            // supervisorctl could not connect to supervisord
            SupervisorBrush = Palette.Bad;
            SupervisorText = T("Не отвечает", "Not responding");
            SupervisorDetail = string.Join(" ", body).Trim();
        }

        ProgramsHeader = T("Supervisor — программы", "Supervisor — programs")
                         + (programs.Count == 0 ? "" : T($" (запущено {running} из {programs.Count})", $" ({running} of {programs.Count} running)"));
        _allPrograms = programs;
        Sync(Programs, programs.Where(p => Pass(_programFilter, p.Brush) && Matches(ProgramSearch, p)).ToList());
    }

    /// <summary>Updates the collection in place so the list does not flicker or lose its scroll position.</summary>
    private static void Sync(ObservableCollection<Item> target, List<Item> source)
    {
        for (var i = target.Count - 1; i >= 0; i--)
            if (source.All(s => s.Name != target[i].Name))
                target.RemoveAt(i);

        for (var i = 0; i < source.Count; i++)
        {
            var existing = target.FirstOrDefault(t => t.Name == source[i].Name);
            if (existing == null)
            {
                target.Insert(Math.Min(i, target.Count), source[i]);
            }
            else
            {
                existing.State = source[i].State;
                existing.Info = source[i].Info;
                existing.Brush = source[i].Brush;
                existing.Version = source[i].Version;
                existing.Note = source[i].Note;
                existing.Flags = source[i].Flags;
            }
        }
    }

    // ---------- Collapsible sections ----------

    /// <summary>Smoothly expands/collapses a section: the height changes gradually, so scrolling does not jump.</summary>
    private void Section_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FrameworkElement body } header) return;

        var open = _openSections.Add(body);
        if (!open) _openSections.Remove(body);

        var duration = TimeSpan.FromMilliseconds(open ? 260 : 320);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        if (body.LayoutTransform is not ScaleTransform { IsFrozen: false } scale)
        {
            scale = new ScaleTransform(1, open ? 0 : 1);
            body.LayoutTransform = scale;
        }
        var grow = new DoubleAnimation(open ? 1 : 0, duration) { EasingFunction = ease };
        // Scroll an expanded section into view, otherwise the lower ones open off-screen.
        if (open) grow.Completed += (_, _) => body.BringIntoView();
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        body.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 1 : 0, duration) { EasingFunction = ease });

        if (header.Content is Panel { Children: [TextBlock chevron, ..] })
        {
            if (chevron.RenderTransform is not RotateTransform { IsFrozen: false } rotate)
            {
                rotate = new RotateTransform(open ? 0 : 180);
                chevron.RenderTransform = rotate;
            }
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 180 : 0, duration) { EasingFunction = ease });
        }
    }

    // ---------- Settings ----------

    private static readonly string[] BoolChoices = ["", "true", "false"];
    private Dictionary<string, string> _wslLoaded = new();

    public ObservableCollection<WslOption> WslOptions { get; } = [];

    /// <summary>Popular .wslconfig options: always shown, even when not set in the file.</summary>
    private List<WslOption> BuildWslOptions() =>
    [
        new() { Section = "wsl2", Key = "memory", Check = "size",
            Hint = T("Лимит оперативной памяти, например 8GB", "RAM limit, e.g. 8GB") },
        new() { Section = "wsl2", Key = "processors", Check = "int",
            Hint = T("Сколько ядер процессора отдать WSL", "Number of CPU cores given to WSL") },
        new() { Section = "wsl2", Key = "swap", Check = "size",
            Hint = T("Размер swap, например 4GB; 0 — выключить", "Swap size, e.g. 4GB; 0 disables it") },
        new() { Section = "wsl2", Key = "defaultVhdSize", Check = "size",
            Hint = T("Максимальный размер диска новых дистрибутивов", "Maximum disk size for new distros") },
        new() { Section = "wsl2", Key = "networkingMode", Choices = ["", "NAT", "mirrored", "virtioproxy"],
            Hint = T("Режим сети; mirrored — те же адреса и localhost, что в Windows", "Network mode; mirrored shares Windows addresses and localhost") },
        new() { Section = "wsl2", Key = "localhostForwarding", Choices = BoolChoices,
            Hint = T("Порты WSL доступны в Windows через localhost", "WSL ports reachable from Windows via localhost") },
        new() { Section = "wsl2", Key = "dnsTunneling", Choices = BoolChoices,
            Hint = T("DNS-запросы через Windows (помогает при VPN)", "DNS requests go through Windows (helps with VPN)") },
        new() { Section = "wsl2", Key = "firewall", Choices = BoolChoices,
            Hint = T("Правила брандмауэра Windows действуют на WSL", "Windows Firewall rules apply to WSL") },
        new() { Section = "wsl2", Key = "autoProxy", Choices = BoolChoices,
            Hint = T("Брать настройки HTTP-прокси из Windows", "Use the HTTP proxy settings from Windows") },
        new() { Section = "wsl2", Key = "guiApplications", Choices = BoolChoices,
            Hint = T("Поддержка графических Linux-приложений (WSLg)", "Support for Linux GUI apps (WSLg)") },
        new() { Section = "wsl2", Key = "nestedVirtualization", Choices = BoolChoices,
            Hint = T("Вложенная виртуализация (KVM внутри WSL)", "Nested virtualization (KVM inside WSL)") },
        new() { Section = "wsl2", Key = "vmIdleTimeout", Check = "int",
            Hint = T("Через сколько мс простоя выключать виртуальную машину", "Idle time in ms before the VM shuts down") },
        new() { Section = "wsl2", Key = "kernelCommandLine",
            Hint = T("Дополнительные параметры ядра Linux", "Extra Linux kernel command line arguments") },
        new() { Section = "experimental", Key = "autoMemoryReclaim", Choices = ["", "disabled", "gradual", "dropcache"],
            Hint = T("Возвращать Windows неиспользуемую память WSL", "Return unused WSL memory back to Windows") },
        new() { Section = "experimental", Key = "sparseVhd", Choices = BoolChoices,
            Hint = T("Диск WSL автоматически сжимается при освобождении места", "WSL disk shrinks automatically when space is freed") },
    ];

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        // Always show what is actually saved right now.
        CfgStatus = "";
        CfgStartScript = _settings.StartScript;
        CfgStopScript = _settings.StopScript;
        CfgRefreshSeconds = _settings.RefreshSeconds.ToString();
        CfgAutoStart = _settings.AutoStartWsl;
        CfgAutoRefresh = AutoRefresh;
        CfgMinimizeToTray = _settings.MinimizeToTray;
        CfgNotifications = _settings.Notifications;
        CfgStartWithWindows = IsStartWithWindows();
        LoadWslConfigFields();
        new SettingsWindow(this).ShowDialog();
    }

    private void LoadWslConfigFields()
    {
        var options = BuildWslOptions();
        try
        {
            var cfg = WslConfig.Read();
            foreach (var option in options)
            {
                var value = cfg.GetValueOrDefault(option.Id) ?? "";
                if (option.Choices != null)
                {
                    // Map the file value to one of the choices; an unknown value is added as is.
                    var match = option.Choices.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase));
                    if (match == null) option.Choices = [.. option.Choices, value];
                    else value = match;
                }
                option.Value = value;
            }

            var known = options.Select(o => o.Id).ToHashSet();
            var rest = cfg.Where(kv => !known.Contains(kv.Key)).Select(kv => $"{kv.Key}={kv.Value}").ToList();
            WslCfgCurrent = rest.Count == 0 ? "" : T("Также в файле: ", "Also in the file: ") + string.Join(", ", rest);
        }
        catch (Exception ex)
        {
            CfgStatus = "✗ .wslconfig: " + ex.Message;
        }

        WslOptions.Clear();
        foreach (var option in options) WslOptions.Add(option);
        _wslLoaded = options.ToDictionary(o => o.Id, o => o.Value);
    }

    /// <summary>Validates and saves everything from the settings dialog. false = there is an error, the dialog stays open.</summary>
    public bool SaveSettings()
    {
        var start = CfgStartScript.Trim();
        var stop = CfgStopScript.Trim();
        if (start.Length == 0 || stop.Length == 0 || start.Contains('\'') || stop.Contains('\''))
        {
            CfgStatus = T("✗ Укажите пути к скриптам (без апострофов).", "✗ Enter script paths (no apostrophes).");
            return false;
        }
        if (!int.TryParse(CfgRefreshSeconds.Trim(), out var seconds) || seconds < 2 || seconds > 3600)
        {
            CfgStatus = T("✗ Интервал — число от 2 до 3600.", "✗ Interval must be a number from 2 to 3600.");
            return false;
        }

        var size = new Regex(@"^\d+\s*(GB|MB|KB|B)?$", RegexOptions.IgnoreCase);
        foreach (var option in WslOptions)
        {
            var value = (option.Value ?? "").Trim();
            if (value.Length == 0) continue;
            if (option.Check == "size" && !size.IsMatch(value))
            {
                CfgStatus = T($"✗ {option.Key}: размер в виде 8GB или 512MB.", $"✗ {option.Key}: size must look like 8GB or 512MB.");
                return false;
            }
            if (option.Check == "int" && (!long.TryParse(value, out var number) || number < 0))
            {
                CfgStatus = T($"✗ {option.Key}: нужно целое число.", $"✗ {option.Key}: a whole number is required.");
                return false;
            }
            if (option.Key == "processors" && (int.Parse(value) < 1 || int.Parse(value) > Environment.ProcessorCount))
            {
                CfgStatus = T($"✗ processors: от 1 до {Environment.ProcessorCount}.", $"✗ processors: from 1 to {Environment.ProcessorCount}.");
                return false;
            }
        }

        // Only the options that really changed are written to .wslconfig.
        var changed = WslOptions
            .Where(o => (o.Value ?? "").Trim() != _wslLoaded.GetValueOrDefault(o.Id, ""))
            .Select(o => (o.Section, o.Key, Value: (o.Value ?? "").Trim()))
            .ToList();
        if (changed.Count > 0)
        {
            try
            {
                WslConfig.Write(changed);
            }
            catch (Exception ex)
            {
                CfgStatus = "✗ .wslconfig: " + ex.Message;
                return false;
            }
        }

        _settings.StartScript = start;
        _settings.StopScript = stop;
        _settings.RefreshSeconds = seconds;
        _settings.AutoStartWsl = CfgAutoStart;
        AutoRefresh = CfgAutoRefresh; // the property stores the setting itself
        _settings.MinimizeToTray = CfgMinimizeToTray;
        _settings.Notifications = CfgNotifications;
        if (CfgStartWithWindows != IsStartWithWindows()) SetStartWithWindows(CfgStartWithWindows);
        _settings.Save();

        // App settings are applied immediately, without a restart.
        StartScriptHint = "sh " + start;
        StopScriptHint = "sh " + stop;
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        _lastTick = DateTime.UtcNow; // changing the interval restarts the timer

        if (changed.Count > 0)
            Log(T("В .wslconfig изменено: ", ".wslconfig changed: ")
                + string.Join(", ", changed.Select(c => c.Value.Length == 0 ? $"{c.Key} → " + T("по умолчанию", "default") : $"{c.Key}={c.Value}"))
                + T(". Применится после «Перезапустить WSL».", ". Applies after “Restart WSL”."));
        return true;
    }

    // ---------- Actions ----------

    private void Log(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        LogPanel.Visibility = Visibility.Visible; // the log is hidden while empty
        if (LogBox.Text.Length > 200_000) LogBox.Text = LogBox.Text[^100_000..];
        LogBox.AppendText(text.TrimEnd() + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    private void LogResult(RunResult r)
    {
        Log(r.Output);
        Log(r.TimedOut ? T("⏱ таймаут — команда не завершилась", "⏱ timeout — the command did not finish")
            : r.ExitCode == 0 ? T("✓ готово", "✓ done")
            : T($"✗ код выхода {r.ExitCode}", $"✗ exit code {r.ExitCode}"));
        LogBox.AppendText(Environment.NewLine);
    }

    /// <summary>Runs the work under a lock (one command at a time) and then refreshes the dashboard.</summary>
    private async Task RunExclusiveAsync(string title, Func<Task<RunResult>> work)
    {
        if (DemoMode)
        {
            // Demo mode runs nothing: it only shows what would have been executed.
            Log($"[{DateTime.Now:HH:mm:ss}] $ {title}");
            Log(T("◌ демо-режим: команда не выполнялась", "◌ demo mode: the command was not executed"));
            LogBox.AppendText(Environment.NewLine);
            return;
        }

        await _actionGate.WaitAsync();
        IsBusy = true;
        try
        {
            Log($"[{DateTime.Now:HH:mm:ss}] $ {title}");
            LogResult(await work());
        }
        catch (Exception ex)
        {
            Log("✗ " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            _actionGate.Release();
        }
        RestartCountdown(); // the refresh right after a command counts as a fresh start too
        await RefreshAsync(afterAction: true);
    }

    private Task RunInDistroAsync(string title, string script)
    {
        var distro = SelectedDistro;
        if (distro == null)
        {
            Log(T("Дистрибутив не выбран.", "No distro selected."));
            return Task.CompletedTask;
        }
        return RunExclusiveAsync(title,
            () => Wsl.RunRootAsync(distro, "export SYSTEMD_PAGER=cat\n" + script + " </dev/null 2>&1", ActionTimeoutMs));
    }

    private async void Item_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Item item, Tag: string action }) return;
        if (!SafeName.IsMatch(item.Name))
        {
            Log(T("Недопустимое имя: ", "Invalid name: ") + item.Name);
            return;
        }

        var command = item.Kind switch
        {
            "supervisor" => $"supervisorctl {action} {item.Name}",
            "container" => $"docker {action} {item.Name}",
            // Forget the failure: the service turns from red "failed" into plain "inactive".
            _ when action == "reset-failed" => $"systemctl reset-failed {item.Name}",
            // Do not start at boot any more, and forget the current failure.
            _ when action == "disable" => $"systemctl disable {item.Name} && systemctl reset-failed {item.Name}",
            // A broken config must not take nginx down: test it before restart / reload / start.
            _ when item.Name == "nginx" && action is "restart" or "reload" or "start" => $"nginx -t && service nginx {action}",
            _ => $"service {item.Name} {action}",
        };

        if (action == "disable" && !Confirm(
                T($"Отключить автозапуск сервиса {item.Name}?\n\nОн перестанет запускаться при старте WSL и больше не будет отмечаться как сбой. Вернуть: sudo systemctl enable {item.Name}",
                  $"Disable autostart of {item.Name}?\n\nIt will no longer start with WSL and will stop showing up as a failure. To undo: sudo systemctl enable {item.Name}")))
            return;

        // Immediate feedback: the row shows that the command is running until the next probe replaces it.
        if (!DemoMode && action is "start" or "stop" or "restart" or "reload")
        {
            item.State = T($"{action}…", $"{action}…");
            item.Brush = Palette.Warn;
        }
        await RunInDistroAsync("sudo " + command, command);
    }

    private async void Raw_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string command }) return;
        await RunInDistroAsync("sudo " + command, command);
        // A fresh package index changes the update warnings of the packages section.
        if (command.StartsWith("apt-get update") && !DemoMode && SelectedDistro is { } distro) MaybeLoadVersions(distro, force: true);
    }

    private async void StartServer_Click(object sender, RoutedEventArgs e) => await RunServerScriptAsync(_settings.StartScript);

    private async void StopServer_Click(object sender, RoutedEventArgs e) => await RunServerScriptAsync(_settings.StopScript);

    private async Task RunServerScriptAsync(string script)
    {
        var distro = SelectedDistro;
        if (distro == null || script.Contains('\''))
        {
            Log(T("Не выбран дистрибутив или недопустимый путь к скрипту.", "No distro selected or invalid script path."));
            return;
        }

        await RunExclusiveAsync("sh " + script, async () =>
        {
            if (_home == null)
            {
                // Home directory of the default user: the scripts live in ~/bin.
                var home = await Wsl.RunUserAsync(distro, "echo \"$HOME\"", ProbeTimeoutMs);
                var path = home.Output.Trim();
                if (!home.Ok || !path.StartsWith('/') || path.Contains('\''))
                    return home with { Output = T("Не удалось определить домашнюю папку: ", "Could not detect the home directory: ") + home.Output };
                _home = path;
            }

            // As root: sudo inside the script will not ask for a password.
            return await Wsl.RunRootAsync(distro, $"cd '{_home}' && bash '{script}' </dev/null 2>&1", ActionTimeoutMs);
        });
    }

    private async void StartDistro_Click(object sender, RoutedEventArgs e)
    {
        var distro = SelectedDistro;
        if (distro == null) return;
        await RunExclusiveAsync($"wsl -d {distro}", () => Wsl.RunAsync(["-d", distro, "-e", "true"], null, ActionTimeoutMs));
    }

    private async void ShutdownWsl_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm(T("Выключить WSL (wsl --shutdown)?\n\nБудут остановлены все дистрибутивы, включая Docker Desktop.",
                       "Shut down WSL (wsl --shutdown)?\n\nAll distros will be stopped, including Docker Desktop."))) return;
        await RunExclusiveAsync("wsl --shutdown", () => Wsl.RunAsync(["--shutdown"], null, ActionTimeoutMs));
    }

    private async void RestartWsl_Click(object sender, RoutedEventArgs e)
    {
        var distro = SelectedDistro;
        if (distro == null) return;
        if (!Confirm(T($"Перезапустить WSL?\n\nБудет выполнено «wsl --shutdown» (остановятся все дистрибутивы, включая Docker Desktop), затем снова запущен {distro}.",
                       $"Restart WSL?\n\n“wsl --shutdown” will run (all distros stop, including Docker Desktop), then {distro} is started again."))) return;

        await RunExclusiveAsync("wsl --shutdown", () => Wsl.RunAsync(["--shutdown"], null, ActionTimeoutMs));
        await RunExclusiveAsync($"wsl -d {distro}", () => Wsl.RunAsync(["-d", distro, "-e", "true"], null, ActionTimeoutMs));
    }

    private bool Confirm(string text) =>
        MessageBox.Show(this, text, "WSL Dashboard", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        // Re-reads the data of the open page, including what is normally cached for minutes
        // (package versions, the background probe). The button itself shows the progress.
        if (!RefreshEnabled) return;
        RefreshEnabled = false;
        RestartCountdown(); // a manual refresh starts the wait for the automatic one from zero
        var page = SelectedNav?.Key ?? "overview";
        RefreshText = T("⟳  Обновляется…", "⟳  Refreshing…");
        try
        {
            await RefreshAsync(afterAction: true);
            if (!DemoMode && SelectedDistro is { } distro)
            {
                var loads = new List<Task>();
                // Package versions: their page, and the overview that counts them.
                if (page is "packages" or "services" or "overview" && !_versionsLoading)
                    loads.Add(LoadVersionsAsync(distro));
                // Background probe: its own pages; folder sizes only when the disk page asks for them.
                if (page is "databases" or "projects" or "cron" or "processes" or "disk" or "overview" or "nginx" && !_insightsLoading)
                    loads.Add(LoadInsightsAsync(distro, forceHeavy: page == "disk"));
                if (page is "nginx" or "overview")
                {
                    _healthAt = default; // ask every site again
                    loads.Add(CheckSitesAsync());
                }
                await Task.WhenAll(loads);
            }
            UpdatedText = T("обновлено ", "updated ") + DateTime.Now.ToString("HH:mm:ss");
            RestartCountdown(); // and again once everything has arrived: the full interval lies ahead
            RefreshText = T("✓  Обновлено", "✓  Updated");
            await Task.Delay(1500);
        }
        finally
        {
            RefreshText = L["Refresh"];
            RefreshEnabled = true;
        }
    }

    // ---------- Countdown to the next automatic refresh ----------

    private DateTime _lastTick = DateTime.UtcNow;
    private readonly DispatcherTimer _countdown = new() { Interval = TimeSpan.FromMilliseconds(200) };

    /// <summary>0–100: how much of the wait for the next automatic refresh has passed.</summary>
    public double NextRefreshProgress { get => Get(0d); set => Set(value); }
    public string NextRefreshText { get => Get(""); set => Set(value); }

    /// <summary>Restarts the automatic refresh timer, so the next tick comes a full interval from now.</summary>
    private void RestartCountdown()
    {
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        _timer.Start();
        _lastTick = DateTime.UtcNow;
    }

    private void InitCountdown() => _countdown.Tick += (_, _) =>
    {
        if (!AutoRefresh)
        {
            NextRefreshProgress = 0;
            NextRefreshText = "";
            return;
        }
        var total = _timer.Interval.TotalSeconds;
        var passed = Math.Min(total, (DateTime.UtcNow - _lastTick).TotalSeconds);
        NextRefreshProgress = passed / total * 100;
        var left = (int)Math.Ceiling(total - passed);
        // Just the seconds left, then the refresh sign while the probe runs.
        NextRefreshText = _refreshing ? "⟳" : T($"{left} с", $"{left} s");
    };

    /// <summary>Text of the refresh button: its normal caption, "Refreshing…" or "Updated".</summary>
    public string RefreshText { get => Get(""); set => Set(value); }
    public bool RefreshEnabled { get => Get(true); set => Set(value); }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        LogBox.Clear();
        LogPanel.Visibility = Visibility.Collapsed;
    }
}
