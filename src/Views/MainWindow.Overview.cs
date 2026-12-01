using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WslDashboard.Views;

/// <summary>
/// The lower part of the overview page: load history (small charts), the biggest memory users,
/// a feed of events (what failed or recovered, and when) and one tile per nginx site.
/// History and events live only in memory, for as long as the app runs.
/// </summary>
public partial class MainWindow
{
    private const int HistoryPoints = 180; // 15 minutes at the default 5 second refresh
    private const int MaxEvents = 40;

    private readonly List<double> _histMem = [];
    private readonly List<double> _histLoad = [];
    private readonly List<double> _histResponse = [];
    private readonly List<double> _histIo = [];
    private DateTime _historyStart;

    /// <summary>Current disk throughput (read + write) in MB/s, set by the probe handling.</summary>
    private double _ioNow;

    public ObservableCollection<Item> TopProcesses { get; } = [];
    public ObservableCollection<Item> Events { get; } = [];
    public ObservableCollection<Item> SiteTiles { get; } = [];

    public string HistMemText { get => Get(""); set => Set(value); }
    public string HistLoadText { get => Get(""); set => Set(value); }
    public string HistResponseText { get => Get(""); set => Set(value); }
    public string HistIoText { get => Get(""); set => Set(value); }
    public string HistorySpan { get => Get(""); set => Set(value); }
    public bool HasNoEvents
    {
        get => Get(true);
        set { Set(value); HasEvents = !value; }
    }

    /// <summary>Shows the "Clear" button of the events card.</summary>
    public bool HasEvents { get => Get(false); set => Set(value); }
    public bool HasSites { get => Get(false); set => Set(value); }
    public bool NoTopProcesses { get => Get(true); set => Set(value); }

    // ---------- Load history ----------

    /// <summary>Adds one point per refresh: memory %, 1-minute load, probe response time, disk throughput.</summary>
    private void RecordHistory(Dictionary<string, string> sys, double responseMs)
    {
        double.TryParse((sys.GetValueOrDefault("load") ?? "").Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var load);

        if (_histMem.Count == 0)
        {
            _historyStart = DateTime.Now;
            if (DemoMode) SeedDemoHistory(load, responseMs);
        }

        Push(_histMem, MemPercent);
        Push(_histLoad, load);
        Push(_histResponse, responseMs);
        Push(_histIo, _ioNow);

        HistMemText = $"{MemPercent:0} %";
        HistLoadText = load.ToString("0.00");
        HistResponseText = $"{responseMs:0} {T("мс", "ms")}";
        HistIoText = $"{_ioNow:0.0} {T("МБ/с", "MB/s")}";

        var minutes = Math.Max(1, (int)Math.Round((DateTime.Now - _historyStart).TotalMinutes));
        HistorySpan = T($"за последние {minutes} мин", $"last {minutes} min");
        DrawHistory();
    }

    private static void Push(List<double> list, double value)
    {
        list.Add(value);
        if (list.Count > HistoryPoints) list.RemoveAt(0);
    }

    private void ClearHistory()
    {
        foreach (var list in new[] { _histMem, _histLoad, _histResponse, _histIo }) list.Clear();
        Events.Clear();
        HasNoEvents = true;
    }

    /// <summary>Demo mode starts with a ready-made history instead of a single point.</summary>
    private void SeedDemoHistory(double load, double responseMs)
    {
        _historyStart = DateTime.Now.AddMinutes(-12);
        var (mem, cpu, ms, io) = (MemPercent - 9, load * 0.6, responseMs, 6.0);
        for (var i = 0; i < 140; i++)
        {
            mem = Math.Clamp(mem + (_demoRandom.NextDouble() - 0.44) * 1.6, 35, 92);
            cpu = Math.Clamp(cpu + (_demoRandom.NextDouble() - 0.47) * 0.5, 0.2, 6);
            ms = Math.Clamp(ms + (_demoRandom.NextDouble() - 0.5) * 60, 120, 700);
            io = Math.Clamp(io + (_demoRandom.NextDouble() - 0.5) * 12, 0, 70);
            // a few spikes make the charts look like a real machine
            _histMem.Add(mem);
            _histLoad.Add(i is > 60 and < 72 ? cpu + 2.5 : cpu);
            _histResponse.Add(i % 37 == 0 ? ms + 900 : ms);
            _histIo.Add(i is > 95 and < 104 ? io + 80 : io);
        }

        if (Events.Count > 0) return;
        var now = DateTime.Now;
        (int MinutesAgo, Brush Brush, string Ru, string En)[] events =
        [
            (2, Palette.Bad, "portal.local — нет ответа", "portal.local — no response"),
            (9, Palette.Ok, "shop-messenger-async — восстановлено", "shop-messenger-async — recovered"),
            (11, Palette.Bad, "shop-messenger-async — supervisor: FATAL", "shop-messenger-async — supervisor: FATAL"),
            (26, Palette.Bad, "mongod — сервис: failed", "mongod — service: failed"),
            (41, Palette.Ok, "WSL снова отвечает (отклик 240 мс)", "WSL responds again (240 ms)"),
            (43, Palette.Bad, "WSL: дистрибутив завис", "WSL: the distro is hung"),
            (58, Palette.Warn, "forum — 41 ошибка в логах за час", "forum — 41 log errors in the last hour"),
            (95, Palette.Off, "Наблюдение начато", "Monitoring started"),
        ];
        foreach (var e in events.Reverse())
            Events.Insert(0, new Item { Name = now.AddMinutes(-e.MinutesAgo).ToString("HH:mm"), Kind = "event", State = T(e.Ru, e.En), Brush = e.Brush });
        HasNoEvents = false;
    }

