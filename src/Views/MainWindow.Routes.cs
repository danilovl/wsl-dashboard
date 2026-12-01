using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace WslDashboard.Views;

/// <summary>Link graphs: nginx routes (port -> domain -> folder -> handler) and supervisor (program -> project).</summary>
public partial class MainWindow
{
    private const double NodeHeight = 46;
    private const double RowPitch = 62;
    private const double RoutesTop = 26;

    private static readonly Regex HostName = new(@"^[\w.\-]+$", RegexOptions.Compiled);

    private static readonly Brush[] RouteColors =
        new[] { "#58A6FF", "#3FB950", "#D29922", "#BC8CFF", "#F778BA", "#39C5CF", "#FF7B72", "#E3B341" }
            .Select(MakeBrush).ToArray();

    // Opaque fill: edges that skip a column pass behind the boxes instead of through their text.
    private static readonly Brush NodeFill = MakeBrush("#FF303030");
    private static readonly Brush NodeBorder = MakeBrush("#40FFFFFF");

    private sealed class RouteNode
    {
        public required Border Box { get; init; }
        public double X, Y, W;
        /// <summary>Groups (sites / programs) whose path goes through the node; used for highlighting.</summary>
        public HashSet<int> Groups { get; } = [];
        public List<RouteEdge> In { get; } = [];
        public List<RouteEdge> Out { get; } = [];
    }

    private sealed class RouteEdge
    {
        public required RouteNode From { get; init; }
        public required RouteNode To { get; init; }
        public required int Group { get; init; }
        public required Brush Color { get; init; }
        public Path? Line;
    }

    /// <summary>Nodes by column and the edges between them; the same key within a column yields one shared node.</summary>
    private sealed class Graph(int columnCount)
    {
        private readonly Dictionary<string, RouteNode> _byKey = new();
        public List<RouteNode>[] Columns { get; } =
            Enumerable.Range(0, columnCount).Select(_ => new List<RouteNode>()).ToArray();
        public List<RouteNode> Nodes { get; } = [];
        public List<RouteEdge> Edges { get; } = [];

        public RouteNode Node(int column, string key, Func<Border> make)
        {
            if (_byKey.TryGetValue(column + "|" + key, out var existing)) return existing;
            var node = new RouteNode { Box = make() };
            _byKey[column + "|" + key] = node;
            Columns[column].Add(node);
            Nodes.Add(node);
            return node;
        }

        public void Edge(RouteNode from, RouteNode to, int group, Brush color)
        {
            var edge = new RouteEdge { From = from, To = to, Group = group, Color = color };
            from.Out.Add(edge);
            to.In.Add(edge);
            from.Groups.Add(group);
            to.Groups.Add(group);
            Edges.Add(edge);
        }
    }

    private static Brush MakeBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    // ---------- Shared graph rendering ----------

