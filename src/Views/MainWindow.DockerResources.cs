using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace WslDashboard.Views;

/// <summary>
/// What Docker costs: CPU and memory of the running containers, the space taken by images, containers,
/// volumes and build cache, and the free space left where Docker keeps its data. Everything comes from the
/// background probe (docker stats every minute, sizes every 10 minutes); the Docker page shows it as tiles
/// above the containers, and every container row gets its own CPU, memory and size.
/// </summary>
public partial class MainWindow
{
    private static readonly Regex SizeText = new(@"^\s*([\d.]+)\s*([kKMGTP]?i?B)\s*$", RegexOptions.Compiled);

    /// <summary>Tiles at the top of the Docker page.</summary>
    public ObservableCollection<Item> DockerTiles { get; } = [];
    public bool HasDockerTiles { get => Get(false); set => Set(value); }

    private sealed record ContainerUsage(double? Cpu, double? MemBytes, string Disk);

    /// <summary>"612.4MiB", "2.31GB", "12.3kB" → bytes; null when it cannot be read.</summary>
    private static double? ParseBytes(string text)
    {
        var m = SizeText.Match(text);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return null;
        var unit = m.Groups[2].Value.ToUpperInvariant();
        var power = unit[0] switch { 'K' => 1, 'M' => 2, 'G' => 3, 'T' => 4, 'P' => 5, _ => 0 };
        return value * Math.Pow(unit.Contains('I') ? 1024 : 1000, power);
    }

    private string Bytes(double bytes) => Size(bytes / 1048576);

    /// <summary>CPU and memory from docker stats, disk size from docker ps --size, by container name.</summary>
    private Dictionary<string, ContainerUsage> ContainerUsages()
    {
        var result = new Dictionary<string, ContainerUsage>();
        foreach (var p in Lines("dstats").Select(l => l.Split('|')))
        {
            if (p.Length < 4) continue;
            double? cpu = double.TryParse(p[1].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var c) ? c : null;
            result[p[0]] = new ContainerUsage(cpu, ParseBytes(p[2].Split('/')[0]), "");
        }
        foreach (var p in Lines("dsize").Select(l => l.Split('|', 2)))
        {
            if (p.Length < 2) continue;
            // "12.3kB (virtual 512MB)": the first part is what the container itself wrote.
            var own = p[1].Split('(')[0].Trim();
            result[p[0]] = (result.GetValueOrDefault(p[0]) ?? new ContainerUsage(null, null, "")) with { Disk = own };
        }
        return result;
    }

    /// <summary>Puts CPU, memory and size in front of the image and status of every container row.</summary>
    private void AddContainerUsage(List<Item> containers, Dictionary<string, ContainerUsage> usage)
    {
        foreach (var c in containers)
        {
            if (!usage.TryGetValue(c.Name, out var u)) continue;
            var parts = new List<string>();
            if (c.State == "running" && u.Cpu is { } cpu) parts.Add($"CPU {cpu:0.0} %");
            if (c.State == "running" && u.MemBytes is { } mem) parts.Add("RAM " + Bytes(mem));
            if (u.Disk.Length > 0) parts.Add(T("диск ", "disk ") + u.Disk);
            if (parts.Count > 0) c.Info = string.Join(" · ", parts) + " · " + c.Info;
        }
    }

    /// <summary>"· CPU 3.1 % · RAM 640 MB" for a compose group ("" when nothing in it is running or measured).</summary>
    private string GroupUsage(IEnumerable<Item> group, Dictionary<string, ContainerUsage> usage)
    {
        var running = group.Where(c => c.State == "running").Select(c => usage.GetValueOrDefault(c.Name)).OfType<ContainerUsage>().ToList();
        if (running.Count == 0) return "";
        return $" · CPU {running.Sum(u => u.Cpu ?? 0):0.0} % · RAM {Bytes(running.Sum(u => u.MemBytes ?? 0))}";
    }

