using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WslDashboard.Services;

public sealed record RunResult(int ExitCode, string Output, bool TimedOut)
{
    public bool Ok => !TimedOut && ExitCode == 0;
}

public sealed record DistroInfo(string Name, string State, bool IsDefault);

public static class Wsl
{
    /// <summary>Collects the whole distro state in one call (runs as root).</summary>
    public const string ProbeScript = """
        echo "@@sys"
        echo "host=$(hostname)"
        echo "kernel=$(uname -r)"
        echo "os=$(. /etc/os-release 2>/dev/null; echo "$PRETTY_NAME")"
        echo "uptime=$(cut -d. -f1 /proc/uptime)"
        echo "load=$(cut -d' ' -f1-3 /proc/loadavg)"
        echo "mem=$(awk '/^MemTotal/{t=$2}/^MemAvailable/{a=$2}END{print t" "a}' /proc/meminfo)"
        echo "disk=$(df -B1 --output=size,used / | tail -1 | xargs)"
        echo "init=$(cat /proc/1/comm)"
        echo "io=$(awk '$3 ~ /^sd[a-z]+$/ {r+=$6; w+=$10} END{printf "%.0f %.0f", r, w}' /proc/diskstats)"
        echo "@@disks"
        df -B1 --output=target,size,used / /mnt/[a-z] 2>/dev/null | tail -n +2
        echo "@@unitfiles"
        systemctl list-unit-files --type=service --no-legend --plain --no-pager 2>/dev/null
        echo "@@units"
        systemctl list-units --type=service --all --no-legend --plain --no-pager 2>/dev/null
        echo "@@sysv"
        [ "$(cat /proc/1/comm)" = systemd ] || service --status-all 2>/dev/null
        echo "@@docker"
        if command -v docker >/dev/null 2>&1; then
          echo "installed=1"
          echo "info=$(timeout 6 docker info --format '{{.ServerVersion}}|{{.ContainersRunning}}|{{.Containers}}|{{.Images}}' 2>/dev/null)"
          echo "@@containers"
          timeout 6 docker ps -a --format '{{.Names}}|{{.Image}}|{{.State}}|{{.Status}}|{{.Label "com.docker.compose.project"}}|{{.Label "com.docker.compose.project.working_dir"}}' 2>/dev/null
        else
          echo "installed=0"
          echo "@@containers"
        fi
        echo "@@supervisor"
        if command -v supervisorctl >/dev/null 2>&1; then
          echo "installed=1"
          timeout 6 supervisorctl status 2>&1
        else
          echo "installed=0"
        fi
        echo "@@supervisorconf"
        cat /etc/supervisor/supervisord.conf /etc/supervisor/conf.d/*.conf /etc/supervisord.conf /etc/supervisord.d/*.ini 2>/dev/null | tr -d '\r' | grep -E '^[[:space:]]*(\[|(command|directory|user)[[:space:]]*=)'
        echo "@@ports"
        ss -ltnpH 2>/dev/null
        echo "@@nginxtest"
        if command -v nginx >/dev/null 2>&1; then out=$(timeout 6 nginx -t 2>&1); echo "rc=$?"; echo "$out"; fi
        echo "@@nginx"
        command -v nginx >/dev/null 2>&1 && timeout 6 nginx -T 2>/dev/null
        echo "@@end"
        """;

    /// <summary>
    /// Prints "key=first line of the version output" for every installed tool.
    /// Runs in a login shell of the default user, separately from the probe: some tools start slowly.
    /// </summary>
    public const string VersionsScript = """
        export PATH="$PATH:/usr/local/go/bin:$HOME/go/bin:$HOME/.local/bin:$HOME/.cargo/bin:$HOME/.symfony5/bin:$HOME/.bun/bin:$HOME/.deno/bin:/usr/sbin:/sbin"
        [ -s "$HOME/.nvm/nvm.sh" ] && . "$HOME/.nvm/nvm.sh" >/dev/null 2>&1
        # Which apt package owns the tool and which repository it comes from.
        origin() {
          p=$(dpkg -S "$(readlink -f "$(command -v "$2")")" 2>/dev/null | head -1 | cut -d: -f1)
          [ -n "$p" ] || return 0
          echo "pkg.$1=$p"
          echo "repo.$1=$(apt-cache policy "$p" 2>/dev/null | grep -m1 -oE 'https?://[^ ]+')"
        }
        v() {
          name=$1; shift
          command -v "$1" >/dev/null 2>&1 || return 0
          echo "$name=$(timeout 8 "$@" 2>&1 </dev/null | head -1)"
          origin "$name" "$1"
        }
        v php php -v
        v composer composer --version --no-ansi
        v symfony symfony version --no-ansi
        v node node -v
        v npm npm -v
        v yarn yarn -v
        v pnpm pnpm -v
        v bun bun --version
        v deno deno --version
        v python python3 --version
        v pip pip3 --version
        v go go version
        v java java -version
        v ruby ruby -v
        v rust rustc --version
        v dotnet dotnet --version
        v gcc gcc --version
        v make make --version
        v nginx nginx -v
        v apache apache2 -v
        v mysql mysql --version
        v postgresql psql --version
        v sqlite sqlite3 --version
        v redis redis-server --version
        v memcached memcached --version
        v mongodb mongod --version
        v docker docker --version
        v compose docker compose version
        v supervisor supervisord --version
        v git git --version
        v curl curl --version
        for f in /usr/sbin/php-fpm*; do
          [ -x "$f" ] || continue
          echo "$(basename "$f")=$(timeout 8 "$f" -v 2>&1 | head -1)"
          origin "$(basename "$f")" "$f"
        done
        # Updates apt already knows about: "upg.package=pocket new-version".
        apt list --upgradable 2>/dev/null | awk -F'[/ ]' 'NR>1 && NF>=3 {print "upg." $1 "=" $2 " " $3}'
        echo "aptstamp=$(stat -c %Y /var/lib/apt/periodic/update-success-stamp 2>/dev/null || stat -c %Y /var/cache/apt/pkgcache.bin 2>/dev/null)"
        true
        """;