    /// <summary>Places nodes in columns across the full width and draws edges as curves.</summary>
    private static void RenderGraph(Canvas canvas, double width, double[] colW, string[] titles, Graph graph)
    {
        canvas.Children.Clear();
        var columns = graph.Columns;
        var rows = columns.Max(c => c.Count);
        if (rows == 0)
        {
            canvas.Height = 0;
            return;
        }

        const double minGap = 44;
        var gaps = columns.Length - 1;
        var fit = Math.Min(1.3, (width - gaps * minGap) / colW.Sum()); // on a wide window the boxes grow too
        colW = colW.Select(w => w * fit).ToArray();
        var gap = (width - colW.Sum()) / gaps;
        var colX = new double[columns.Length];
        for (var i = 1; i < colX.Length; i++) colX[i] = colX[i - 1] + colW[i - 1] + gap;

        // Every column is spread evenly over the common height.
        var bodyHeight = rows * RowPitch;
        canvas.Width = width;
        canvas.Height = RoutesTop + bodyHeight;

        for (var c = 0; c < columns.Length; c++)
        {
            if (columns[c].Count == 0) continue;
            var caption = new TextBlock { Text = titles[c], FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Palette.Off };
            Canvas.SetLeft(caption, colX[c] + 2);
            canvas.Children.Add(caption);

            for (var i = 0; i < columns[c].Count; i++)
            {
                var node = columns[c][i];
                node.X = colX[c];
                node.W = colW[c];
                node.Y = RoutesTop + (i + 0.5) * bodyHeight / columns[c].Count - NodeHeight / 2;
                node.Box.Width = node.W;
                node.Box.Height = NodeHeight;
            }
        }

        // The longest column keeps its even spacing; every other column is pulled towards the nodes
        // it is linked to (average Y of its neighbours), so edges run mostly straight and cross less.
        var widest = Array.FindIndex(columns, c => c.Count == rows);
        for (var c = widest + 1; c < columns.Length; c++)
            PullTowards(columns[c], n => n.In.Select(e => e.From.Y), bodyHeight);
        for (var c = widest - 1; c >= 0; c--)
            PullTowards(columns[c], n => n.Out.Select(e => e.To.Y), bodyHeight);

        foreach (var node in graph.Nodes)
        {
            Canvas.SetLeft(node.Box, node.X);
            Canvas.SetTop(node.Box, node.Y);
        }

        // Edges: on a node with several links the attach points are spread vertically.
        static double Anchor(List<RouteEdge> list, RouteEdge edge, RouteNode node)
        {
            var step = Math.Min(7, (NodeHeight - 14) / list.Count);
            return node.Y + NodeHeight / 2 + (list.IndexOf(edge) - (list.Count - 1) / 2.0) * step;
        }

        var nodes = graph.Nodes;
        var edges = graph.Edges;
        foreach (var node in nodes)
        {
            node.Out.Sort((a, b) => a.To.Y.CompareTo(b.To.Y));
            node.In.Sort((a, b) => a.From.Y.CompareTo(b.From.Y));
        }

        foreach (var edge in edges)
        {
            var p0 = new Point(edge.From.X + edge.From.W, Anchor(edge.From.Out, edge, edge.From));
            var p1 = new Point(edge.To.X, Anchor(edge.To.In, edge, edge.To));
            var bend = (p1.X - p0.X) / 2;
            var figure = new PathFigure(p0,
                [new BezierSegment(new Point(p0.X + bend, p0.Y), new Point(p1.X - bend, p1.Y), p1, true)], false);
            edge.Line = new Path
            {
                Data = new PathGeometry([figure]),
                Stroke = edge.Color,
                StrokeThickness = 2,
                Opacity = 0.8,
                IsHitTestVisible = false,
            };
            canvas.Children.Add(edge.Line);
        }

        foreach (var node in nodes)
        {
            canvas.Children.Add(node.Box);
            // Hovering highlights the whole path that goes through the node.
            node.Box.MouseEnter += (_, _) => Highlight(nodes, edges, node.Groups);
            node.Box.MouseLeave += (_, _) => Highlight(nodes, edges, null);
        }
    }

    /// <summary>Moves each node to the average Y of its linked nodes, then spreads overlapping nodes apart.</summary>
    private static void PullTowards(List<RouteNode> column, Func<RouteNode, IEnumerable<double>> neighbours, double bodyHeight)
    {
        if (column.Count == 0) return;
        foreach (var node in column)
        {
            var ys = neighbours(node).ToList();
            if (ys.Count > 0) node.Y = ys.Average();
        }
        column.Sort((a, b) => a.Y.CompareTo(b.Y));

        const double pitch = NodeHeight + 10;
        var bottom = RoutesTop + bodyHeight - NodeHeight;
        for (var i = 0; i < column.Count; i++)
            column[i].Y = Math.Max(column[i].Y, i == 0 ? RoutesTop : column[i - 1].Y + pitch);
        for (var i = column.Count - 1; i >= 0; i--)
            column[i].Y = Math.Min(column[i].Y, i == column.Count - 1 ? bottom : column[i + 1].Y - pitch);
    }

    private static void Highlight(List<RouteNode> nodes, List<RouteEdge> edges, HashSet<int>? groups)
    {
        foreach (var node in nodes)
            node.Box.Opacity = groups == null || node.Groups.Overlaps(groups) ? 1 : 0.25;
        foreach (var edge in edges)
        {
            if (edge.Line == null) continue;
            var on = groups != null && groups.Contains(edge.Group);
            edge.Line.Opacity = groups == null ? 0.8 : on ? 1 : 0.12;
            edge.Line.StrokeThickness = on ? 3 : 2;
        }
    }

