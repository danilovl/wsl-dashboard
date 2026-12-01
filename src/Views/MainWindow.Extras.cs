using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace WslDashboard.Views;

/// <summary>Installed package versions, listening ports, nginx config test and site availability checks.</summary>
public partial class MainWindow
{
    // ---------- Installed packages and their versions ----------

    private static readonly Regex VersionNumber = new(@"\d+(\.\d+)+", RegexOptions.Compiled);
    private static readonly Regex PhpFpmService = new(@"^php([\d.]+)-fpm$", RegexOptions.Compiled);

    /// <summary>Order and titles of the "Installed packages" section; keys come from <see cref="Wsl.VersionsScript"/>.</summary>
    private static readonly (string Key, string Title)[] PackageOrder =
    [
        ("php", "PHP"), ("composer", "Composer"), ("symfony", "Symfony CLI"),
        ("node", "Node.js"), ("npm", "npm"), ("yarn", "Yarn"), ("pnpm", "pnpm"), ("bun", "Bun"), ("deno", "Deno"),
        ("python", "Python"), ("pip", "pip"), ("go", "Go"), ("java", "Java"), ("ruby", "Ruby"), ("rust", "Rust"),
        ("dotnet", ".NET"), ("gcc", "GCC"), ("make", "Make"),
        ("nginx", "nginx"), ("apache", "Apache"), ("mysql", "MySQL"), ("postgresql", "PostgreSQL"),
        ("sqlite", "SQLite"), ("redis", "Redis"), ("memcached", "Memcached"), ("mongodb", "MongoDB"),
        ("docker", "Docker"), ("compose", "Docker Compose"), ("supervisor", "Supervisor"),
        ("git", "Git"), ("curl", "curl"),
    ];

    private readonly Dictionary<string, (string Version, string Full)> _versions = new();
    private DateTime _versionsAt;
    private string? _versionsDistro;
    private bool _versionsLoading;

    public ObservableCollection<Item> Packages { get; } = [];
    public string PackagesHeader { get => Get(""); set => Set(value); }

    /// <summary>Versions change rarely and some tools start slowly, so they are read separately from the main probe.</summary>
    private void MaybeLoadVersions(string distro, bool force = false)
    {
        if (_versionsLoading) return;
        if (!force && _versionsDistro == distro && DateTime.UtcNow - _versionsAt < TimeSpan.FromMinutes(10)) return;
        _ = LoadVersionsAsync(distro);
    }

    private async Task LoadVersionsAsync(string distro)
    {
        _versionsLoading = true;
        try
        {
            // Login shell of the default user: tools installed into the home directory are on its PATH.
            var result = await Wsl.RunAsync(["-d", distro, "-e", "bash", "-ls"], Wsl.Sealed(Wsl.VersionsScript), 90000);
            if (DemoMode) return;
            var lines = result.Output.Split('\n');
            ApplyVersions(lines);
            _versionsDistro = distro;
            _versionsAt = DateTime.UtcNow;

            // End-of-life dates come from the internet; show versions first, then add the warnings.
            if (await LoadEolAsync(_versions.Keys.ToList()) && !DemoMode) ApplyVersions(lines);
        }
        catch
        {
            // versions are optional information
        }
        finally
        {
            _versionsLoading = false;
        }
    }

    /// <summary>Lines "key=first line of the tool's version output".</summary>
    private void ApplyVersions(IEnumerable<string> lines)
    {
        _versions.Clear();
        var debPackage = new Dictionary<string, string>(); // tool key → apt package that owns it
        var repository = new Dictionary<string, string>(); // tool key → repository URL of that package
        var upgrades = new Dictionary<string, (string Pocket, string Version)>(); // apt package → pending update
        var demoEol = new Dictionary<string, (DateTime? Eol, string Latest)>();
        long aptStamp = 0;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            var eq = line.IndexOf('=');
            if (eq <= 0 || line[..eq].Contains(' ')) continue;
            var (key, full) = (line[..eq], line[(eq + 1)..].Trim());
            if (full.Length == 0) continue;

            if (key.StartsWith("pkg.")) debPackage[key[4..]] = full;
            else if (key.StartsWith("repo.")) repository[key[5..]] = full;
            else if (key.StartsWith("upg."))
            {
                var p = full.Split(' ', 2);
                if (p.Length == 2) upgrades[key[4..]] = (p[0], p[1]);
            }
            else if (key.StartsWith("eol."))
            {
                // only demo data carries this line: "eol.key=yyyy-MM-dd latest"
                var p = full.Split(' ', 2);
                if (DateTime.TryParse(p[0], out var date)) demoEol[key[4..]] = (date, p.Length > 1 ? p[1] : "");
            }
            else if (key == "aptstamp") long.TryParse(full, out aptStamp);
            else
            {
                var m = VersionNumber.Match(full);
                _versions[key] = (m.Success ? m.Value : full, full);
            }
        }