    private void History_SizeChanged(object sender, SizeChangedEventArgs e) => DrawHistory();

    private void DrawHistory()
    {
        DrawSpark(HistMemCanvas, _histMem, MakeBrush("#BC8CFF"), 100);
        DrawSpark(HistLoadCanvas, _histLoad, MakeBrush("#D29922"), null);
        DrawSpark(HistResponseCanvas, _histResponse, MakeBrush("#3FB950"), null);
        DrawSpark(HistIoCanvas, _histIo, MakeBrush("#58A6FF"), null);
    }

    /// <summary>A small line chart with a faint fill; <paramref name="fixedMax"/> pins the scale (100 for percent).</summary>
    private static void DrawSpark(Canvas canvas, List<double> values, Brush brush, double? fixedMax)
    {
        canvas.Children.Clear();
        var (width, height) = (canvas.ActualWidth, canvas.ActualHeight);
        if (width < 10 || height < 10 || values.Count < 2) return;

        var max = fixedMax ?? Math.Max(values.Max() * 1.15, 0.001);
        var step = width / (HistoryPoints - 1);
        var start = width - (values.Count - 1) * step; // the newest point is at the right edge

        var line = new PointCollection(values.Count);
        for (var i = 0; i < values.Count; i++)
            line.Add(new Point(start + i * step, height - 1 - Math.Clamp(values[i] / max, 0, 1) * (height - 3)));

        var area = new PointCollection(line) { new Point(width, height), new Point(start, height) };
        canvas.Children.Add(new Polygon { Points = area, Fill = brush, Opacity = 0.13 });
        canvas.Children.Add(new Polyline { Points = line, Stroke = brush, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round });
    }

    // ---------- Events ----------

    private void AddEvent(Brush brush, string text)
    {
        Events.Insert(0, new Item { Name = DateTime.Now.ToString("HH:mm"), Kind = "event", State = text, Brush = brush });
        while (Events.Count > MaxEvents) Events.RemoveAt(Events.Count - 1);
        HasNoEvents = false;
    }

    /// <summary>"Clear" on the events card: empties the feed. The events live only in memory, nothing else is touched.</summary>
    private void ClearEvents_Click(object sender, RoutedEventArgs e)
    {
        Events.Clear();
        HasNoEvents = true;
    }

    // ---------- Site tiles ----------

    /// <summary>One tile per nginx site with its last HTTP answer; filled together with the summary.</summary>
    private void UpdateSiteTiles()
    {
        var tiles = new List<Item>();
        foreach (var site in _sites)
        {
            var name = (site.Names.FirstOrDefault(n => n != "_") ?? T("любой домен", "any domain"))
                       + (PortNumber(site.Listens[0].Port) is var port and not int.MaxValue ? ":" + port : "");
            if (tiles.Any(t => t.Name == name)) continue;
            var health = SiteHealth(site);
            tiles.Add(new Item
            {
                Name = name,
                Kind = "site",
                State = health?.Text ?? T("проверяется…", "checking…"),
                Brush = health?.Brush ?? Palette.Off,
            });
        }

        // Broken sites first: they are what the overview is opened for.
        Sync(SiteTiles, tiles.OrderBy(t => ReferenceEquals(t.Brush, Palette.Bad) ? 0 : ReferenceEquals(t.Brush, Palette.Warn) ? 1 : 2)
            .ThenBy(t => t.Name).ToList());
        HasSites = tiles.Count > 0;
    }
}
