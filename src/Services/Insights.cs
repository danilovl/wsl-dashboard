namespace WslDashboard.Services;

/// <summary>
/// The second, slower probe: processes, databases, cron, queues, application logs, certificates, disk usage.
/// It runs in the background about once a minute, so it never delays the main refresh.
/// Everything here only reads; nothing is changed inside the distro.
/// </summary>
public static class Insights
{
    /// <param name="projects">Project folders (already validated: no spaces or shell characters).</param>
    /// <param name="queues">"folder:user" pairs of Symfony projects whose workers consume messenger queues.</param>
    /// <param name="heavy">Also measure disk usage (du, docker system df, container sizes): slow, so only once in a while.</param>
    public static string BuildScript(IEnumerable<string> projects, IEnumerable<string> queues, bool heavy) =>
        (Light + (heavy ? Heavy : "") + "echo \"@@end\"\n")
        .Replace("__PROJECTS__", string.Join(" ", projects))
        .Replace("__QUEUES__", string.Join(" ", queues));

    private const string Light = """
        echo "@@top"
        ps -eo pid,user:16,%cpu,%mem,rss,comm --sort=-rss --no-headers 2>/dev/null | head -12
        echo "@@dstats"
        command -v docker >/dev/null 2>&1 && timeout 10 docker stats --no-stream --format '{{.Name}}|{{.CPUPerc}}|{{.MemUsage}}|{{.MemPerc}}' 2>/dev/null

        echo "@@mysql"
        if command -v mysql >/dev/null 2>&1; then
          # Ubuntu keeps a maintenance account for root in debian.cnf; plain "mysql" works with socket auth.
          my() {
            if [ -r /etc/mysql/debian.cnf ]; then timeout 8 mysql --defaults-file=/etc/mysql/debian.cnf -N -B -e "$1"
            else timeout 8 mysql -N -B -e "$1"; fi
          }
          if my "SELECT 1" >/dev/null 2>&1; then
            echo "ok|1"
            my "SHOW GLOBAL STATUS WHERE Variable_name IN ('Threads_connected','Uptime'); SELECT 'max_connections', @@max_connections; SELECT 'slow', COUNT(*) FROM information_schema.processlist WHERE command NOT IN ('Sleep','Daemon','Binlog Dump') AND time > 10;" 2>/dev/null | tr '\t' '|'
            my "SELECT 'db', table_schema, ROUND(SUM(data_length + index_length)) FROM information_schema.tables WHERE table_schema NOT IN ('information_schema','performance_schema','sys','mysql') GROUP BY table_schema ORDER BY 3 DESC LIMIT 12" 2>/dev/null | tr '\t' '|'
          else
            echo "ok|0"
            echo "err|$(my 'SELECT 1' 2>&1 | head -1 | cut -c1-200)"
          fi
        fi

        echo "@@pg"
        if command -v psql >/dev/null 2>&1 && id postgres >/dev/null 2>&1; then
          pg() { timeout 8 runuser -u postgres -- psql -AtX -F '|' -c "$1" 2>/dev/null; }
          if pg "select 1" >/dev/null 2>&1; then
            echo "ok|1"
            pg "select 'Threads_connected', count(*) from pg_stat_activity"
            pg "select 'max_connections', current_setting('max_connections')"
            pg "select 'slow', count(*) from pg_stat_activity where state = 'active' and now() - query_start > interval '10 seconds'"
            pg "select 'Uptime', floor(extract(epoch from now() - pg_postmaster_start_time()))"
            pg "select 'db', datname, pg_database_size(datname) from pg_database where not datistemplate order by 3 desc limit 12"
          else
            echo "ok|0"
          fi
        fi

        echo "@@redis"
        if command -v redis-cli >/dev/null 2>&1; then
          if [ "$(timeout 4 redis-cli ping 2>/dev/null | tr -d '\r')" = PONG ]; then
            echo "ok|1"
            timeout 4 redis-cli info 2>/dev/null | tr -d '\r' | grep -E '^(connected_clients|used_memory_human|uptime_in_seconds|db[0-9]+):' | sed 's/:/|/'
          else
            echo "ok|0"
          fi
        fi

        echo "@@certs"
        if command -v nginx >/dev/null 2>&1 && command -v openssl >/dev/null 2>&1; then
          timeout 6 nginx -T 2>/dev/null | awk '$1 == "ssl_certificate" { gsub(";", "", $2); print $2 }' | sort -u | while read -r f; do
            echo "$f|$(timeout 4 openssl x509 -enddate -noout -in "$f" 2>/dev/null | cut -d= -f2)"
          done
        fi

        echo "@@cron"
        for f in /etc/crontab /etc/cron.d/*; do
          # also the jobs switched off from this app: their lines start with a marker comment
          [ -f "$f" ] && grep -E '^([[:space:]]*[0-9*@]|#wsl-dashboard-off# )' "$f" | sed "s|^|sys\t$f\t|"
        done
        for f in /var/spool/cron/crontabs/*; do
          [ -f "$f" ] && grep -E '^([[:space:]]*[0-9*@]|#wsl-dashboard-off# )' "$f" | sed "s|^|user\t$(basename "$f")\t|"
        done
        echo "@@cronruns"
        # Last start of every job: "time<TAB>(user) CMD (command)". Cron does not log exit codes.
        journalctl -u cron --since "-2 days" -o short-iso --no-pager 2>/dev/null | grep ' CMD (' | tail -n 4000 \
          | awk '{ ts = $1; $1 = $2 = $3 = ""; sub(/^ +/, ""); last[$0] = ts } END { for (k in last) print last[k] "\t" k }'

        echo "@@projects"
        # Hours to look at: this one and the previous one, in local time and in UTC ("." matches "T" or a space).
        hours="$(date +%Y-%m-%d.%H)|$(date -d '1 hour ago' +%Y-%m-%d.%H)|$(date -u +%Y-%m-%d.%H)|$(date -u -d '1 hour ago' +%Y-%m-%d.%H)"
        for p in __PROJECTS__; do
          [ -d "$p" ] || continue
          echo "project|$p"
          logs=$(find "$p/var/log" "$p/storage/logs" -maxdepth 1 -name '*.log' -mmin -60 2>/dev/null)
          if [ -n "$logs" ]; then
            found=$(tail -q -n 4000 $logs 2>/dev/null | grep -aE "^\[($hours)" | grep -aE '\.(ERROR|CRITICAL|ALERT|EMERGENCY):')
            echo "errors|$(printf '%s\n' "$found" | grep -c .)"
            echo "last|$(printf '%s\n' "$found" | tail -1 | cut -c1-260)"
          else
            echo "errors|0"
          fi
        done

        echo "@@queues"
        for q in __QUEUES__; do
          p=${q%%:*}; u=${q##*:}
          [ -f "$p/bin/console" ] || continue
          echo "project|$p"
          (cd "$p" && timeout 25 runuser -u "$u" -- php bin/console messenger:stats --no-ansi 2>&1 </dev/null) \
            | grep -E '^[[:space:]]+[A-Za-z0-9_.-]+[[:space:]]+[0-9]+[[:space:]]*$' | awk '{ print "q|" $1 "|" $2 }'
        done

        """;

