using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace WslDashboard.Views;

/// <summary>
/// Data of the slow background probe (<see cref="Insights"/>): processes, disk usage, databases, cron,
/// projects (queues and log errors), certificates — and the log viewer.
/// </summary>
public partial class MainWindow
{
    private static readonly Regex SafePath = new(@"^/[\w./\-]+$", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly string[] WebRootSuffixes = ["/public", "/dist", "/build", "/web", "/public_html"];

    private Dictionary<string, List<string>> _insights = new();
    private DateTime _insightsAt;
    private DateTime _heavyAt;
    private bool _insightsLoading;

    /// <summary>Certificate file → expiry date, for the nginx graph and the summary.</summary>
    private readonly Dictionary<string, DateTime> _certs = new();
    /// <summary>Log errors per project at the previous probe, to notice a sudden burst.</summary>
    private readonly Dictionary<string, int> _lastErrors = new();

    public ObservableCollection<Item> Processes { get; } = [];
    public ObservableCollection<Item> DockerStats { get; } = [];
    public ObservableCollection<Item> DiskItems { get; } = [];
    public ObservableCollection<Item> Databases { get; } = [];
    public ObservableCollection<Item> CronJobs { get; } = [];
    public ObservableCollection<Item> ProjectItems { get; } = [];

    public string ProcessesHeader { get => Get(""); set => Set(value); }
    public string DiskUsageHeader { get => Get(""); set => Set(value); }
    public string DatabasesHeader { get => Get(""); set => Set(value); }
    public string CronHeader { get => Get(""); set => Set(value); }
    public string ProjectsHeader { get => Get(""); set => Set(value); }
    public string DiskUsageNote { get => Get(""); set => Set(value); }
    public bool HasDockerStats { get => Get(false); set => Set(value); }

    // ---------- Loading ----------

    private void MaybeLoadInsights(string distro, bool force = false)
    {
        if (_insightsLoading || DemoMode) return;
        if (!force && DateTime.UtcNow - _insightsAt < TimeSpan.FromSeconds(60)) return;
        _ = LoadInsightsAsync(distro, force);
    }

    private async Task LoadInsightsAsync(string distro, bool forceHeavy)
    {
        _insightsLoading = true;
        try
        {
            var heavy = forceHeavy || DateTime.UtcNow - _heavyAt > TimeSpan.FromMinutes(10);
            var script = Insights.BuildScript(ProjectDirs(), QueueProjects(), heavy);
            var result = await Wsl.RunRootAsync(distro, script, heavy ? 240000 : 90000);
            if (DemoMode) return;

            var sections = Wsl.SplitSections(result.Output);
            if (!sections.ContainsKey("end")) return;

            if (heavy) _heavyAt = DateTime.UtcNow;
            else
                foreach (var keep in new[] { "ddf", "du", "dsize", "droot" }) // disk usage is measured rarely: keep the last result
                    if (_insights.TryGetValue(keep, out var old)) sections[keep] = old;

            _insights = sections;
            _insightsAt = DateTime.UtcNow;
            ApplyInsights();
        }
        catch
        {
            // optional information: the next attempt comes in a minute
        }
        finally
        {
            _insightsLoading = false;
        }
    }

    /// <summary>Project folders known from nginx (site roots) and supervisor (program commands).</summary>
    private List<string> ProjectDirs()
    {
        var dirs = new List<string>();
        foreach (var site in _sites)
        {
            var root = site.Root.TrimEnd('/');
            foreach (var suffix in WebRootSuffixes)
                if (root.EndsWith(suffix)) { root = root[..^suffix.Length]; break; }
            dirs.Add(root);
        }
        dirs.AddRange(_programConf.Values.Select(c => ProjectOf(c).Project));
        return dirs.Where(d => d.Length > 1 && SafePath.IsMatch(d) && d != "/var/www/html").Distinct().ToList();
    }

    /// <summary>"folder:user" for Symfony projects whose supervisor programs consume messenger queues.</summary>
    private List<string> QueueProjects() =>
        _programConf.Values.Where(c => c.Command.Contains("messenger:consume"))
            .Select(c => (Dir: ProjectOf(c).Project, User: SafeName.IsMatch(c.User) ? c.User : "root"))
            .Where(x => SafePath.IsMatch(x.Dir))
            .GroupBy(x => x.Dir).Select(g => $"{g.Key}:{g.First().User}").ToList();

    private List<string> Lines(string section) => _insights.GetValueOrDefault(section) ?? [];

    private void ApplyInsights()
    {
        Safe("processes", ApplyProcesses);
        Safe("disk", ApplyDiskUsage);
        Safe("databases", ApplyDatabases);
        Safe("cron", ApplyCron);
        Safe("projects", ApplyProjects);
        Safe("nginx-certs", ApplyCerts);
        // Container load and sizes arrive with this probe: redraw the Docker page with them.
        if (_lastSections is { } sections) Safe("docker", () => ApplyDocker(sections, _lastDockerText));
        SafeSummary();
    }


    private string Size(double megabytes) =>
        megabytes >= 1024 ? $"{megabytes / 1024:0.0} {T("ГБ", "GB")}" : $"{megabytes:0} {T("МБ", "MB")}";

    // ---------- Processes and container load ----------

    private void ApplyProcesses()
    {
        var processes = new List<Item>();
        foreach (var line in Lines("top"))
        {
            // pid user %cpu %mem rss(KB) command
            var p = line.Split((char[]?)null, 6, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 6) continue;
            double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var cpu);
            double.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var mem);
            double.TryParse(p[4], out var rssKb);
            processes.Add(new Item
            {
                Name = $"{p[5]} #{p[0]}",
                Kind = "process",
                State = $"{Size(rssKb / 1024)} · {mem:0.0} %",
                Info = $"CPU {cpu:0.0} % · {p[1]}",
                Brush = mem >= 30 || cpu >= 80 ? Palette.Warn : Palette.Off,
            });
        }