        var items = new List<Item>();
        foreach (var (key, title) in PackageOrder)
        {
            if (!_versions.TryGetValue(key, out var v)) continue;
            var (note, brush) = ("", Palette.Off);
            var details = new List<string> { v.Full };

            // 1. An update that apt knows about and that is not installed yet.
            if (debPackage.TryGetValue(key, out var deb))
            {
                details.Add(T("Пакет apt: ", "apt package: ") + deb);
                if (upgrades.TryGetValue(deb, out var up))
                {
                    var security = up.Pocket.Contains("security");
                    var newer = VersionNumber.Match(up.Version) is { Success: true } m ? m.Value : up.Version;
                    note = security
                        ? T($"обновление безопасности: {newer}", $"security update: {newer}")
                        : T($"доступно обновление: {newer}", $"update available: {newer}");
                    brush = security ? Palette.Bad : Palette.Warn;
                }
            }

            // 2. The release line is past its end of life: no more fixes from its authors.
            var eol = demoEol.TryGetValue(key, out var d) ? d : FindEol(key, v.Version);
            if (eol is { Eol: { } end })
            {
                // Ubuntu keeps patching the versions it ships, so an upstream end of life is only a note there.
                var distroMaintained = repository.GetValueOrDefault(key, "").Contains("ubuntu.com");
                var date = end.ToString("dd.MM.yyyy");
                if (end < DateTime.Today)
                {
                    details.Add(distroMaintained
                        ? T($"Ветка завершена автором {date}; исправления безопасности выпускает Ubuntu.",
                            $"Upstream ended this line on {date}; Ubuntu ships the security fixes.")
                        : T($"Ветка не поддерживается с {date}: исправлений безопасности больше не будет.",
                            $"This line is unsupported since {date}: no more security fixes."));
                    if (!distroMaintained)
                    {
                        note = T($"не поддерживается с {date}", $"unsupported since {date}");
                        brush = Palette.Bad;
                    }
                }
                else if (end < DateTime.Today.AddDays(180) && !distroMaintained && note.Length == 0)
                {
                    note = T($"поддержка до {date}", $"supported until {date}");
                    brush = Palette.Warn;
                }
            }
            if (eol is { Latest.Length: > 0 } latest && latest.Latest != v.Version)
                details.Add(T("Последняя версия ветки: ", "Latest in this line: ") + latest.Latest);

            items.Add(new Item
            {
                Name = title,
                Kind = "package",
                State = v.Version,
                Info = string.Join("\n", details),
                Note = note,
                Brush = brush,
            });
        }

        Sync(Packages, items);
        var attention = items.Count(i => !ReferenceEquals(i.Brush, Palette.Off));
        PackagesHeader = T("Установленные пакеты", "Installed packages") + (items.Count > 0 ? $" ({items.Count})" : "")
                         + (attention > 0 ? T($" · требуют внимания: {attention}", $" · need attention: {attention}") : "");
        AptStampText = aptStamp == 0 ? ""
            : T("Список обновлений apt получен ", "apt update list fetched ")
              + DateTimeOffset.FromUnixTimeSeconds(aptStamp).LocalDateTime.ToString("dd.MM.yyyy HH:mm")
              + T(" · всего пакетов с обновлениями: ", " · packages with updates in total: ") + upgrades.Count;
        SetSection(PackagesHeaderButton, PackagesBody, items.Count > 0);

