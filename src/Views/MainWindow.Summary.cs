using System.Collections.ObjectModel;
using System.Windows.Media;

namespace WslDashboard.Views;

/// <summary>The summary card: one status line per area and the list of things that need attention.</summary>
public partial class MainWindow
{
    private const int MaxProblemsShown = 8;

    // Unfiltered data of the last refresh: the summary must not depend on the section filters.
    private List<Item> _allKeyServices = [];
    private List<Item> _allPrograms = [];

    public ObservableCollection<Item> Summary { get; } = [];
    public ObservableCollection<Item> Problems { get; } = [];
    public string ProblemsHeader { get => Get(""); set => Set(value); }
    public Brush ProblemsBrush { get => Get(Palette.Off); set => Set(value); }

    private static bool Is(Item item, Brush brush) => ReferenceEquals(item.Brush, brush);

    /// <summary>
    /// Builds the summary; if that itself fails, the menu still reflects the broken areas.
    /// Called instead of <see cref="UpdateSummary"/> from the refresh code.
    /// </summary>
    private void SafeSummary()
    {
        Safe("summary", UpdateSummary);
        if (_areaErrors.ContainsKey("summary")) RefreshNavigation();
    }

    public bool HasDismissed { get => Get(false); set => Set(value); }
    public string DismissedText { get => Get(""); set => Set(value); }