    private static Border MakeBox(string title, string? subtitle, string tip, Brush border, bool mono = false, Brush? subBrush = null)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = new TextBlock
        {
            Text = title,
            FontSize = mono ? 12 : 13,
            FontWeight = mono ? FontWeights.Normal : FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (mono) head.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        panel.Children.Add(head);
        if (!string.IsNullOrEmpty(subtitle))
            panel.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 11,
                Foreground = subBrush ?? Palette.Off,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });

        return new Border
        {
            Child = panel,
            Background = NodeFill,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 0, 10, 0),
            ToolTip = tip.Length > 0 ? tip : null,
        };
    }

    // ---------- Nginx: port -> domain -> folder -> handler ----------

    private List<NginxSite> _sites = [];
    private Dictionary<string, string> _hosts = new();
    private string _routesSignature = "";
    private double _routesWidth;

    public string RoutesHeader { get => Get(""); set => Set(value); }

    /// <summary>Text typed into the search box of the nginx graph: matches domain, port, folder or handler.</summary>
    public string RoutesFilter
    {
        get => Get("");
        set { if (Set(value) && _sites.Count > 0) DrawRoutes(); }
    }

    private bool MatchesRoutesFilter(NginxSite site)
    {
        if (_focusedSite != null) return SiteKey(site) == _focusedSite;
        var text = RoutesFilter.Trim();
        if (text.Length == 0) return true;
        return site.Names.Concat(site.Listens.Select(l => l.Port)).Concat(site.Backends.Select(b => b.Target))
            .Append(site.Root).Append(site.Return).Append(site.File)
            .Any(v => v.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Domain isolated by a click: only its path is drawn. null = all domains are shown.</summary>
    private string? _focusedSite;

    /// <summary>True while one domain is isolated; shows the "Show all" button.</summary>
    public bool RoutesFocused { get => Get(false); set => Set(value); }

    private static string SiteKey(NginxSite site) =>
        site.File + "|" + string.Join(",", site.Names) + "|" + string.Join(",", site.Listens.Select(l => l.Port));

    private void RoutesShowAll_Click(object sender, RoutedEventArgs e)
    {
        _focusedSite = null;
        RoutesFocused = false;
        DrawRoutes();
    }

    private void ApplyNginx(List<string> lines)
    {
        var sites = Nginx.Parse(lines)
            .OrderBy(s => s.Listens.Min(l => PortNumber(l.Port)))
            .ThenBy(s => s.Names.FirstOrDefault() ?? "")
            .ToList();
        var hosts = sites.Count == 0 ? new Dictionary<string, string>()
            : DemoMode ? Demo.Hosts
            : ReadWindowsHosts();

        RoutesHeader = T("Nginx — маршруты", "Nginx — routes")
                       + (sites.Count == 0 ? "" : T($" (сайтов: {sites.Count})", $" ({sites.Count} sites)"));
        // A broken config yields no sites at all: keep the section visible so the error can be read.
        SetSection(RoutesHeaderButton, RoutesBody, sites.Count > 0 || _nginxConfigBad);

        var signature = (L.English ? "en\n" : "ru\n") + string.Join("\n", lines) + "\n"
                        + string.Join(",", hosts.Select(h => h.Key + "=" + h.Value));
        if (signature == _routesSignature) return; // configuration unchanged, no redraw

        _routesSignature = signature;
        _sites = sites;
        if (_focusedSite != null && sites.All(s => SiteKey(s) != _focusedSite))
        {
            // the isolated domain is gone from the configuration
            _focusedSite = null;
            RoutesFocused = false;
        }
        _hosts = hosts;
        DrawRoutes();
    }

    private void RoutesBody_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_sites.Count > 0 && Math.Abs(RoutesWidth() - _routesWidth) > 1) DrawRoutes();
    }

    private double RoutesWidth() => Math.Max(RoutesBody.ActualWidth, 720);

    private static int PortNumber(string port) =>
        int.TryParse(port[(port.LastIndexOf(':') + 1)..], out var n) ? n : int.MaxValue;

    /// <summary>Windows hosts file: domain -> IP. Tells whether the domain will open in a browser.</summary>
    private static Dictionary<string, string> ReadWindowsHosts()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var path = System.IO.Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Split('#')[0];
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 1; i < parts.Length; i++) result.TryAdd(parts[i], parts[0]);
            }
        }
        catch
        {
            // hosts is not readable: just show no hint
        }
        return result;
    }

    private void DrawRoutes()
    {
        _routesWidth = RoutesWidth();
        var graph = new Graph(4);
        var ports = new Dictionary<string, RouteNode>();

        // Ports in ascending order so that edges cross less.
        foreach (var listen in _sites.Where(MatchesRoutesFilter).SelectMany(s => s.Listens).OrderBy(l => PortNumber(l.Port)))
            ports[listen.Port] = graph.Node(0, listen.Port, () => MakeBox(listen.Port, listen.Ssl ? "https" : "http",
                T("Порт, на котором nginx принимает запросы", "Port nginx listens on"), NodeBorder));

        for (var s = 0; s < _sites.Count; s++)
        {
            var site = _sites[s];
            if (!MatchesRoutesFilter(site)) continue;
            var color = RouteColors[s % RouteColors.Length];
            var domain = graph.Node(1, "site" + s, () => MakeDomainBox(site, color));

            foreach (var listen in site.Listens) graph.Edge(ports[listen.Port], domain, s, color);

            RouteNode? target = null;
            if (site.Root.Length > 0)
                target = graph.Node(2, site.Root, () => MakeBox(site.Root, null, site.Root, NodeBorder, mono: true));
            else if (site.Return.Length > 0)
                target = graph.Node(2, "return " + site.Return, () => MakeBox("↪ " + site.Return,
                    T("перенаправление", "redirect"), "return " + site.Return, NodeBorder));
            if (target != null) graph.Edge(domain, target, s, color);

            foreach (var backend in site.Backends)
                graph.Edge(target ?? domain, graph.Node(3, backend.Target, () => MakeBackendBox(backend)), s, color);
        }

        RenderGraph(RoutesCanvas, _routesWidth, [90, 240, 340, 190],
            [T("ПОРТ", "PORT"), T("ДОМЕН", "DOMAIN"), T("ПАПКА", "FOLDER"), T("ОБРАБОТЧИК", "HANDLER")], graph);
    }

    private Border MakeDomainBox(NginxSite site, Brush color)
    {
        var names = site.Names.Where(n => n != "_").ToList();

        // The address always carries the port nginx listens on: "food-app.local:81 · :8181".
        var portLabels = site.Listens
            .Select(l => PortNumber(l.Port) == int.MaxValue ? l.Port : ":" + PortNumber(l.Port)).Distinct().ToList();
        var title = (names.Count == 0 ? T("любой домен", "any domain") : string.Join(", ", names)) + portLabels[0]
                    + string.Concat(portLabels.Skip(1).Select(p => " · " + p));

        // Hint: is the domain in the Windows hosts file (otherwise the browser cannot open it).
        string subtitle;
        Brush? subBrush = null;
        var first = names.FirstOrDefault(HostName.IsMatch);
        if (first == null)
            subtitle = T("сервер по умолчанию", "default server");
        else if (_hosts.TryGetValue(first, out var ip))
            subtitle = "hosts → " + ip;
        else if (first == "localhost")
            subtitle = "localhost";
        else
        {
            subtitle = T("нет в hosts Windows", "not in Windows hosts");
            subBrush = Palette.Warn;
        }

        var listen = site.Listens[0];
        var port = PortNumber(listen.Port);
        var url = (listen.Ssl ? "https://" : "http://") + (first ?? "localhost")
                  + (port == int.MaxValue ? "" : ":" + port);

        var box = MakeBox(title, subtitle,
            T($"Файл: {site.File}\nКлик — показать только этот домен (ещё раз — вернуть все)\nДвойной клик — открыть {url}",
              $"File: {site.File}\nClick: show only this domain (click again to show all)\nDouble click: open {url}"),
            color, subBrush: subBrush);
        box.BorderThickness = new Thickness(4, 1, 1, 1);

        // Availability from Windows: HTTP status and response time, coloured by result.
        if (SiteHealth(site) is { } health && box.Child is StackPanel { Children: [_, TextBlock line] })
            line.Inlines.Add(new System.Windows.Documents.Run(" · " + health.Text) { Foreground = health.Brush });

        // Expiry of the https certificate; yellow three weeks before the end, red after it.
        if (CertInfo(site) is { } cert && box.Child is StackPanel { Children: [_, TextBlock certLine] })
            certLine.Inlines.Add(new System.Windows.Documents.Run(" · " + cert.Text) { Foreground = cert.Brush });

        // The domain box is a real button (keyboard and UI Automation can press it):
        // click isolates the domain in the graph (click again to bring the others back),
        // double click opens it in the browser.
        var button = new Button
        {
            Template = (ControlTemplate)FindResource("BareButton"),
            Content = box.Child,
            Padding = box.Padding,
            Cursor = Cursors.Hand,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "nginx-domain " + title);
        box.Child = null;
        box.Padding = new Thickness(0);
        box.Child = button;

        button.Click += (_, _) =>
        {
            _focusedSite = _focusedSite == SiteKey(site) ? null : SiteKey(site);
            RoutesFocused = _focusedSite != null;
            // Redraw after the click is fully handled: the redraw replaces the clicked button.
            Dispatcher.BeginInvoke(DrawRoutes);
        };
        // Right click: the same actions as a menu, plus the nginx configuration of this domain.
        var menu = new ContextMenu();
        void MenuItem(string text, Action action)
        {
            var entry = new MenuItem { Header = text };
            entry.Click += (_, _) => action();
            menu.Items.Add(entry);
        }
        MenuItem(T("Показать конфигурацию nginx", "Show nginx configuration"), () => ShowSiteConfig(site));
        MenuItem(T("Показать только этот домен", "Show only this domain"), () =>
        {
            _focusedSite = SiteKey(site);
            RoutesFocused = true;
            DrawRoutes();
        });
        MenuItem(T($"Открыть {url}", $"Open {url}"), () => OpenSite(url));
        button.ContextMenu = menu;

        button.MouseDoubleClick += (_, _) => OpenSite(url);
        return box;
    }

    private void OpenSite(string url)
    {
        if (DemoMode)
        {
            Log(T($"Демо-режим: {url} не открывается.", $"Demo mode: {url} is not opened."));
            return;
        }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log(url + ": " + ex.Message); }
    }

    /// <summary>Opens the configuration file that defines the site in the read-only viewer.</summary>
    private void ShowSiteConfig(NginxSite site)
    {
        var name = site.Names.FirstOrDefault(n => n != "_") ?? T("сервер по умолчанию", "default server");
        var file = site.File;
        var distro = SelectedDistro;
        new LogWindow(this, $"nginx · {name}", "cat " + file, async () =>
        {
            if (DemoMode) return Demo.SiteConfig(site);
            if (distro == null) return T("Дистрибутив не выбран.", "No distro selected.");
            if (!SafePath.IsMatch(file)) return T("Недопустимый путь к файлу: ", "Invalid file path: ") + file;
            var result = await Wsl.RunRootAsync(distro, $"cat -- '{file}' 2>&1", 15000);
            return result.TimedOut ? T("Таймаут: команда не ответила за 15 с.", "Timeout: no answer within 15 s.") : result.Output;
        }, scrollToEnd: false).Show();
    }

    /// <summary>"Configuration" button next to "Show all": the config of the domain that is isolated right now.</summary>
    private void RoutesConfig_Click(object sender, RoutedEventArgs e)
    {
        if (_sites.FirstOrDefault(s => SiteKey(s) == _focusedSite) is { } site) ShowSiteConfig(site);
    }

    private Border MakeBackendBox(NginxBackend backend)
    {
        var title = backend.Target;
        string subtitle;
        if (backend.Kind == "fastcgi" && title.StartsWith("unix:"))
        {
            // unix:/var/run/php/php8.5-fpm.sock → php8.5-fpm
            title = title[(title.LastIndexOf('/') + 1)..];
            if (title.EndsWith(".sock")) title = title[..^5];
            subtitle = T("FastCGI · unix-сокет", "FastCGI · unix socket");
        }
        else
        {
            var scheme = title.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) title = title[(scheme + 3)..];
            subtitle = backend.Kind == "proxy" ? T("прокси", "proxy") : backend.Kind;
            if (backend.Detail.Length > 0) subtitle += " → " + backend.Detail;
        }
        return MakeBox(title, subtitle, $"{backend.Kind}_pass {backend.Target}", NodeBorder);
    }

    // ---------- Supervisor: program -> project ----------

    private sealed record ProgramConf(string Command, string Directory, string User);

    private static readonly string[] ProjectMarkers =
        ["/bin/", "/vendor/", "/public/", "/artisan", "/scripts/", "/node_modules/", "/var/"];

    private Dictionary<string, ProgramConf> _programConf = new();
    private string _supervisorSignature = "";
    private double _supervisorWidth;

    private double SupervisorWidth() => Math.Max(ProgramsBody.ActualWidth, 720);

    private void ProgramsBody_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Programs.Count > 0 && Math.Abs(SupervisorWidth() - _supervisorWidth) > 1) DrawSupervisor();
    }

    /// <summary>Supervisor config lines: "[program:name]" and command= / directory= / user=.</summary>
    private void ApplySupervisorGraph(List<string> lines)
    {
        var conf = new Dictionary<string, ProgramConf>();
        string? name = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                name = line.StartsWith("[program:") ? line[9..].TrimEnd(']').Trim() : null;
                if (name != null) conf[name] = new ProgramConf("", "", "");
                continue;
            }
            var eq = line.IndexOf('=');
            if (name == null || eq <= 0) continue;
            var value = line[(eq + 1)..].Trim();
            conf[name] = line[..eq].Trim() switch
            {
                "command" => conf[name] with { Command = value },
                "directory" => conf[name] with { Directory = value },
                "user" => conf[name] with { User = value },
                _ => conf[name],
            };
        }

        var signature = (L.English ? "en\n" : "ru\n") + string.Join("\n", lines) + "\n"
                        + string.Join(",", Programs.Select(p => p.Name + "=" + p.State));
        if (signature == _supervisorSignature) return;

        _supervisorSignature = signature;
        _programConf = conf;
        DrawSupervisor();
    }

    /// <summary>Project folder and task from a command like "php /path/to/project/bin/console task ...".</summary>
    private static (string Project, string Task) ProjectOf(ProgramConf conf)
    {
        var tokens = conf.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.FindIndex(tokens, t => t.StartsWith('/') && t.Count(c => c == '/') >= 3
                                              && !t.StartsWith("/usr/") && !t.StartsWith("/bin/"));
        var task = at >= 0 && at + 1 < tokens.Length ? string.Join(" ", tokens.Skip(at + 1)) : conf.Command;

        if (conf.Directory.Length > 0) return (conf.Directory.TrimEnd('/'), task);
        if (at < 0) return ("", task);

        var path = tokens[at];
        foreach (var marker in ProjectMarkers)
        {
            var i = path.LastIndexOf(marker, StringComparison.Ordinal);
            if (i > 0) return (path[..i], task);
        }
        var slash = path.LastIndexOf('/');
        return (slash > 0 ? path[..slash] : path, task);
    }

    private void DrawSupervisor()
    {
        _supervisorWidth = SupervisorWidth();
        var graph = new Graph(2);
        var counts = new Dictionary<string, int>();
        var rows = new List<(Item Program, ProgramConf Conf, string Project, string Task)>();

        foreach (var program in Programs)
        {
            // a process group is named "program:process_00"
            var conf = _programConf.GetValueOrDefault(program.Name.Split(':')[0]) ?? new ProgramConf("", "", "");
            var (project, task) = ProjectOf(conf);
            rows.Add((program, conf, project, task));
            counts[project] = counts.GetValueOrDefault(project) + 1;
        }

        // Programs of one project are placed next to each other so that edges do not cross.
        rows = rows.OrderBy(r => r.Project.Length == 0).ThenBy(r => r.Project).ThenBy(r => r.Program.Name).ToList();

        for (var i = 0; i < rows.Count; i++)
        {
            var (program, conf, project, task) = rows[i];
            var details = new[] { program.State, conf.User, task }.Where(x => x.Length > 0);
            var box = MakeBox(program.Name, string.Join(" · ", details),
                conf.Command.Length > 0 ? conf.Command : program.Name, program.Brush);
            box.BorderThickness = new Thickness(4, 1, 1, 1);

            var from = graph.Node(0, program.Name, () => box);
            var to = graph.Node(1, project, () => project.Length > 0
                ? MakeBox(project, T($"программ: {counts[project]}", $"programs: {counts[project]}"), project, NodeBorder, mono: true)
                : MakeBox(T("проект не определён", "project unknown"),
                    T("в команде нет пути к проекту", "no project path in the command"), "", NodeBorder));
            graph.Edge(from, to, i, program.Brush); // edge colour = program state
        }

        RenderGraph(SupervisorCanvas, _supervisorWidth, [420, 440],
            [T("ПРОГРАММА", "PROGRAM"), T("ПРОЕКТ", "PROJECT")], graph);
    }
}