        // Service cards show the version next to the name.
        if (_lastSections is { } sections) ApplyServices(sections);
        UpdateSummary();
    }

    public string AptStampText { get => Get(""); set => Set(value); }

    // ---------- End-of-life dates (endoflife.date) ----------

    /// <summary>Tool key → product name on endoflife.date. Only these generic names are sent out.</summary>
    private static readonly Dictionary<string, string> EolProducts = new()
    {
        ["php"] = "php", ["composer"] = "composer", ["node"] = "nodejs", ["python"] = "python", ["go"] = "go",
        ["ruby"] = "ruby", ["rust"] = "rust", ["dotnet"] = "dotnet", ["nginx"] = "nginx",
        ["apache"] = "apache-http-server", ["mysql"] = "mysql", ["postgresql"] = "postgresql", ["redis"] = "redis",
        ["memcached"] = "memcached", ["mongodb"] = "mongodb", ["docker"] = "docker-engine", ["git"] = "git",
    };

    /// <summary>Release lines per tool key: cycle ("8.5"), end-of-life date (null = still supported), latest version.</summary>
    private static readonly Dictionary<string, List<(string Cycle, DateTime? Eol, string Latest)>> EolData = new();
    private static DateTime _eolLoadedAt;

    /// <summary>Downloads release lines for the installed tools, at most once a day. Returns true when data changed.</summary>
    private static async Task<bool> LoadEolAsync(List<string> keys)
    {
        if (DateTime.UtcNow - _eolLoadedAt < TimeSpan.FromHours(24)) return false;
        var wanted = keys.Where(EolProducts.ContainsKey).ToList();
        var loaded = await Task.WhenAll(wanted.Select(async key =>
        {
            try
            {
                var json = await Http.GetStringAsync($"https://endoflife.date/api/{EolProducts[key]}.json");
                var cycles = new List<(string, DateTime?, string)>();
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    var cycle = e.GetProperty("cycle").ToString();
                    var latest = e.TryGetProperty("latest", out var l) ? l.ToString() : "";
                    DateTime? eol = null;
                    if (e.TryGetProperty("eol", out var x))
                    {
                        // "eol" is a date, or true / false when no date is published
                        if (x.ValueKind == System.Text.Json.JsonValueKind.String && DateTime.TryParse(x.GetString(), out var date)) eol = date;
                        else if (x.ValueKind == System.Text.Json.JsonValueKind.True) eol = DateTime.MinValue.AddYears(1999);
                    }
                    cycles.Add((cycle, eol, latest));
                }
                return (key, cycles);
            }
            catch
            {
                return (key, (List<(string, DateTime?, string)>?)null); // no internet or unknown product: no warning
            }
        }));

        var any = false;
        foreach (var (key, cycles) in loaded)
        {
            if (cycles == null) continue;
            EolData[key] = cycles;
            any = true;
        }
        if (any) _eolLoadedAt = DateTime.UtcNow;
        return any;
    }

    /// <summary>Release line of the installed version: the longest cycle the version starts with ("8.5" for 8.5.12).</summary>
    private static (DateTime? Eol, string Latest)? FindEol(string key, string version)
    {
        if (!EolData.TryGetValue(key, out var cycles)) return null;
        var match = cycles.Where(c => version == c.Cycle || version.StartsWith(c.Cycle + "."))
            .OrderByDescending(c => c.Cycle.Length).FirstOrDefault();
        return match.Cycle == null ? null : (match.Eol, match.Latest);
    }

    /// <summary>Version shown on a service card, e.g. php8.5-fpm → version of /usr/sbin/php-fpm8.5.</summary>
    private string ServiceVersion(string service)
    {
        var key = service switch
        {
            "nginx" => "nginx",
            "mysql" or "mysqld" or "mariadb" => "mysql",
            "postgresql" => "postgresql",
            "redis" or "redis-server" => "redis",
            "supervisor" => "supervisor",
            "apache2" or "httpd" => "apache",
            "docker" => "docker",
            "memcached" => "memcached",
            "mongod" => "mongodb",
            _ => null,
        };
        if (key == null && PhpFpmService.Match(service) is { Success: true } m) key = "php-fpm" + m.Groups[1].Value;
        return key != null && _versions.TryGetValue(key, out var v) ? v.Version : "";
    }

    // ---------- Listening ports ----------

    private static readonly Regex PortProcess = new("\"([^\"]+)\",pid=", RegexOptions.Compiled);

    /// <summary>Is the port reachable from Windows through localhost (checked in the background).</summary>
    private readonly Dictionary<int, bool> _portOpen = new();
    private DateTime _portsCheckedAt;
    private bool _portsChecking;
    private List<string> _portLines = [];

    public ObservableCollection<Item> Ports { get; } = [];
    public string PortsHeader { get => Get(""); set => Set(value); }

    /// <summary>Lines of "ss -ltnpH": state, queues, local address:port, peer, users:(("process",pid=..)).</summary>
    private void ApplyPorts(List<string> lines)
    {
        _portLines = lines;
        var ports = new SortedDictionary<int, (HashSet<string> Addresses, HashSet<string> Processes)>();
        foreach (var line in lines)
        {
            var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 5) continue;
            var colon = p[3].LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(p[3][(colon + 1)..], out var port)) continue;

            if (!ports.TryGetValue(port, out var entry)) ports[port] = entry = ([], []);
            var address = p[3][..colon];
            entry.Addresses.Add(address is "0.0.0.0" or "*" or "[::]" ? T("все адреса", "all addresses") : address);
            foreach (Match m in PortProcess.Matches(line)) entry.Processes.Add(m.Groups[1].Value);
        }

        var items = ports.Select(kv =>
        {
            var known = _portOpen.TryGetValue(kv.Key, out var open);
            return new Item
            {
                Name = ":" + kv.Key,
                Kind = "port",
                State = kv.Value.Processes.Count > 0 ? string.Join(", ", kv.Value.Processes) : "—",
                // Note = owning processes; empty when nothing inside the distro owns the port (no "Kill" button then).
                Note = string.Join(", ", kv.Value.Processes),
                Info = string.Join(", ", kv.Value.Addresses) + (!known ? ""
                    : open ? T(" · с Windows доступен", " · reachable from Windows")
                    : T(" · с Windows недоступен", " · not reachable from Windows")),
                Brush = known && open ? Palette.Ok : known ? Palette.Warn : Palette.Off,
            };
        }).ToList();

        Sync(Ports, items);
        PortsHeader = T("Порты", "Ports") + (items.Count > 0 ? T($" (слушается: {items.Count})", $" ({items.Count} listening)") : "");
        SetSection(PortsHeaderButton, PortsBody, items.Count > 0);

        if (!DemoMode) _ = CheckPortsAsync(ports.Keys.ToList());
    }

    /// <summary>Port number of a row of the ports list (its name is ":81"), or null.</summary>
    private static int? PortOf(object sender) =>
        sender is System.Windows.FrameworkElement { DataContext: Item { Kind: "port" } item }
        && int.TryParse(item.Name.TrimStart(':'), out var port) ? port : null;

    /// <summary>Shows who listens on the port: socket, command line, executable, folder, service, parent.</summary>
    private void PortDetails_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (PortOf(sender) is not { } port) return;
        // Three dollar signs: {{{port}}} is substituted, the docker "{{.Names}}" format stays as it is.
        var script = $$$"""
            port={{{port}}}
            echo "===== sockets on port $port ====="
            ss -ltnpH "sport = :$port"
            pids=$(ss -ltnpH "sport = :$port" | grep -oE 'pid=[0-9]+' | cut -d= -f2 | sort -u)
            if [ -z "$pids" ]; then
              echo
              echo "No process inside this distro owns the port."
              echo "It is usually published by Docker Desktop or forwarded by WSL / Windows itself."
              timeout 6 docker ps --format '{{.Names}}  {{.Ports}}' 2>/dev/null | grep -E "[:.]$port->" | sed 's/^/docker container: /'
            fi
            for p in $pids; do
              echo
              echo "===== process $p ====="
              ps -ww -o pid,ppid,user,lstart,etime,rss,cmd -p "$p" 2>/dev/null
              echo "executable:        $(readlink -f /proc/$p/exe 2>/dev/null)"
              echo "working directory: $(readlink -f /proc/$p/cwd 2>/dev/null)"
              echo "systemd unit:      $(ps -o unit= -p "$p" 2>/dev/null | xargs)"
              parent=$(ps -o ppid= -p "$p" 2>/dev/null | xargs)
              echo "started by:        $(ps -ww -o cmd= -p "$parent" 2>/dev/null | cut -c1-300) (pid $parent)"
              pkg=$(dpkg -S "$(readlink -f /proc/$p/exe 2>/dev/null)" 2>/dev/null | head -1 | cut -d: -f1)
              [ -n "$pkg" ] && echo "apt package:       $pkg"
            done
            """;

        var distro = SelectedDistro;
        new LogWindow(this, T($"Порт {port}", $"Port {port}"), $"ss -ltnp 'sport = :{port}'  +  ps / proc", async () =>
        {
            if (DemoMode) return Demo.PortDetails(port);
            if (distro == null) return T("Дистрибутив не выбран.", "No distro selected.");
            var result = await Wsl.RunRootAsync(distro, script, 30000);
            return result.TimedOut ? T("Таймаут: команда не ответила за 30 с.", "Timeout: no answer within 30 s.") : result.Output;
        }).Show();
    }

    /// <summary>Ends the processes that listen on the port (SIGTERM), after a confirmation.</summary>
    private async void PortKill_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (PortOf(sender) is not { } port || sender is not System.Windows.FrameworkElement { DataContext: Item item }) return;
        if (!Confirm(T(
                $"Завершить процесс, слушающий порт {port}?\n\nПроцесс: {item.Note}\n\nЕсли это сервис (nginx, mysql…), правильнее остановить его на странице «Сервисы»: убитый процесс сервиса systemd может запустить снова или пометить как сбой.",
                $"End the process that listens on port {port}?\n\nProcess: {item.Note}\n\nIf it is a service (nginx, mysql…), stopping it on the Services page is the proper way: systemd may restart a killed service process or mark it as failed.")))
            return;

        // The process ids are looked up at this moment, not taken from the last refresh.
        var script = $"pids=$(ss -ltnpH 'sport = :{port}' | grep -oE 'pid=[0-9]+' | cut -d= -f2 | sort -u); "
                     + $"if [ -n \"$pids\" ]; then kill $pids && echo \"terminated: $pids\"; else echo 'no process listens on port {port} any more'; fi";
        await RunInDistroAsync($"kill (port {port})", script);
    }

    /// <summary>Tries to connect to every port on 127.0.0.1 from Windows; at most once per 30 seconds.</summary>
    private async Task CheckPortsAsync(List<int> ports)
    {
        var fresh = ports.All(_portOpen.ContainsKey) && DateTime.UtcNow - _portsCheckedAt < TimeSpan.FromSeconds(30);
        if (_portsChecking || fresh || ports.Count == 0) return;
        _portsChecking = true;
        try
        {
            var results = await Task.WhenAll(ports.Select(async port =>
            {
                try
                {
                    using var client = new TcpClient();
                    using var cts = new CancellationTokenSource(600);
                    await client.ConnectAsync("127.0.0.1", port, cts.Token);
                    return true;
                }
                catch
                {
                    return false;
                }
            }));
            if (DemoMode) return;

            _portOpen.Clear();
            for (var i = 0; i < ports.Count; i++) _portOpen[ports[i]] = results[i];
            _portsCheckedAt = DateTime.UtcNow;
        }
        finally
        {
            _portsChecking = false;
        }
        ApplyPorts(_portLines); // show the fresh result
        UpdateSummary();
    }

    // ---------- nginx configuration test ----------

    private bool _nginxConfigBad;

    public string NginxTestText { get => Get(""); set => Set(value); }
    public Brush NginxTestBrush { get => Get(Palette.Off); set => Set(value); }

    /// <summary>Output of "nginx -t": first line "rc=exit code", then the messages of nginx.</summary>
    private void ApplyNginxTest(List<string> lines)
    {
        if (lines.Count == 0)
        {
            _nginxConfigBad = false;
            NginxTestText = "";
            return;
        }

        _nginxConfigBad = lines[0] != "rc=0";
        NginxTestBrush = _nginxConfigBad ? Palette.Bad : Palette.Ok;
        NginxTestText = _nginxConfigBad
            ? T("Ошибка в конфигурации nginx — Reload / Restart не пройдут:\n", "nginx configuration error — Reload / Restart will fail:\n")
              + string.Join("\n", lines.Skip(1))
            : T("Конфигурация nginx в порядке (nginx -t)", "nginx configuration is valid (nginx -t)");
    }

    // ---------- Site availability ----------

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        // Local development sites use self-signed certificates.
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
    };

    /// <summary>Last HTTP answer per site: Code 0 = no answer, -1 = cannot be checked.</summary>
    private readonly Dictionary<string, (int Code, long Ms)> _siteHealth = new();
    private DateTime _healthAt;
    private bool _healthRunning;

    /// <summary>Requests "/" of every nginx site from Windows; at most once per minute, never blocks the refresh.</summary>
    private async Task CheckSitesAsync()
    {
        if (_healthRunning || DemoMode || _sites.Count == 0) return;
        var sites = _sites.ToList();
        var fresh = sites.All(s => _siteHealth.ContainsKey(SiteKey(s))) && DateTime.UtcNow - _healthAt < TimeSpan.FromSeconds(60);
        if (fresh) return;

        _healthRunning = true;
        var changed = false;
        try
        {
            var results = await Task.WhenAll(sites.Select(ProbeSiteAsync));
            if (DemoMode) return;

            for (var i = 0; i < sites.Count; i++)
            {
                var key = SiteKey(sites[i]);
                if (!_siteHealth.TryGetValue(key, out var old) || old.Code != results[i].Code) changed = true;
                _siteHealth[key] = results[i];
            }
            _healthAt = DateTime.UtcNow;
        }
        finally
        {
            _healthRunning = false;
        }
        if (changed)
        {
            DrawRoutes();
            UpdateSummary();
        }
    }

    private static async Task<(int Code, long Ms)> ProbeSiteAsync(NginxSite site)
    {
        var listen = site.Listens[0];
        var port = PortNumber(listen.Port);
        if (port == int.MaxValue) return (-1, 0);

        // The request goes to 127.0.0.1 with the site's Host header, so it works even without a hosts entry.
        var request = new HttpRequestMessage(HttpMethod.Get, $"{(listen.Ssl ? "https" : "http")}://127.0.0.1:{port}/");
        request.Headers.Host = site.Names.FirstOrDefault(HostName.IsMatch) ?? "localhost";
        var watch = Stopwatch.StartNew();
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            return ((int)response.StatusCode, watch.ElapsedMilliseconds);
        }
        catch
        {
            return (0, watch.ElapsedMilliseconds);
        }
    }

    /// <summary>Availability of a site for its graph box: text and colour, or null when not checked yet.</summary>
    private (string Text, Brush Brush)? SiteHealth(NginxSite site)
    {
        (int Code, long Ms) health;
        if (DemoMode)
        {
            // Made-up but stable answers: mostly 200, a few errors.
            var n = string.Join(",", site.Names).Sum(c => c);
            health = (n % 9 == 4 ? 502 : n % 7 == 3 ? 404 : n % 11 == 6 ? 0 : site.Return.Length > 0 ? 301 : 200, 12 + n % 180);
        }
        else if (!_siteHealth.TryGetValue(SiteKey(site), out health) || health.Code < 0)
        {
            return null;
        }

        var text = health.Code == 0 ? T("нет ответа", "no response") : $"HTTP {health.Code} · {health.Ms} {T("мс", "ms")}";
        var brush = health.Code is >= 200 and < 400 ? Palette.Ok : health.Code is >= 400 and < 500 ? Palette.Warn : Palette.Bad;
        return (text, brush);
    }
}