    /// <summary>"Do not show any more" on a line of the attention list: remembered in the settings file.</summary>
    private void DismissProblem_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.FrameworkElement { DataContext: Item { Group.Length: > 0 } problem }) return;
        if (DemoMode) return; // made-up problems are not worth remembering
        if (!_settings.MutedProblems.Contains(problem.Group)) _settings.MutedProblems.Add(problem.Group);
        _settings.Save();
        UpdateSummary();
    }

    /// <summary>Brings every dismissed problem back.</summary>
    private void RestoreProblems_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        _settings.MutedProblems.Clear();
        _settings.Save();
        ShowDismissed = false;
        UpdateSummary();
    }

    /// <summary>Brings back one dismissed problem: the "Restore" button of a line in the dismissed list.</summary>
    private void RestoreProblem_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.FrameworkElement { DataContext: Item { Group.Length: > 0 } item }) return;
        _settings.MutedProblems.Remove(item.Group);
        _settings.Save();
        if (_settings.MutedProblems.Count == 0) ShowDismissed = false;
        UpdateSummary();
    }

    /// <summary>Opens or closes the list of dismissed problems under the attention list.</summary>
    private void ToggleDismissed_Click(object sender, System.Windows.RoutedEventArgs e) => ShowDismissed = !ShowDismissed;

    /// <summary>The dismissed problems, one line each, so a single one can be brought back.</summary>
    public ObservableCollection<Item> DismissedProblems { get; } = [];

    public bool ShowDismissed
    {
        get => Get(false);
        set { Set(value); ToggleDismissedText = value ? T("Скрыть список", "Hide list") : T("Показать", "Show"); }
    }

    public string ToggleDismissedText { get => Get(T("Показать", "Show")); set => Set(value); }

    /// <summary>
    /// Fills <see cref="DismissedProblems"/>. Only the keys are stored in the settings, so a problem that is
    /// present right now is shown with its current name and text; one that is gone is shown by its key.
    /// </summary>
    private void BuildDismissedList(List<string> muted, List<Item> problems)
    {
        ShowDismissed = ShowDismissed && muted.Count > 0; // also re-translates the toggle text after a language switch
        var list = new List<Item>();
        foreach (var key in muted)
        {
            var current = problems.FirstOrDefault(p => p.Group == key);
            list.Add(current != null
                ? new Item { Name = current.Name, Info = current.Info, Brush = current.Brush, Group = key, Kind = "dismissed" }
                : new Item
                {
                    // "disk:/mnt/d" and "error:cron" are internal keys; the part after the prefix is what the user saw.
                    Name = key.Contains(':') && (key.StartsWith("disk:") || key.StartsWith("error:")) ? key[(key.IndexOf(':') + 1)..] : key,
                    Info = T("сейчас не наблюдается", "not present now"),
                    Brush = Palette.Off, Group = key, Kind = "dismissed",
                });
        }

        // A plain rebuild: the list is short and changes only when a problem appears, goes away or is restored.
        var same = DismissedProblems.Count == list.Count
                   && DismissedProblems.Zip(list).All(p => p.First.Group == p.Second.Group && p.First.Info == p.Second.Info
                                                          && Is(p.First, p.Second.Brush));
        if (same) return;
        DismissedProblems.Clear();
        foreach (var item in list) DismissedProblems.Add(item);
    }

    private void UpdateSummary()
    {
        var rows = new List<Item>();
        var problems = new List<Item>();

        void Row(string key, string name, Brush brush, string state, string info)
        {
            // The same colour and short text go to the side menu; Kind = page key lets a click open that page.
            _areaStatus[key] = (brush, state.TrimEnd(' ', '·'));
            rows.Add(new Item { Name = name, Kind = key, Brush = brush, State = state, Info = info });
        }
        // Group holds a stable key of the problem: the user can dismiss a problem, and that key is remembered.
        void Problem(Brush brush, string name, string info, string kind = "problem", string? key = null) =>
            problems.Add(new Item { Name = name, Kind = kind, Brush = brush, Info = info, Group = key ?? name });

        // ----- Services -----
        var services = _allKeyServices;
        if (services.Count > 0)
        {
            var active = services.Count(s => Is(s, Palette.Ok));
            var failed = services.Where(s => Is(s, Palette.Bad)).ToList();
            var starting = services.Where(s => Is(s, Palette.Warn)).ToList();
            Row("services", T("Сервисы", "Services"),
                failed.Count > 0 ? Palette.Bad : starting.Count > 0 ? Palette.Warn : Palette.Ok,
                T($"{active} из {services.Count}", $"{active} of {services.Count}"),
                T("работают", "running") + (failed.Count > 0 ? T($" · с ошибкой: {failed.Count}", $" · failed: {failed.Count}") : ""));
            foreach (var s in failed) Problem(Palette.Bad, s.Name, T("сервис: ", "service: ") + s.State);
            foreach (var s in starting) Problem(Palette.Warn, s.Name, T("сервис: ", "service: ") + s.State);
        }

        // ----- Nginx: config, number of sites, how many of them answer -----
        if (_sites.Count > 0 || _nginxConfigBad)
        {
            var checkedSites = _sites.Select(s => (Site: s, Health: SiteHealth(s))).Where(x => x.Health != null).ToList();
            var answering = checkedSites.Count(x => ReferenceEquals(x.Health!.Value.Brush, Palette.Ok));
            var broken = checkedSites.Where(x => !ReferenceEquals(x.Health!.Value.Brush, Palette.Ok)).ToList();
            var worst = _nginxConfigBad || broken.Any(x => ReferenceEquals(x.Health!.Value.Brush, Palette.Bad)) ? Palette.Bad
                : broken.Count > 0 ? Palette.Warn : Palette.Ok;

            Row("nginx", "Nginx", worst,
                T($"сайтов: {_sites.Count}", $"{_sites.Count} sites"),
                (checkedSites.Count > 0 ? T($"отвечают {answering} из {checkedSites.Count}", $"{answering} of {checkedSites.Count} respond") + " · " : "")
                + (_nginxConfigBad ? T("ошибка в конфигурации", "configuration error") : T("конфигурация в порядке", "configuration valid")));

            if (_nginxConfigBad) Problem(Palette.Bad, "nginx", T("ошибка в конфигурации (nginx -t)", "configuration error (nginx -t)"));
            foreach (var x in broken)
                Problem(x.Health!.Value.Brush, x.Site.Names.FirstOrDefault(n => n != "_") ?? "localhost", x.Health.Value.Text);
        }

        // ----- Supervisor -----
        if (_allPrograms.Count > 0)
        {
            var running = _allPrograms.Count(p => Is(p, Palette.Ok));
            var bad = _allPrograms.Where(p => Is(p, Palette.Bad) || Is(p, Palette.Warn)).ToList();
            var stopped = _allPrograms.Count - running - bad.Count;
            Row("supervisor", "Supervisor",
                bad.Any(p => Is(p, Palette.Bad)) ? Palette.Bad : bad.Count > 0 ? Palette.Warn : stopped > 0 ? Palette.Warn : Palette.Ok,
                T($"{running} из {_allPrograms.Count}", $"{running} of {_allPrograms.Count}"),
                T("программ работают", "programs running")
                + (stopped > 0 ? T($" · остановлено: {stopped}", $" · stopped: {stopped}") : "")
                + (bad.Count > 0 ? T($" · с проблемами: {bad.Count}", $" · with problems: {bad.Count}") : ""));
            foreach (var p in bad) Problem(p.Brush, p.Name, "supervisor: " + p.State);
        }
        else
        {
            Row("supervisor", "Supervisor", SupervisorBrush, SupervisorText, SupervisorDetail);
        }

        // ----- Docker: containers and compose projects -----
        if (Containers.Count > 0)
        {
            var running = Containers.Count(c => c.State == "running");
            var projects = Containers.Where(c => c.Group.Length > 0).GroupBy(c => c.Group).ToList();
            var projectsUp = projects.Count(g => g.Any(c => c.State == "running"));
            var bad = Containers.Where(c => c.State is "restarting" or "dead").ToList();
            Row("docker", "Docker", bad.Count > 0 ? Palette.Warn : DockerBrush,
                T($"{running} из {Containers.Count}", $"{running} of {Containers.Count}"),
                T("контейнеров работают", "containers running")
                + (projects.Count > 0 ? T($" · проектов запущено {projectsUp} из {projects.Count}", $" · {projectsUp} of {projects.Count} projects up") : ""));
            foreach (var c in bad)
                Problem(c.State == "dead" ? Palette.Bad : Palette.Warn, c.Name, T("контейнер: ", "container: ") + c.State);
        }
        else
        {
            Row("docker", "Docker", DockerBrush, DockerText, DockerDetail.Split('\n')[0]);
            if (ReferenceEquals(DockerBrush, Palette.Bad))
                Problem(Palette.Bad, "Docker", DockerText);
        }

        // ----- Ports -----
        if (Ports.Count > 0)
        {
            var closed = Ports.Count(p => Is(p, Palette.Warn));
            Row("ports", T("Порты", "Ports"), Palette.Ok,
                T($"слушается: {Ports.Count}", $"{Ports.Count} listening"),
                closed > 0 ? T($"· с Windows недоступно: {closed}", $"· not reachable from Windows: {closed}") : "");
        }

        // ----- Packages -----
        if (Packages.Count > 0)
        {
            var red = Packages.Where(p => Is(p, Palette.Bad)).ToList();
            var yellow = Packages.Count(p => Is(p, Palette.Warn));
            Row("packages", T("Пакеты", "Packages"), red.Count > 0 ? Palette.Bad : yellow > 0 ? Palette.Warn : Palette.Ok,
                T($"всего {Packages.Count} ·", $"{Packages.Count} in total ·"),
                red.Count + yellow == 0 ? T("обновлений нет", "up to date")
                    : (red.Count > 0 ? T($"важных обновлений: {red.Count}", $"important updates: {red.Count}") : "")
                      + (red.Count > 0 && yellow > 0 ? " · " : "")
                      + (yellow > 0 ? T($"доступно обновлений: {yellow}", $"updates available: {yellow}") : ""));
            foreach (var p in red) Problem(Palette.Bad, p.Name + " " + p.State, p.Note, "note");
        }

        // ----- Databases: a running service that does not answer queries is a failure -----
        var engines = Databases.Where(d => !d.Name.Contains('›')).ToList();
        if (engines.Count > 0)
        {
            var dead = engines.Where(d => Is(d, Palette.Bad)).ToList();
            var busy = engines.Count(d => Is(d, Palette.Warn));
            Row("databases", T("Базы", "Databases"), dead.Count > 0 ? Palette.Bad : busy > 0 ? Palette.Warn : Palette.Ok,
                T($"{engines.Count - dead.Count} из {engines.Count}", $"{engines.Count - dead.Count} of {engines.Count}"),
                T("отвечают", "respond") + (busy > 0 ? T($" · с долгими запросами или почти без свободных соединений: {busy}", $" · with long queries or few free connections: {busy}") : ""));
            foreach (var d in dead) Problem(Palette.Bad, d.Name, T("не отвечает на запросы", "does not answer queries"));
        }

        // ----- Projects: errors in application logs and stuck queues -----
        if (ProjectItems.Count > 0)
        {
            // Grey rows are ignored projects: they are not a problem.
            var noisy = ProjectItems.Where(p => Is(p, Palette.Bad) || Is(p, Palette.Warn)).ToList();
            Row("projects", T("Проекты", "Projects"),
                noisy.Any(p => Is(p, Palette.Bad)) ? Palette.Bad : noisy.Count > 0 ? Palette.Warn : Palette.Ok,
                ProjectItems.Count.ToString(),
                noisy.Count == 0 ? T("· ошибок в логах за час нет", "· no log errors in the last hour")
                    : T($"· с ошибками или застрявшими очередями: {noisy.Count}", $"· with errors or stuck queues: {noisy.Count}"));
            foreach (var p in noisy)
                Problem(p.Brush, System.IO.Path.GetFileName(p.Name), p.Note.Length > 0 ? p.Note : p.State, "note");
        }

        // ----- SSL certificates that expired or are about to -----
        foreach (var site in _sites)
            if (CertInfo(site) is { } cert && !ReferenceEquals(cert.Brush, Palette.Off))
                Problem(cert.Brush, site.Names.FirstOrDefault(n => n != "_") ?? "localhost", cert.Text, "note");

        // ----- Disks that are almost full -----
        // The WSL disk that is short of room only because its Windows drive is full is the same problem as that drive.
        var fullMounts = Disks.Where(d => d.Percent >= 90).Select(d => d.Name).ToHashSet();
        foreach (var disk in Disks.Where(d => d.Percent >= 90 && !fullMounts.Contains(d.LimitedBy)))
            Problem(disk.Percent >= 95 ? Palette.Bad : Palette.Warn, disk.Title,
                T($"заполнен на {disk.Percent:0} %", $"{disk.Percent:0} % full"), "note", "disk:" + disk.Name);

        // Areas whose data could not be processed: say so instead of silently showing stale numbers.
        foreach (var (area, error) in _areaErrors)
            Problem(Palette.Warn, T($"Раздел «{area}»", $"Area “{area}”"),
                T("не удалось обработать данные: ", "the data could not be processed: ") + error, "note", "error:" + area);

        // Problems the user has dismissed ("do not show any more") leave the list, the counter and the notifications.
        // (Demo data and README pictures ignore the list: it belongs to the user's real machine.)
        var muted = DemoMode ? [] : _settings.MutedProblems;
        BuildDismissedList(muted, problems);
        var dismissed = problems.RemoveAll(p => muted.Contains(p.Group));
        HasDismissed = muted.Count > 0;
        DismissedText = T($"Скрыто вами: {muted.Count}" + (dismissed > 0 ? $" (сейчас актуально: {dismissed})" : ""),
                          $"Dismissed by you: {muted.Count}" + (dismissed > 0 ? $" ({dismissed} still present)" : ""));

        Sync(Summary, rows);
        TrackProblems(problems);
        UpdateSiteTiles();

        var hidden = problems.Count - MaxProblemsShown;
        var shown = problems.OrderBy(p => Is(p, Palette.Bad) ? 0 : 1).Take(MaxProblemsShown).ToList();
        if (hidden > 0)
            shown.Add(new Item { Name = T($"и ещё {hidden}", $"and {hidden} more"), Kind = "problem", Brush = Palette.Off });

        // Problems have no stable identity (two can share a name), so the list is simply rebuilt when it changes.
        var same = Problems.Count == shown.Count
                   && Problems.Zip(shown).All(p => p.First.Name == p.Second.Name && p.First.Info == p.Second.Info && Is(p.First, p.Second.Brush));
        if (!same)
        {
            Problems.Clear();
            foreach (var p in shown) Problems.Add(p);
        }

        ProblemsBrush = problems.Count == 0 ? Palette.Ok : problems.Any(p => Is(p, Palette.Bad)) ? Palette.Bad : Palette.Warn;
        ProblemsHeader = problems.Count == 0
            ? T("✓ Всё в порядке", "✓ Everything is fine")
            : T($"Требуют внимания: {problems.Count}", $"Need attention: {problems.Count}");

        // Side menu: pages without a summary line still get a counter.
        _areaStatus["overview"] = (ProblemsBrush, problems.Count > 0 ? problems.Count.ToString() : "");
        _areaStatus["cron"] = (Palette.Off, CronJobs.Count > 0 ? CronJobs.Count.ToString() : "");
        _areaStatus["processes"] = (Processes.Any(p => Is(p, Palette.Warn)) ? Palette.Warn : Palette.Off, "");
        var fullDisks = Disks.Where(d => !muted.Contains("disk:" + d.Name)).ToList();
        _areaStatus["disk"] = (fullDisks.Any(d => d.Percent >= 95) ? Palette.Bad : fullDisks.Any(d => d.Percent >= 90) ? Palette.Warn : Palette.Off, "");
        _areaStatus["other"] = (Palette.Off, OtherServices.Count > 0 ? OtherServices.Count.ToString() : "");
        RefreshNavigation();
    }
}