    private const string Heavy = """
        echo "@@ddf"
        command -v docker >/dev/null 2>&1 && timeout 20 docker system df --format '{{.Type}}|{{.TotalCount}}|{{.Size}}|{{.Reclaimable}}' 2>/dev/null
        echo "@@dsize"
        # Per container: the writable layer and, in brackets, the image it runs on ("12.3kB (virtual 512MB)").
        command -v docker >/dev/null 2>&1 && timeout 30 docker ps -a --size --format '{{.Names}}|{{.Size}}' 2>/dev/null
        echo "@@droot"
        # Where the daemon keeps its data. Docker Desktop keeps it in its own virtual disk (measured from Windows);
        # a daemon installed in this distro keeps it here, so the free space of that file system is what matters.
        if command -v docker >/dev/null 2>&1; then
          info=$(timeout 10 docker info --format '{{.DockerRootDir}}|{{.OperatingSystem}}' 2>/dev/null)
          dir=${info%%|*}
          case "$info" in
            *"Docker Desktop"*) echo "desktop" ;;
            /*) [ -d "$dir" ] && echo "$dir|$(df -B1 --output=size,avail "$dir" 2>/dev/null | tail -1 | awk '{ print $1 "|" $2 }')" ;;
          esac
        fi
        echo "@@du"
        {
          for d in __PROJECTS__ /var/log /var/lib/mysql /var/lib/postgresql /var/lib/docker /var/cache/apt /tmp /root \
                   /home/*/.cache /home/*/.npm /home/*/.composer /home/*/.nvm /home/*/.local; do
            [ -d "$d" ] && timeout 25 du -xs --block-size=1M "$d" 2>/dev/null
          done
          for p in __PROJECTS__; do
            for s in var/log var/cache storage/logs node_modules vendor; do
              [ -d "$p/$s" ] && timeout 20 du -xs --block-size=1M "$p/$s" 2>/dev/null
            done
          done
        } | sort -rn | awk '!seen[$2]++' | head -30

        """;
}