        var containers = new List<Item>();
        foreach (var line in Lines("dstats"))
        {
            var p = line.Split('|');
            if (p.Length < 4) continue;
            double.TryParse(p[3].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var mem);
            containers.Add(new Item
            {
                Name = p[0],
                Kind = "process",
                State = $"{p[2].Split('/')[0].Trim()} · {p[3]}",
                Info = "CPU " + p[1],
                Brush = mem >= 30 ? Palette.Warn : Palette.Off,
            });
        }

        Sync(Processes, processes);
        Sync(TopProcesses, processes.Take(7).ToList()); // short list for the overview page
        NoTopProcesses = processes.Count == 0;
        Sync(DockerStats, containers.OrderByDescending(c => c.State.Length).ThenBy(c => c.Name).ToList());
        HasDockerStats = containers.Count > 0;
        ProcessesHeader = T("Процессы — кто занимает память и процессор", "Processes — who uses memory and CPU");
        SetSection(ProcessesHeaderButton, ProcessesBody, processes.Count > 0);
    }

    /// <summary>Program name and pid of a row of the processes list (its name is "mysqld #391"), or null.</summary>
    private static (string Name, int Pid)? ProcessOf(object sender)
    {
        if (sender is not FrameworkElement { DataContext: Item { Kind: "process" } item }) return null;
        var hash = item.Name.LastIndexOf(" #", StringComparison.Ordinal);
        return hash > 0 && int.TryParse(item.Name[(hash + 2)..], out var pid) ? (item.Name[..hash], pid) : null;
    }

    /// <summary>Shows what the process is: command line, executable, folder, service, parent, the ports it listens on.</summary>
    private void ProcessDetails_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessOf(sender) is not var (name, pid)) return;
        var script = $"""
            p={pid}
            if [ ! -d /proc/$p ]; then echo "Process $p has already exited."; exit 0; fi
            ps -ww -o pid,ppid,user,lstart,etime,%cpu,%mem,rss,cmd -p "$p" 2>/dev/null
            echo
            echo "executable:        $(readlink -f /proc/$p/exe 2>/dev/null)"
            echo "working directory: $(readlink -f /proc/$p/cwd 2>/dev/null)"
            echo "systemd unit:      $(ps -o unit= -p "$p" 2>/dev/null | xargs)"
            parent=$(ps -o ppid= -p "$p" 2>/dev/null | xargs)
            echo "started by:        $(ps -ww -o cmd= -p "$parent" 2>/dev/null | cut -c1-300) (pid $parent)"
            echo "threads:           $(ls /proc/$p/task 2>/dev/null | wc -l)"
            echo "open files:        $(ls /proc/$p/fd 2>/dev/null | wc -l)"
            pkg=$(dpkg -S "$(readlink -f /proc/$p/exe 2>/dev/null)" 2>/dev/null | head -1 | cut -d: -f1)
            [ -n "$pkg" ] && echo "apt package:       $pkg"
            echo
            echo "===== listening ports ====="
            ss -ltnpH 2>/dev/null | grep "pid=$p," || echo "none"
            echo
            echo "===== child processes ====="
            ps -ww -o pid,user,%cpu,%mem,cmd --ppid "$p" 2>/dev/null | cut -c1-200
            """;

        var distro = SelectedDistro;
        new LogWindow(this, $"{name} #{pid}", $"ps -p {pid}  +  /proc/{pid}", async () =>
        {
            if (DemoMode) return Demo.ProcessDetails(name, pid);
            if (distro == null) return T("Дистрибутив не выбран.", "No distro selected.");
            var result = await Wsl.RunRootAsync(distro, script, 30000);
            return result.TimedOut ? T("Таймаут: команда не ответила за 30 с.", "Timeout: no answer within 30 s.") : result.Output;
        }, scrollToEnd: false).Show();
    }

    /// <summary>Ends the process (SIGTERM) after a confirmation; refuses if the pid now belongs to another program.</summary>
    private async void ProcessKill_Click(object sender, RoutedEventArgs e)
    {
        if (ProcessOf(sender) is not var (name, pid)) return;
        if (!Confirm(T(
                $"Завершить процесс {name} (pid {pid})?\n\nЕсли это сервис (mysqld, nginx, php-fpm…), правильнее остановить его на странице «Сервисы»: убитый процесс сервиса systemd может запустить снова или пометить как сбой.",
                $"End the process {name} (pid {pid})?\n\nIf it is a service (mysqld, nginx, php-fpm…), stopping it on the Services page is the proper way: systemd may restart a killed service process or mark it as failed.")))
            return;

        // Pids are reused: end it only if the pid still belongs to the same program as in the list.
        var script = $"now=$(ps -o comm= -p {pid} 2>/dev/null); want=$(echo {Base64(name)} | base64 -d); "
                     + $"if [ \"$now\" = \"$want\" ]; then kill {pid} && echo \"terminated: $want (pid {pid})\"; "
                     + $"else echo \"pid {pid} is gone or belongs to another program now ('$now'), nothing was done\"; fi";
        await RunInDistroAsync($"kill {pid} ({name})", script);
        ReloadInsights();
    }

    // ---------- Disk usage ----------

    private void ApplyDiskUsage()
    {
        var items = new List<Item>();

        // Virtual disks on the Windows side: they only grow, so they show where the Windows drive went.
        foreach (var (title, path, megabytes) in DemoMode ? Demo.VirtualDisks : FindVirtualDisks())
            items.Add(new Item
            {
                Name = title,
                Kind = "disk",
                State = Size(megabytes),
                Info = path,
                Brush = megabytes > 100 * 1024 ? Palette.Warn : Palette.Off,
            });

        foreach (var line in Lines("ddf"))
        {
            var p = line.Split('|');
            if (p.Length < 4) continue;
            items.Add(new Item
            {
                Name = "Docker · " + p[0],
                Kind = "disk",
                State = p[2],
                Info = T($"объектов: {p[1]} · можно освободить {p[3]}", $"{p[1]} objects · reclaimable {p[3]}"),
                Brush = Palette.Off,
            });
        }

        foreach (var line in Lines("du"))
        {
            var p = line.Split('\t', 2);
            if (p.Length < 2 || !double.TryParse(p[0], out var megabytes) || megabytes < 50) continue;
            items.Add(new Item
            {
                Name = p[1],
                Kind = "disk",
                State = Size(megabytes),
                Info = "",
                Brush = megabytes > 5 * 1024 ? Palette.Warn : Palette.Off,
            });
        }

        Sync(DiskItems, items);
        DiskUsageHeader = T("Место на диске — что его занимает", "Disk space — what takes it");
        DiskUsageNote = Lines("du").Count == 0
            ? T("Размеры папок ещё считаются (раз в 10 минут)…", "Folder sizes are still being measured (every 10 minutes)…")
            : T("Папки от 50 МБ: проекты, их логи и кэш, данные баз. Пересчитывается раз в 10 минут.",
                "Folders from 50 MB: projects, their logs and caches, database data. Measured every 10 minutes.");
        SetSection(DiskUsageHeaderButton, DiskUsageBody, items.Count > 0);
    }

    /// <summary>ext4.vhdx of every distro (from the registry) and the Docker Desktop data disk.</summary>
    private static List<(string Title, string Path, double Megabytes)> FindVirtualDisks()
    {
        var result = new List<(string, string, double)>();
        try
        {
            using var lxss = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            foreach (var name in lxss?.GetSubKeyNames() ?? [])
            {
                using var distro = lxss!.OpenSubKey(name);
                if (distro?.GetValue("BasePath") is not string basePath) continue;
                var file = new FileInfo(Path.Combine(basePath.Replace(@"\\?\", ""), "ext4.vhdx"));
                if (file.Exists)
                    result.Add(($"WSL · {distro.GetValue("DistributionName")} (ext4.vhdx)", file.FullName, file.Length / 1048576.0));
            }

            var docker = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Docker", "wsl");
            foreach (var relative in new[] { @"disk\docker_data.vhdx", @"data\ext4.vhdx" })
            {
                var file = new FileInfo(Path.Combine(docker, relative));
                if (file.Exists && file.Length > 512 * 1048576L)
                    result.Add(($"Docker Desktop ({file.Name})", file.FullName, file.Length / 1048576.0));
            }
        }
        catch
        {
            // registry or files are not readable: the rows are simply missing
        }
        return result;
    }

    private async void Cleanup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string command }) return;
        var what = command switch
        {
            "docker builder prune -f" => T("Будет удалён кэш сборки Docker. Образы, контейнеры и тома не затрагиваются.",
                "The Docker build cache will be removed. Images, containers and volumes are not touched."),
            "docker image prune -f" => T("Будут удалены «висячие» образы Docker (без имени, не используемые контейнерами).",
                "Dangling Docker images (untagged, not used by any container) will be removed."),
            "journalctl --vacuum-size=200M" => T("Системный журнал будет урезан до 200 МБ: старые записи удалятся.",
                "The system journal will be cut to 200 MB: old entries are deleted."),
            "apt-get clean" => T("Будут удалены скачанные установочные файлы пакетов (кэш apt).",
                "Downloaded package files (the apt cache) will be removed."),
            _ => null,
        };
        if (what == null || !Confirm(what + "\n\n" + command)) return;

        await RunInDistroAsync("sudo " + command, command);
        if (!DemoMode && SelectedDistro is { } distro) MaybeLoadInsights(distro, force: true);
    }

    // ---------- Databases ----------

    private void ApplyDatabases()
    {
        var items = new List<Item>();
        foreach (var (section, title) in new[] { ("mysql", "MySQL"), ("pg", "PostgreSQL"), ("redis", "Redis") })
        {
            var lines = Lines(section);
            if (lines.Count == 0) continue;
            var values = lines.Select(l => l.Split('|')).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);

            if (values.GetValueOrDefault("ok") != "1")
            {
                items.Add(new Item
                {
                    Name = title,
                    Kind = "database",
                    State = T("не отвечает на запросы", "does not answer queries"),
                    Info = values.GetValueOrDefault("err") ?? "",
                    Brush = Palette.Bad,
                });
                continue;
            }

            if (section == "redis")
            {
                long.TryParse(values.GetValueOrDefault("uptime_in_seconds"), out var up);
                var keys = lines.Select(l => l.Split('|')).Where(p => p.Length == 2 && p[0].StartsWith("db") && p[0] != "db")
                    .Select(p => Regex.Match(p[1], @"keys=(\d+)")).Where(m => m.Success).Sum(m => long.Parse(m.Groups[1].Value));
                items.Add(new Item
                {
                    Name = title,
                    Kind = "database",
                    State = T("отвечает", "responds"),
                    Info = T($"клиентов {values.GetValueOrDefault("connected_clients")} · память {values.GetValueOrDefault("used_memory_human")} · ключей {keys} · аптайм {FormatUptime(up)}",
                             $"{values.GetValueOrDefault("connected_clients")} clients · memory {values.GetValueOrDefault("used_memory_human")} · {keys} keys · uptime {FormatUptime(up)}"),
                    Brush = Palette.Ok,
                });
                continue;
            }

            int.TryParse(values.GetValueOrDefault("Threads_connected"), out var connections);
            int.TryParse(values.GetValueOrDefault("max_connections"), out var max);
            int.TryParse(values.GetValueOrDefault("slow"), out var slow);
            long.TryParse(values.GetValueOrDefault("Uptime"), out var uptime);
            var crowded = max > 0 && connections >= max * 0.8;
            items.Add(new Item
            {
                Name = title,
                Kind = "database",
                State = T("отвечает", "responds"),
                Info = T($"соединений {connections} из {max} · долгих запросов (>10 с): {slow} · аптайм {FormatUptime(uptime)}",
                         $"{connections} of {max} connections · long queries (>10 s): {slow} · uptime {FormatUptime(uptime)}"),
                Brush = slow > 0 || crowded ? Palette.Warn : Palette.Ok,
            });

            foreach (var p in lines.Select(l => l.Split('|')).Where(p => p.Length == 3 && p[0] == "db"))
            {
                double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var bytes);
                items.Add(new Item
                {
                    Name = $"{title} › {p[1]}",
                    Kind = "database",
                    State = Size(bytes / 1048576),
                    Info = T("размер базы", "database size"),
                    Note = "db", // a database row (not an engine row): it gets the Clear / Drop buttons
                    Brush = Palette.Off,
                });
            }
        }

        Sync(Databases, items);
        var engines = items.Count(i => !i.Name.Contains('›'));
        DatabasesHeader = T("Базы данных", "Databases") + (engines > 0 ? $" ({engines})" : "");
        SetSection(DatabasesHeaderButton, DatabasesBody, items.Count > 0);
    }

    // ---------- Cron ----------

    /// <summary>Comment prefix that keeps a switched-off job in its file, so it can be switched on again.</summary>
    private const string CronOffMarker = "#wsl-dashboard-off# ";

    /// <param name="Kind">"sys" (a file such as /etc/crontab) or "user" (a user's crontab).</param>
    /// <param name="Source">File path for "sys", user name for "user".</param>
    /// <param name="Raw">The exact line of the job, without the off marker.</param>
    private sealed record CronJob(string Kind, string Source, string User, string Raw, string Command, bool Disabled);

    private readonly Dictionary<string, CronJob> _cronJobs = new();

    private static string Base64(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Runs the command of a cron job right now, as the user of that job.</summary>
    private async void CronRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Item item } || !_cronJobs.TryGetValue(item.Name, out var job)) return;
        if (!SafeName.IsMatch(job.User))
        {
            Log(T("Недопустимое имя пользователя: ", "Invalid user name: ") + job.User);
            return;
        }
        if (!Confirm(T($"Запустить задание cron сейчас?\n\nПользователь: {job.User}\nКоманда: {job.Command}",
                       $"Run this cron job now?\n\nUser: {job.User}\nCommand: {job.Command}")))
            return;

        // The command goes through base64: its quotes and special characters must not be touched by our shell.
        var script = $"cd \"$(getent passwd {job.User} | cut -d: -f6)\" 2>/dev/null; "
                     + $"echo {Base64(job.Command)} | base64 -d | runuser -u {job.User} -- sh";
        await RunInDistroAsync($"cron ({job.User}): {job.Command}", script);
        ReloadInsights();
    }

    /// <summary>Switches a cron job off (comments its line out with a marker) or back on.</summary>
    private async void CronToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Item item } || !_cronJobs.TryGetValue(item.Name, out var job)) return;
        var valid = job.Kind == "user" ? SafeName.IsMatch(job.Source) : SafePath.IsMatch(job.Source);
        if (!valid)
        {
            Log(T("Недопустимый источник задания: ", "Invalid job source: ") + job.Source);
            return;
        }

        var where = job.Kind == "user" ? T($"crontab пользователя {job.Source}", $"crontab of {job.Source}") : job.Source;
        var question = job.Disabled
            ? T($"Включить задание cron обратно?\n\n{job.Command}\n\nГде: {where}", $"Switch this cron job back on?\n\n{job.Command}\n\nWhere: {where}")
            : T($"Выключить задание cron?\n\n{job.Command}\n\nСтрока останется в файле закомментированной, её можно включить обратно.\nГде: {where}",
                $"Switch this cron job off?\n\n{job.Command}\n\nThe line stays in the file, commented out, and can be switched on again.\nWhere: {where}");
        if (!Confirm(question)) return;

        // Exact line match through the environment: nothing in the line is interpreted by awk or the shell.
        var script = $$"""
            export L="$(echo {{Base64(job.Raw)}} | base64 -d)"
            export MODE={{(job.Disabled ? "on" : "off")}}
            tmp=$(mktemp); out=$(mktemp)
            if [ "{{job.Kind}}" = user ]; then crontab -u "{{job.Source}}" -l > "$tmp"; else cat "{{job.Source}}" > "$tmp"; fi
            if awk 'BEGIN { m = "{{CronOffMarker}}" }
                    ENVIRON["MODE"] == "off" && $0 == ENVIRON["L"]   { print m $0; n++; next }
                    ENVIRON["MODE"] == "on"  && $0 == m ENVIRON["L"] { print ENVIRON["L"]; n++; next }
                    { print }
                    END { if (!n) exit 3 }' "$tmp" > "$out"; then
              if [ "{{job.Kind}}" = user ]; then crontab -u "{{job.Source}}" "$out"; else cat "$out" > "{{job.Source}}"; fi
              echo "cron job switched $MODE"
            else
              echo "The line was not found (the file has changed), nothing was modified."
            fi
            rm -f "$tmp" "$out"
            """;
        await RunInDistroAsync($"cron {(job.Disabled ? "enable" : "disable")}: {job.Command}", script);
        ReloadInsights();
    }

    /// <summary>Reads the background probe again right away (after something it shows was changed).</summary>
    private void ReloadInsights()
    {
        if (DemoMode || SelectedDistro is not { } distro) return;
        _insightsAt = default;
        MaybeLoadInsights(distro);
    }

    private void ApplyCron()
    {
        // Last start per "(user) CMD (command)" with whitespace collapsed.
        var runs = new Dictionary<string, DateTime>();
        foreach (var line in Lines("cronruns"))
        {
            var p = line.Split('\t', 2);
            // cron pads the command inside the brackets: "CMD (  [ -x ..." → "CMD ([ -x ..."
            if (p.Length == 2 && DateTimeOffset.TryParse(p[0], out var at))
                runs[Spaces.Replace(p[1], " ").Trim().Replace("CMD ( ", "CMD (")] = at.LocalDateTime;
        }

        var jobs = new List<Item>();
        _cronJobs.Clear();
        foreach (var line in Lines("cron"))
        {
            var p = line.Split('\t', 3);
            if (p.Length < 3) continue;

            // A job switched off from this app keeps its line in the file, behind a marker comment.
            var disabled = p[2].StartsWith(CronOffMarker);
            var raw = disabled ? p[2][CronOffMarker.Length..] : p[2];

            var fields = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (fields.Count == 0) continue;
            var scheduleLength = fields[0].StartsWith('@') ? 1 : 5;
            var system = p[0] == "sys"; // system files carry the user name after the schedule
            if (fields.Count < scheduleLength + (system ? 2 : 1)) continue;

            var schedule = string.Join(" ", fields.Take(scheduleLength));
            var user = system ? fields[scheduleLength] : p[1];
            var command = string.Join(" ", fields.Skip(scheduleLength + (system ? 1 : 0)));
            var ran = runs.TryGetValue($"({user}) CMD ({command})", out var at);

            // Two jobs can have the same command text; the list needs unique names.
            var name = command.Length > 110 ? command[..110] + "…" : command;
            for (var n = 2; _cronJobs.ContainsKey(name); n++) name = $"{(command.Length > 110 ? command[..110] + "…" : command)} ({n})";
            _cronJobs[name] = new CronJob(p[0], p[1], user, raw, command, disabled);

            jobs.Add(new Item
            {
                Name = name,
                Kind = "cron",
                State = disabled ? T($"выключено · {schedule}", $"disabled · {schedule}") : schedule,
                Info = T($"{user} · {(system ? p[1] : "crontab")} · ", $"{user} · {(system ? p[1] : "crontab")} · ")
                       + (ran ? T($"последний запуск {at:dd.MM HH:mm}", $"last run {at:dd.MM HH:mm}")
                              : T("за 2 дня не запускалось", "no run in the last 2 days")),
                Note = disabled ? "off" : "", // drives the Disable / Enable caption of the row button
                Brush = disabled ? Palette.Warn : ran ? Palette.Ok : Palette.Off,
            });
        }

        Sync(CronJobs, jobs);
        CronHeader = "Cron" + (jobs.Count > 0 ? T($" (заданий: {jobs.Count})", $" ({jobs.Count} jobs)") : "");
        SetSection(CronHeaderButton, CronBody, jobs.Count > 0);
    }

    // ---------- Projects: queues and errors in the logs ----------

    private void ApplyProjects()
    {
        // Messenger queues per project: transport → number of waiting messages.
        var queues = new Dictionary<string, List<(string Name, int Count)>>();
        string? current = null;
        foreach (var p in Lines("queues").Select(l => l.Split('|')))
        {
            if (p.Length == 2 && p[0] == "project") queues[current = p[1]] = [];
            else if (p.Length == 3 && p[0] == "q" && current != null && int.TryParse(p[2], out var n)) queues[current].Add((p[1], n));
        }

        var items = new List<Item>();
        var path = "";
        var errors = 0;
        var rawLast = ""; // the newest error line as it is in the log, with its time: identifies "what was read"
        var marksChanged = false;

        void Flush()
        {
            if (path.Length == 0) return;
            var parts = new List<string>();
            var failed = 0;
            var waiting = 0;
            if (queues.TryGetValue(path, out var list) && list.Count > 0)
            {
                failed = list.Where(q => q.Name.Contains("fail")).Sum(q => q.Count);
                waiting = list.Where(q => !q.Name.Contains("fail")).Sum(q => q.Count);
                parts.Add(T("очереди: ", "queues: ") + string.Join(", ", list.Select(q => $"{q.Name} {q.Count}")));
            }
            var last = Regex.Replace(rawLast, @"^\[[^\]]*\]\s*", "").Trim();
            if (last.Length > 150) last = last[..150] + "…";
            if (errors > 0 && last.Length > 0) parts.Add(T("последняя: ", "last: ") + last);

            // Errors are "read" while the newest error line is the one the user saw when marking them.
            var ignored = IgnoredProjects.Contains(path);
            var read = errors > 0 && ReadLogs.TryGetValue(path, out var seen) && seen == rawLast;
            var unread = errors > 0 && !read;
            if (errors == 0 && ReadLogs.Remove(path)) marksChanged = true; // the hour has passed: nothing left to remember

            var state = errors == 0 ? T("ошибок в логах за час нет", "no log errors in the last hour")
                : T($"ошибок в логах за час: {errors}", $"{errors} log errors in the last hour")
                  + (read ? T(" · прочитано", " · read") : "");
            var note = failed > 0 ? T($"в очереди failed: {failed}", $"{failed} in the failed queue")
                : waiting >= 1000 ? T($"в очередях ждёт: {waiting}", $"{waiting} waiting in queues") : "";

            items.Add(new Item
            {
                Name = path,
                Kind = "project",
                State = ignored ? T("не отслеживается · ", "ignored · ") + state : state,
                Info = string.Join(" · ", parts),
                Note = ignored ? "" : note,
                Brush = ignored ? Palette.Off
                    : unread && errors >= 20 ? Palette.Bad
                    : unread || failed > 0 || waiting >= 1000 ? Palette.Warn : Palette.Ok,
                Flags = string.Join(" ", new[] { errors > 0 ? "errors" : "", unread ? "unread" : "", ignored ? "ignored" : "" }.Where(f => f.Length > 0)),
            });

            // A burst of new errors is worth a notification; a steady trickle or an ignored project is not.
            var before = _lastErrors.GetValueOrDefault(path, -1);
            if (!ignored && unread && before >= 0 && errors >= 5 && errors >= before * 2 && errors > before)
                NotifyFailure(T($"Ошибки в логах: {Path.GetFileName(path)}", $"Log errors: {Path.GetFileName(path)}"),
                    T($"{errors} за последний час (было {before}).\n{last}", $"{errors} in the last hour (was {before}).\n{last}"));
            if (!DemoMode) _lastErrors[path] = errors;
        }

        foreach (var p in Lines("projects").Select(l => l.Split('|', 2)))
        {
            if (p.Length < 2) continue;
            if (p[0] == "project")
            {
                Flush();
                (path, errors, rawLast) = (p[1], 0, "");
            }
            else if (p[0] == "errors") int.TryParse(p[1], out errors);
            else if (p[0] == "last") rawLast = p[1].Trim();
        }
        Flush();
        if (marksChanged) SaveProjectMarks();

        Sync(ProjectItems, items);
        var noisy = items.Count(i => Is(i, Palette.Bad) || Is(i, Palette.Warn));
        ProjectsHeader = T("Проекты — ошибки в логах и очереди", "Projects — log errors and queues")
                         + (items.Count > 0 ? $" ({items.Count})" : "")
                         + (noisy > 0 ? T($" · требуют внимания: {noisy}", $" · need attention: {noisy}") : "");
        SetSection(ProjectsHeaderButton, ProjectsBody, items.Count > 0);
    }

    // Read marks and ignored projects. Demo projects are made up, so their marks live only in memory.
    private readonly Dictionary<string, string> _demoReadLogs = new();
    private readonly List<string> _demoIgnoredProjects = [];
    private Dictionary<string, string> ReadLogs => DemoMode ? _demoReadLogs : _settings.ReadLogErrors;
    private List<string> IgnoredProjects => DemoMode ? _demoIgnoredProjects : _settings.IgnoredProjects;

    private void SaveProjectMarks()
    {
        if (!DemoMode) _settings.Save();
    }

    /// <summary>Applies a changed mark at once: the project rows, the summary and the menu counter.</summary>
    private void ReapplyProjects()
    {
        Safe("projects", ApplyProjects);
        SafeSummary();
    }

    private static Item? ProjectOf(object sender) =>
        sender is FrameworkElement { DataContext: Item { Kind: "project" } item } ? item : null;

    /// <summary>"Mark as read": the current errors stop colouring the project until a newer error appears.</summary>
    private void ProjectRead_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectOf(sender) is not { } item) return;
        var raw = ProjectLastLine(item.Name);
        if (raw.Length == 0) return;
        ReadLogs[item.Name] = raw;
        SaveProjectMarks();
        ReapplyProjects();
    }

    /// <summary>"Ignore" / "Watch": stops or resumes watching the project's logs and queues.</summary>
    private void ProjectIgnore_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectOf(sender) is not { } item) return;
        if (!IgnoredProjects.Remove(item.Name)) IgnoredProjects.Add(item.Name);
        SaveProjectMarks();
        ReapplyProjects();
    }

    /// <summary>The newest error line of a project from the last background probe ("" when there is none).</summary>
    private string ProjectLastLine(string path)
    {
        var inProject = false;
        foreach (var p in Lines("projects").Select(l => l.Split('|', 2)))
        {
            if (p.Length < 2) continue;
            if (p[0] == "project") inProject = p[1] == path;
            else if (inProject && p[0] == "last") return p[1].Trim();
        }
        return "";
    }

    /// <summary>"Errors": the recent error lines of the project's log files changed in the last hour, newest at the bottom.</summary>
    private void ProjectErrors_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectOf(sender) is not { } item) return;
        var path = item.Name;
        if (!SafePath.IsMatch(path))
        {
            Log(T("Недопустимый путь проекта: ", "Invalid project path: ") + path);
            return;
        }

        var none = T("За последний час логи не менялись.", "No log file changed in the last hour.");
        var command = $$"""
            cd -- '{{path}}' || exit 0
            logs=$(find var/log storage/logs -maxdepth 1 -name '*.log' -mmin -60 2>/dev/null)
            [ -z "$logs" ] && { echo '{{none}}'; exit 0; }
            for f in $logs; do
              echo "===== $f"
              tail -n 4000 "$f" | grep -aE '\.(ERROR|CRITICAL|ALERT|EMERGENCY):' | tail -n 150
              echo
            done
            """;
        var title = Path.GetFileName(path) + T(" · ошибки в логах", " · log errors");
        var distro = SelectedDistro;
        new LogWindow(this, title, command, async () =>
        {
            if (DemoMode) return Demo.LogText(Path.GetFileName(path));
            if (distro == null) return T("Дистрибутив не выбран.", "No distro selected.");
            var result = await Wsl.RunRootAsync(distro, command, 30000);
            return result.TimedOut ? T("Таймаут: команда не ответила за 30 с.", "Timeout: no answer within 30 s.")
                : result.Output.Trim().Length == 0 ? T("Ошибок нет.", "No errors.") : result.Output;
        }).Show();
    }

    // ---------- SSL certificates ----------

    private void ApplyCerts()
    {
        var before = string.Join(";", _certs.Select(c => c.Key + c.Value.ToString("yyyyMMdd")));
        _certs.Clear();
        foreach (var p in Lines("certs").Select(l => l.Split('|', 2)))
        {
            // "Mar  5 12:00:00 2027 GMT"
            if (p.Length < 2) continue;
            var text = Spaces.Replace(p[1].Replace("GMT", ""), " ").Trim();
            if (DateTime.TryParseExact(text, "MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var end))
                _certs[p[0]] = end.ToLocalTime();
        }
        var after = string.Join(";", _certs.Select(c => c.Key + c.Value.ToString("yyyyMMdd")));
        if (before != after && _sites.Count > 0) DrawRoutes();
    }

    /// <summary>Certificate state of an https site for its graph box, or null when the site has none.</summary>
    private (string Text, Brush Brush)? CertInfo(NginxSite site)
    {
        if (site.Certificate.Length == 0 || !_certs.TryGetValue(site.Certificate, out var end)) return null;
        var days = (int)Math.Floor((end - DateTime.Now).TotalDays);
        return days < 0 ? (T($"SSL истёк {end:dd.MM.yyyy}", $"SSL expired {end:dd.MM.yyyy}"), Palette.Bad)
            : days <= 21 ? (T($"SSL истекает через {days} дн.", $"SSL expires in {days} d"), Palette.Warn)
            : (T($"SSL до {end:dd.MM.yyyy}", $"SSL until {end:dd.MM.yyyy}"), Palette.Off);
    }

    // ---------- Log viewer ----------

    /// <summary>"Logs" button of a service, supervisor program or container; Tag "nginx-error" for the nginx log.</summary>
    private void Logs_Click(object sender, RoutedEventArgs e)
    {
        string title, command;
        if (sender is FrameworkElement { Tag: "nginx-error" })
        {
            title = "nginx · error.log";
            command = "tail -n 300 /var/log/nginx/error.log 2>&1";
        }
        else if (sender is FrameworkElement { DataContext: Item item } && SafeName.IsMatch(item.Name))
        {
            title = item.Name;
            command = item.Kind switch
            {
                "supervisor" => $"echo '===== stderr ====='; supervisorctl tail -12000 {item.Name} stderr 2>&1; echo; echo '===== stdout ====='; supervisorctl tail -12000 {item.Name} 2>&1",
                "container" => $"timeout 15 docker logs --tail 300 {item.Name} 2>&1",
                _ => $"journalctl -u {item.Name} -n 300 --no-pager 2>&1",
            };
        }
        else
        {
            return;
        }

        var distro = SelectedDistro;
        new LogWindow(this, title, command, async () =>
        {
            if (DemoMode) return Demo.LogText(title);
            if (distro == null) return T("Дистрибутив не выбран.", "No distro selected.");
            var result = await Wsl.RunRootAsync(distro, command, 30000);
            return result.TimedOut ? T("Таймаут: команда не ответила за 30 с.", "Timeout: no answer within 30 s.")
                : result.Output.Trim().Length == 0 ? T("Записей нет.", "No entries.") : result.Output;
        }).Show();
    }

    public string LogRefreshText => T("Обновить", "Refresh");
    public string LogLoadingText => T("Загрузка…", "Loading…");
}