    public static async Task<RunResult> RunAsync(IEnumerable<string> args, string? stdin = null, int timeoutMs = 15000)
    {
        var psi = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        // Without this wsl.exe prints its own messages in UTF-16.
        psi.Environment["WSL_UTF8"] = "1";
        foreach (var a in args) psi.ArgumentList.Add(a);

        var sb = new StringBuilder();
        void Append(string? line)
        {
            if (line == null) return;
            lock (sb) sb.AppendLine(line.Replace("\0", ""));
        }

        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => Append(e.Data);
        p.ErrorDataReceived += (_, e) => Append(e.Data);

        try
        {
            p.Start();
        }
        catch (Win32Exception ex)
        {
            return new RunResult(-1, "Не удалось запустить wsl.exe: " + ex.Message, false);
        }

        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        try
        {
            if (stdin != null) await p.StandardInput.WriteAsync(stdin.Replace("\r\n", "\n"));
            p.StandardInput.Close();
        }
        catch (IOException)
        {
            // the process exited before it read stdin
        }

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { /* already exited */ }
            lock (sb) return new RunResult(-1, sb.ToString(), true);
        }

        lock (sb) return new RunResult(p.ExitCode, sb.ToString(), false);
    }

    /// <summary>Runs a bash script inside the distro as root (no sudo or password needed).</summary>
    public static Task<RunResult> RunRootAsync(string distro, string script, int timeoutMs) =>
        RunAsync(["-d", distro, "-u", "root", "-e", "bash", "-s"], Sealed(script), timeoutMs);

    /// <summary>Runs an sh script as the default user.</summary>
    public static Task<RunResult> RunUserAsync(string distro, string script, int timeoutMs) =>
        RunAsync(["-d", distro, "-e", "sh", "-s"], Sealed(script), timeoutMs);

    /// <summary>
    /// Wraps a script so that no command in it can read the script itself.
    /// The script reaches the shell through stdin and the shell reads it line by line; a child process
    /// that reads stdin too (the "docker" stub of a stopped Docker Desktop does) would swallow the rest
    /// of the script and silently cut it short. Inside a function the whole text is parsed before
    /// anything runs, and the function gets an empty stdin.
    /// </summary>
    public static string Sealed(string script) =>
        "__wsl_dashboard_main() {\n" + script.Replace("\r\n", "\n").TrimEnd() + "\n}\n__wsl_dashboard_main </dev/null\n";

    private static readonly Regex DistroLine = new(@"^\s*(\*)?\s*(\S+)\s+(\S+)\s+(\d+)\s*$", RegexOptions.Compiled);

    public static List<DistroInfo> ParseDistros(string output)
    {
        var list = new List<DistroInfo>();
        foreach (var line in output.Split('\n'))
        {
            var m = DistroLine.Match(line.TrimEnd('\r'));
            if (m.Success) list.Add(new DistroInfo(m.Groups[2].Value, m.Groups[3].Value, m.Groups[1].Success));
        }
        return list;
    }

    /// <summary>Splits the ProbeScript output into sections by "@@name" markers.</summary>
    public static Dictionary<string, List<string>> SplitSections(string output)
    {
        var result = new Dictionary<string, List<string>>();
        List<string>? current = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("@@"))
            {
                current = [];
                result[line[2..].Trim()] = current;
            }
            else if (current != null && line.Length > 0)
            {
                current.Add(line);
            }
        }
        return result;
    }

    public static Dictionary<string, string> KeyValues(IEnumerable<string> lines)
    {
        var d = new Dictionary<string, string>();
        foreach (var l in lines)
        {
            var i = l.IndexOf('=');
            if (i > 0) d[l[..i]] = l[(i + 1)..];
        }
        return d;
    }
}