    /// <summary>The tiles: load of the running containers, what takes the space, and how much space is left.</summary>
    private void ApplyDockerTiles(bool dockerRunning, Dictionary<string, ContainerUsage> usage, int runningCount)
    {
        var tiles = new List<Item>();
        if (dockerRunning)
        {
            // ----- Load -----
            var stats = Lines("dstats").Select(l => l.Split('|')).Where(p => p.Length >= 4).ToList();
            if (stats.Count > 0)
            {
                var cpu = usage.Values.Sum(u => u.Cpu ?? 0);
                var mem = usage.Values.Sum(u => u.MemBytes ?? 0);
                var limit = ParseBytes(stats[0][2].Split('/').Last()) ?? 0;
                tiles.Add(Tile(T("Процессор", "CPU"), $"{cpu:0.0} %",
                    T($"запущено контейнеров: {runningCount} · 100 % = одно ядро", $"running containers: {runningCount} · 100 % = one core"),
                    cpu >= 300 ? Palette.Warn : Palette.Wsl));
                tiles.Add(Tile(T("Память", "Memory"), Bytes(mem),
                    limit > 0 ? T($"из {Bytes(limit)} доступных Docker ({mem / limit * 100:0} %)", $"of {Bytes(limit)} available to Docker ({mem / limit * 100:0} %)") : "",
                    limit > 0 && mem / limit >= 0.85 ? Palette.Warn : Palette.Wsl));
            }

            // ----- Space: images, containers, volumes, build cache -----
            foreach (var p in Lines("ddf").Select(l => l.Split('|')).Where(p => p.Length >= 4))
            {
                var title = p[0] switch
                {
                    "Images" => T("Образы", "Images"),
                    "Containers" => T("Контейнеры", "Containers"),
                    "Local Volumes" => T("Тома", "Volumes"),
                    "Build Cache" => T("Кэш сборки", "Build cache"),
                    _ => p[0],
                };
                // docker prints "61.4GB" and "38.2GB (62%)": shown in the same units as the rest of the app.
                var reclaimBytes = ParseBytes(p[3].Split('(')[0]);
                var reclaim = reclaimBytes is { } r ? Bytes(r) : p[3];
                tiles.Add(Tile(title, ParseBytes(p[2]) is { } s ? Bytes(s) : p[2],
                    T($"объектов: {p[1]}", $"{p[1]} objects") + (reclaimBytes is > 0 ? T($" · можно освободить {reclaim}", $" · {reclaim} can be freed") : ""),
                    Palette.Off));
            }

            // ----- Where the data lives and how much room is left -----
            var root = Lines("droot").FirstOrDefault() ?? "";
            if (root == "desktop")
            {
                // Docker Desktop: its virtual disk on the Windows side and the free space of that Windows drive.
                var disk = (DemoMode ? Demo.VirtualDisks : FindVirtualDisks()).FirstOrDefault(d => d.Title.StartsWith("Docker Desktop"));
                if (disk.Path != null)
                {
                    tiles.Add(Tile(T("Диск Docker Desktop", "Docker Desktop disk"), Size(disk.Megabytes),
                        T("файл ", "file ") + Path.GetFileName(disk.Path) + T(" · сам не уменьшается", " · does not shrink by itself"),
                        disk.Megabytes > 100 * 1024 ? Palette.Warn : Palette.Off));
                    var drive = char.ToUpperInvariant(disk.Path[0]) + ":";
                    if (DriveFree(disk.Path) is var (free, total))
                        tiles.Add(FreeTile(T($"Свободно на {drive}", $"Free on {drive}"), free, total));
                }
            }
            else if (root.Split('|') is [var dir, var sizeText, var availText]
                     && double.TryParse(sizeText, out var size) && double.TryParse(availText, out var avail) && size > 0)
            {
                tiles.Add(FreeTile(T("Свободно для данных", "Free for data"), avail, size, dir));
            }
        }

        Sync(DockerTiles, tiles);
        HasDockerTiles = tiles.Count > 0;
    }

    private Item FreeTile(string title, double free, double total, string? where = null)
    {
        var percent = free / total * 100;
        return Tile(title, Bytes(free),
            T($"из {Bytes(total)} ({percent:0} % свободно)", $"of {Bytes(total)} ({percent:0} % free)") + (where != null ? " · " + where : ""),
            percent < 5 ? Palette.Bad : percent < 10 ? Palette.Warn : Palette.Ok);
    }

    private static Item Tile(string title, string value, string detail, System.Windows.Media.Brush brush) =>
        new() { Name = title, Kind = "tile", State = value, Info = detail, Brush = brush };

    /// <summary>Free and total bytes of the Windows drive that holds the file; null when it cannot be read.</summary>
    private (double Free, double Total)? DriveFree(string file)
    {
        if (DemoMode) return (226.1 * 1073741824, 953.7 * 1073741824); // matches drive C: of the demo probe
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(file)!);
            return drive.IsReady ? (drive.AvailableFreeSpace, drive.TotalSize) : null;
        }
        catch
        {
            return null;
        }
    }
}
