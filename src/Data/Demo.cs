using System.Text;

namespace WslDashboard.Data;

/// <summary>
/// Made-up data for demo mode (screenshots, UI checks): a busy developer machine with a few dozen projects.
/// Same format as the output of <see cref="Wsl.ProbeScript"/>, so it goes through the regular parsing.
/// The data is generated from the project list below and is the same on every run.
/// </summary>
public static class Demo
{
    public const string Distro = "Ubuntu-24.04";

    private static readonly string[] Projects =
    [
        "shop", "blog", "crm", "billing", "analytics", "forum", "wiki", "helpdesk", "booking", "inventory",
        "payments", "newsletter", "cms", "lms", "portal", "gallery", "tracker", "reports", "auth", "search",
        "media", "chat", "survey", "docs", "status", "landing",
    ];

    private static readonly string[] PhpVersions = ["8.5", "8.3", "8.2"];

    /// <summary>"Windows hosts file" for the nginx graph; a few domains are missing on purpose.</summary>
    public static readonly Dictionary<string, string> Hosts = new(StringComparer.OrdinalIgnoreCase);

    public static readonly string Probe = Build();

    /// <summary>Output of the versions script: "key=first line of the tool's version output".</summary>
    public static readonly string[] Versions =
    [
        "php=PHP 8.5.1 (cli) (built: Nov 20 2026 10:14:22) (NTS)",
        "composer=Composer version 2.9.2 2026-10-30 14:02:11",
        "symfony=Symfony CLI version 5.12.0 (c) 2021-2026 Fabien Potencier",
        "node=v24.11.1", "npm=11.6.2", "yarn=1.22.22", "pnpm=10.20.0", "bun=1.3.2",
        "python=Python 3.12.3", "pip=pip 24.0 from /usr/lib/python3/dist-packages/pip (python 3.12)",
        "go=go version go1.25.4 linux/amd64",
        "java=openjdk version \"21.0.9\" 2026-10-20",
        "ruby=ruby 3.2.3 (2024-01-18 revision 52bb2ac0a6) [x86_64-linux-gnu]",
        "rust=rustc 1.91.1 (ed61e7d7e 2026-11-07)",
        "dotnet=10.0.100",
        "gcc=gcc (Ubuntu 13.3.0-6ubuntu2~24.04) 13.3.0", "make=GNU Make 4.3",
        "nginx=nginx version: nginx/1.24.0 (Ubuntu)",
        "apache=Server version: Apache/2.4.58 (Ubuntu)",
        "mysql=mysql  Ver 8.0.44-0ubuntu0.24.04.1 for Linux on x86_64 ((Ubuntu))",
        "postgresql=psql (PostgreSQL) 16.10 (Ubuntu 16.10-0ubuntu0.24.04.1)",
        "sqlite=3.45.1 2024-01-30 16:01:20",
        "redis=Redis server v=7.0.15 sha=00000000:0 malloc=jemalloc-5.3.0 bits=64",
        "memcached=memcached 1.6.24", "mongodb=db version v8.0.15",
        "docker=Docker version 28.3.2, build 578ccf6",
        "compose=Docker Compose version v2.39.1",
        "supervisor=4.2.5", "git=git version 2.43.0", "curl=curl 8.5.0 (x86_64-pc-linux-gnu)",
        "php-fpm8.2=PHP 8.2.29 (fpm-fcgi)", "php-fpm8.3=PHP 8.3.27 (fpm-fcgi)", "php-fpm8.5=PHP 8.5.1 (fpm-fcgi)",
        // Warnings: pending updates (apt) and release lines past their end of life.
        "pkg.php=php8.5-cli", "repo.php=https://ppa.launchpadcontent.net/ondrej/php/ubuntu",
        "upg.php8.5-cli=noble 8.5.3-1+ubuntu24.04.1",
        "pkg.mysql=mysql-client-core-8.0", "repo.mysql=http://security.ubuntu.com/ubuntu",
        "upg.mysql-client-core-8.0=noble-updates,noble-security 8.0.46-0ubuntu0.24.04.1",
        "pkg.curl=curl", "repo.curl=http://security.ubuntu.com/ubuntu",
        "upg.curl=noble-updates,noble-security 8.5.0-2ubuntu10.9",
        "pkg.git=git", "repo.git=http://archive.ubuntu.com/ubuntu", "upg.git=noble-updates 1:2.43.0-1ubuntu7.4",
        "pkg.nginx=nginx", "repo.nginx=http://archive.ubuntu.com/ubuntu", "eol.nginx=2025-04-23 1.24.0",
        "eol.ruby=2026-03-31 3.2.9", "eol.mongodb=2027-02-28 8.0.17", "eol.go=2027-08-11 1.25.5",
        "aptstamp=1795860000",
    ];

    // ---------- Background probe (format of the Insights script output) ----------

    /// <summary>Virtual disk files on the Windows side: title, path, size in megabytes.</summary>
    public static readonly List<(string Title, string Path, double Megabytes)> VirtualDisks =
    [
        ("WSL · Ubuntu-24.04 (ext4.vhdx)", @"C:\Users\dev\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu24.04LTS\LocalState\ext4.vhdx", 187_400),
        ("Docker Desktop (docker_data.vhdx)", @"C:\Users\dev\AppData\Local\Docker\wsl\disk\docker_data.vhdx", 92_150),
    ];

    /// <summary>Built on every call: cron run times are relative to "now".</summary>
    public static string Insights()
    {
        var sb = new StringBuilder();
        var now = DateTime.Now;

        sb.AppendLine("@@top");
        (string User, double Cpu, double Mem, int RssMb, string Name)[] top =
        [
            ("mysql", 3.1, 9.8, 3120, "mysqld"), ("elastic+", 12.4, 8.7, 2790, "java"), ("postgres", 0.9, 4.1, 1310, "postgres"),
            ("dev", 41.0, 3.6, 1150, "node"), ("www-data", 6.2, 2.9, 930, "php-fpm8.5"), ("redis", 0.4, 2.2, 705, "redis-server"),
            ("www-data", 2.8, 1.9, 610, "php"), ("dev", 0.7, 1.6, 512, "node"), ("root", 0.2, 1.1, 352, "dockerd"),
            ("mongodb", 0.3, 0.9, 288, "mongod"), ("root", 0.1, 0.5, 160, "supervisord"), ("www-data", 0.0, 0.3, 96, "nginx"),
        ];
        for (var i = 0; i < top.Length; i++)
            sb.AppendLine(FormattableString.Invariant($"{1200 + i * 211} {top[i].User} {top[i].Cpu} {top[i].Mem} {top[i].RssMb * 1024} {top[i].Name}"));

        sb.AppendLine("@@dstats");
        sb.AppendLine("analytics-elasticsearch-1|14.21%|2.61GiB / 31.2GiB|8.36%");
        sb.AppendLine("shop-mysql-1|2.40%|1.12GiB / 31.2GiB|3.59%");
        sb.AppendLine("portal-postgres-1|0.85%|612.4MiB / 31.2GiB|1.92%");
        sb.AppendLine("booking-mongo-1|0.62%|401.7MiB / 31.2GiB|1.26%");
        sb.AppendLine("shop-app-1|5.10%|288.3MiB / 31.2GiB|0.90%");
        sb.AppendLine("status-rabbitmq-1|1.33%|176.9MiB / 31.2GiB|0.55%");
        sb.AppendLine("shop-redis-1|0.21%|38.5MiB / 31.2GiB|0.12%");

        sb.AppendLine("@@mysql");
        sb.AppendLine("ok|1");
        sb.AppendLine("Threads_connected|34");
        sb.AppendLine("Uptime|187100");
        sb.AppendLine("max_connections|151");
        sb.AppendLine("slow|2");
        (string Name, double Gb)[] mysql = [("shop", 18.4), ("analytics", 9.7), ("crm", 4.2), ("billing", 2.6), ("forum", 1.1), ("shop_test", 0.4)];
        foreach (var (name, gb) in mysql) sb.AppendLine(FormattableString.Invariant($"db|{name}|{gb * 1073741824:0}"));

        sb.AppendLine("@@pg");
        sb.AppendLine("ok|1");
        sb.AppendLine("Threads_connected|12");
        sb.AppendLine("max_connections|100");
        sb.AppendLine("slow|0");
        sb.AppendLine("Uptime|187090");
        (string Name, double Gb)[] pg = [("portal", 6.3), ("tracker", 2.9), ("booking", 0.8)];
        foreach (var (name, gb) in pg) sb.AppendLine(FormattableString.Invariant($"db|{name}|{gb * 1073741824:0}"));

        sb.AppendLine("@@redis");
        sb.AppendLine("ok|1");
        sb.AppendLine("connected_clients|19");
        sb.AppendLine("used_memory_human|642.18M");
        sb.AppendLine("uptime_in_seconds|187120");
        sb.AppendLine("db0|keys=48211,expires=3120,avg_ttl=0");
        sb.AppendLine("db1|keys=902,expires=902,avg_ttl=0");

        // One certificate per https site: most are fine, one expires soon, one is already expired.
        sb.AppendLine("@@certs");
        var https = 0;
        for (var i = 0; i < Projects.Length; i += 3)
        {
            var end = (https++ % 5) switch { 1 => now.AddDays(9), 3 => now.AddDays(-4), _ => now.AddDays(120 + i * 11) };
            sb.AppendLine($"/etc/ssl/local/{Projects[i]}.local.crt|{end.ToUniversalTime().ToString("MMM d HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture)} GMT");
        }

        sb.AppendLine("@@cron");
        (string Kind, string Source, string Line, int MinutesAgo)[] cron =
        [
            ("sys", "/etc/crontab", "17 * * * * root cd / && run-parts --report /etc/cron.hourly", 38),
            ("sys", "/etc/crontab", "25 6 * * * root test -x /usr/sbin/anacron || { cd / && run-parts --report /etc/cron.daily; }", 690),
            ("sys", "/etc/cron.d/php", "09,39 * * * * root [ -x /usr/lib/php/sessionclean ] && /usr/lib/php/sessionclean", 16),
            ("sys", "/etc/cron.d/certbot", "0 */12 * * * root certbot -q renew", 355),
            ("user", "dev", "* * * * * cd /var/www/shop && php bin/console app:orders:sync", 0),
            ("user", "dev", "*/5 * * * * cd /home/dev/projects/blog && php artisan schedule:run", 3),
            ("user", "dev", "30 2 * * * /home/dev/bin/backup-databases.sh", 925),
            ("user", "dev", "0 4 * * 0 /home/dev/bin/rotate-uploads.sh", -1),
            ("user", "www-data", "*/15 * * * * php /var/www/gallery/bin/console app:thumbnails:generate", 11),
            ("user", "www-data", "@daily php /var/www/crm/bin/console app:reports:send", -1),
        ];
        foreach (var job in cron) sb.AppendLine($"{job.Kind}\t{job.Source}\t{job.Line}");
        sb.AppendLine("@@cronruns");
        foreach (var job in cron.Where(j => j.MinutesAgo >= 0))
        {
            var fields = job.Line.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var skip = fields[0].StartsWith('@') ? 1 : 5;
            var user = job.Kind == "sys" ? fields[skip] : job.Source;
            var command = string.Join(" ", fields.Skip(skip + (job.Kind == "sys" ? 1 : 0)));
            sb.AppendLine($"{now.AddMinutes(-job.MinutesAgo):yyyy-MM-ddTHH:mm:sszzz}\t({user}) CMD ({command})");
        }

        // Log errors and messenger queues per project.
        sb.AppendLine("@@projects");
        var queues = new StringBuilder();
        for (var i = 0; i < Projects.Length; i++)
        {
            if (Kind(i) > 1) continue; // PHP projects only
            var errors = (i % 7) switch { 0 => 0, 1 => 3, 5 => 41, 6 => 1, _ => 0 };
            sb.AppendLine($"project|{Folder(i)}");
            sb.AppendLine($"errors|{errors}");
            if (errors > 0)
                // The time stays the same within the hour, so "mark as read" holds between demo probes.
                sb.AppendLine($"last|[{now.Date.AddHours(now.Hour):yyyy-MM-ddTHH:mm:ss}] request.CRITICAL: Uncaught PHP Exception Doctrine\\DBAL\\Exception\\ConnectionException: \"An exception occurred in the driver: SQLSTATE[HY000] [2002] Connection refused\"");

            if (Kind(i) != 0) continue; // Symfony projects have messenger queues
            queues.AppendLine($"project|{Folder(i)}");
            queues.AppendLine($"q|async|{(i % 10 == 0 ? 0 : i * 37)}");
            queues.AppendLine($"q|scheduler_default|0");
            queues.AppendLine($"q|failed|{(i % 15 == 5 ? 7 : 0)}");
        }
        sb.AppendLine("@@queues");
        sb.Append(queues);

        sb.AppendLine("@@ddf");
        sb.AppendLine("Images|112|61.4GB|38.2GB (62%)");
        sb.AppendLine("Containers|62|2.31GB|1.07GB (46%)");
        sb.AppendLine("Local Volumes|27|24.9GB|6.42GB (25%)");
        sb.AppendLine("Build Cache|486|9.83GB|9.83GB");

        // Container sizes: the writable layer, then the image it runs on.
        sb.AppendLine("@@dsize");
        sb.AppendLine("analytics-elasticsearch-1|1.84GB (virtual 2.95GB)");
        sb.AppendLine("shop-mysql-1|2.1kB (virtual 803MB)");
        sb.AppendLine("shop-app-1|148MB (virtual 612MB)");
        sb.AppendLine("shop-nginx-1|1.09kB (virtual 52.4MB)");
        sb.AppendLine("shop-redis-1|0B (virtual 45.1MB)");
        sb.AppendLine("portal-postgres-1|63B (virtual 278MB)");
        sb.AppendLine("booking-mongo-1|12.4MB (virtual 902MB)");
        sb.AppendLine("status-rabbitmq-1|5.6MB (virtual 271MB)");
        sb.AppendLine("portainer|0B (virtual 312MB)");
        sb.AppendLine("@@droot");
        sb.AppendLine("desktop");

        sb.AppendLine("@@du");
        (int Mb, string Path)[] du =
        [
            (38_200, "/var/lib/docker"), (31_900, "/var/lib/mysql"), (12_650, "/var/www/shop"), (9_480, "/var/lib/postgresql"),
            (8_120, "/var/www/shop/var/log"), (6_310, "/home/dev/projects/analytics"), (4_870, "/home/dev/.cache"),
            (3_940, "/home/dev/projects/analytics/node_modules"), (2_760, "/home/dev/.npm"), (2_210, "/var/www/crm"),
            (1_830, "/var/log"), (1_420, "/var/www/shop/vendor"), (1_180, "/home/dev/projects/blog"), (960, "/var/www/shop/var/cache"),
            (640, "/home/dev/projects/blog/storage/logs"), (410, "/var/cache/apt"), (220, "/tmp"),
        ];
        foreach (var (mb, path) in du) sb.AppendLine($"{mb}\t{path}");

        sb.AppendLine("@@end");
        return sb.ToString();
    }

    /// <summary>Made-up configuration file of a demo site, in the usual nginx layout.</summary>
    public static string SiteConfig(NginxSite site)
    {
        var name = site.Names.FirstOrDefault() ?? "_";
        var sb = new StringBuilder();
        sb.AppendLine($"# {site.File}");
        sb.AppendLine("server {");
        foreach (var listen in site.Listens) sb.AppendLine($"    listen {listen.Port.TrimStart(':')}{(listen.Ssl ? " ssl" : "")};");
        sb.AppendLine($"    server_name {name};");
        if (site.Certificate.Length > 0)
        {
            sb.AppendLine($"    ssl_certificate     {site.Certificate};");
            sb.AppendLine($"    ssl_certificate_key {site.Certificate.Replace(".crt", ".key")};");
        }
        if (site.Return.Length > 0) sb.AppendLine($"    return {site.Return};");
        if (site.Root.Length > 0)
        {
            sb.AppendLine($"    root {site.Root};");
            sb.AppendLine("    index index.php index.html;");
            sb.AppendLine();
            sb.AppendLine("    location / {");
            sb.AppendLine("        try_files $uri /index.php$is_args$args;");
            sb.AppendLine("    }");
        }
        foreach (var backend in site.Backends)
        {
            sb.AppendLine();
            sb.AppendLine(backend.Kind == "fastcgi" ? "    location ~ \\.php$ {" : "    location / {");
            sb.AppendLine($"        {backend.Kind}_pass {backend.Target};");
            if (backend.Kind == "fastcgi")
            {
                sb.AppendLine("        include fastcgi_params;");
                sb.AppendLine("        fastcgi_param SCRIPT_FILENAME $realpath_root$fastcgi_script_name;");
            }
            else
            {
                sb.AppendLine("        proxy_set_header Host $host;");
                sb.AppendLine("        proxy_set_header X-Real-IP $remote_addr;");
            }
            sb.AppendLine("    }");
        }
        sb.AppendLine();
        sb.AppendLine($"    access_log /var/log/nginx/{name}.access.log;");
        sb.AppendLine($"    error_log  /var/log/nginx/{name}.error.log;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>Made-up answer of the "Details" button of the processes page.</summary>
    public static string ProcessDetails(string name, int pid) => $"""
            PID    PPID USER                      STARTED     ELAPSED %CPU %MEM    RSS CMD
        {pid,7}       1 mysql    Sun Nov 29 10:12:11 2026    09:48:04  3.1  9.8 3194880 /usr/sbin/{name}

        executable:        /usr/sbin/{name}
        working directory: /var/lib/mysql
        systemd unit:      mysql.service
        started by:        /sbin/init (pid 1)
        threads:           47
        open files:        213
        apt package:       mysql-server-core-8.0

        ===== listening ports =====
        LISTEN 0 151 127.0.0.1:3306  0.0.0.0:* users:(("{name}",pid={pid},fd=23))
        LISTEN 0 70  127.0.0.1:33060 0.0.0.0:* users:(("{name}",pid={pid},fd=21))

        ===== child processes =====
            PID USER     %CPU %MEM CMD
        """;

    /// <summary>Made-up answer of the "Details" button of the ports page.</summary>
    public static string PortDetails(int port) => $"""
        ===== sockets on port {port} =====
        LISTEN 0 511 0.0.0.0:{port} 0.0.0.0:* users:(("nginx",pid=901,fd=6),("nginx",pid=902,fd=6))

        ===== process 901 =====
            PID    PPID USER                      STARTED     ELAPSED   RSS CMD
            901       1 root     Sun Nov 29 10:12:13 2026    09:48:02 12440 nginx: master process /usr/sbin/nginx -g daemon on; master_process on;
        executable:        /usr/sbin/nginx
        working directory: /
        systemd unit:      nginx.service
        started by:        /sbin/init (pid 1)
        apt package:       nginx-core
        """;

    /// <summary>Made-up log text for the log viewer.</summary>
    public static string LogText(string title)
    {
        var now = DateTime.Now;
        var sb = new StringBuilder();
        string[] lines =
        [
            "INFO  Worker started, waiting for messages",
            "INFO  Received message App\\Message\\SyncOrder",
            "INFO  Message App\\Message\\SyncOrder handled in 184 ms",
            "WARN  Slow query (2.31 s): SELECT * FROM orders WHERE status = ?",
            "INFO  Received message App\\Message\\SendInvoice",
            "ERROR Connection refused: tcp://127.0.0.1:6379",
            "ERROR Retrying in 5 seconds (attempt 1 of 3)",
            "INFO  Connection restored",
            "INFO  Message App\\Message\\SendInvoice handled in 912 ms",
        ];
        for (var i = 0; i < 40; i++)
            sb.AppendLine($"{now.AddSeconds(-(40 - i) * 17):yyyy-MM-dd HH:mm:ss} {title}: {lines[i % lines.Length]}");
        return sb.ToString();
    }

    private static string Build()
    {
        var sb = new StringBuilder();
        sb.Append(Static);
        Ports(sb);
        Docker(sb);
        Supervisor(sb);
        Nginx(sb);
        sb.AppendLine("@@end");
        return sb.ToString();
    }

    /// <summary>Project kind decides its nginx handler: 0, 1 = PHP, 2 = node proxy, 3 = upstream proxy, 4 = static files.</summary>
    private static int Kind(int i) => i % 5;

    private static string Folder(int i) =>
        i % 3 == 0 ? $"/var/www/{Projects[i]}" : $"/home/dev/projects/{Projects[i]}";

    // ---------- Ports (format of "ss -ltnpH") and the nginx config test ----------

    private static void Ports(StringBuilder sb)
    {
        sb.AppendLine("@@ports");
        void Listen(string address, string process, int pid) =>
            sb.AppendLine($"LISTEN 0 511 {address} 0.0.0.0:* users:((\"{process}\",pid={pid},fd=6))");

        Listen("0.0.0.0:22", "sshd", 412);
        Listen("127.0.0.53%lo:53", "systemd-resolve", 188);
        Listen("0.0.0.0:80", "nginx", 901);
        Listen("[::]:80", "nginx", 901);
        Listen("0.0.0.0:443", "nginx", 901);
        Listen("127.0.0.1:3306", "mysqld", 733);
        Listen("127.0.0.1:33060", "mysqld", 733);
        Listen("127.0.0.1:5432", "postgres", 760);
        Listen("127.0.0.1:6379", "redis-server", 802);
        Listen("127.0.0.1:11211", "memcached", 815);
        Listen("0.0.0.0:8025", "mailpit", 840);
        Listen("0.0.0.0:1025", "mailpit", 840);
        Listen("127.0.0.1:7700", "meilisearch", 866);
        Listen("0.0.0.0:9000", "minio", 880);
        Listen("0.0.0.0:9100", "node_exporter", 893);
        Listen("127.0.0.1:9001", "supervisord", 640);
        for (var i = 0; i < Projects.Length; i++)
        {
            if (i % 7 == 3) Listen($"0.0.0.0:{8080 + i}", "nginx", 901);
            if (Kind(i) == 2) Listen($"127.0.0.1:{3000 + i}", "node", 2000 + i);
        }

        sb.AppendLine("@@nginxtest");
        sb.AppendLine("rc=0");
        sb.AppendLine("nginx: the configuration file /etc/nginx/nginx.conf syntax is ok");
        sb.AppendLine("nginx: configuration file /etc/nginx/nginx.conf test is successful");
    }

    // ---------- Docker: compose projects started from WSL and from Windows ----------

    private static void Docker(StringBuilder sb)
    {
        string[][] stacks =
        [
            ["app|php:8.5-fpm", "nginx|nginx:1.29-alpine", "mysql|mysql:8.4", "redis|redis:7.4-alpine"],
            ["app|node:22-alpine", "postgres|postgres:17-alpine"],
            ["app|php:8.3-fpm", "nginx|nginx:1.29-alpine", "postgres|postgres:17-alpine", "redis|redis:7.4-alpine",
                "worker|php:8.3-cli", "mailpit|axllent/mailpit:latest", "elasticsearch|elasticsearch:9.0.2"],
            ["api|python:3.13-slim", "worker|python:3.13-slim", "rabbitmq|rabbitmq:4-management", "minio|minio/minio:latest",
                "postgres|postgres:17-alpine"],
            ["web|node:22-alpine", "mongo|mongo:8", "redis|redis:7.4-alpine"],
        ];

        var lines = new List<string>();
        var groups = 0;
        for (var i = 0; i < Projects.Length; i += 2)
        {
            var name = Projects[i];
            var stack = stacks[groups % stacks.Length];
            var dir = groups % 5 == 3 ? $@"C:\Projects\{name}"
                : groups % 5 == 4 ? $"/mnt/d/projects/{name}"
                : Folder(i);

            for (var c = 0; c < stack.Length; c++)
            {
                var part = stack[c].Split('|');
                // Group states: all running, all stopped, partly running, one container restarting.
                var (state, status) = (groups % 4) switch
                {
                    0 => ("running", c == 2 ? "Up 2 days (healthy)" : "Up 2 days"),
                    1 => ("exited", c % 2 == 0 ? "Exited (0) 3 days ago" : "Exited (137) 3 days ago"),
                    2 => c % 2 == 0 ? ("running", "Up 6 hours") : ("exited", "Exited (255) 6 hours ago"),
                    _ => c == 1 ? ("restarting", "Restarting (1) 14 seconds ago") : ("running", "Up 41 minutes"),
                };
                lines.Add($"{name}-{part[0]}-1|{part[1]}|{state}|{status}|{name}|{dir}");
            }
            groups++;
        }

        // Containers started with plain "docker run", outside of any compose project.
        lines.Add("portainer|portainer/portainer-ce:2.27|running|Up 9 days||");
        lines.Add("watchtower|containrrr/watchtower:latest|running|Up 9 days (healthy)||");
        lines.Add("registry|registry:3|running|Up 9 days||");
        lines.Add("adminer|adminer:5|paused|Up 2 days (Paused)||");
        lines.Add("legacy-php74|php:7.4-fpm|exited|Exited (137) 3 weeks ago||");
        lines.Add("tmp-ubuntu-shell|ubuntu:24.04|created|Created||");
        lines.Add("old-selenium|selenium/standalone-chrome:4|dead|Dead||");

        var running = lines.Count(l => l.Split('|')[2] == "running");
        sb.AppendLine("@@docker");
        sb.AppendLine("installed=1");
        sb.AppendLine($"info=28.3.2|{running}|{lines.Count}|87");
        sb.AppendLine("@@containers");
        foreach (var line in lines) sb.AppendLine(line);
    }

    // ---------- Supervisor: queue workers and schedulers of the PHP and node projects ----------

    private static void Supervisor(StringBuilder sb)
    {
        var status = new List<string> { "installed=1" };
        var conf = new List<string>();
        var n = 0;

        void Add(string program, string command, string user, string? directory = null)
        {
            var line = (n++ % 9) switch
            {
                3 => $"{program,-34} STOPPED   Nov 27 08:41 PM",
                5 => $"{program,-34} BACKOFF   Exited too quickly (process log may have details)",
                7 => $"{program,-34} FATAL     Exited too quickly (process log may have details)",
                8 => $"{program,-34} STARTING",
                _ => $"{program,-34} RUNNING   pid {1200 + n * 37}, uptime {n % 3} days, {n % 24}:{n * 7 % 60:00}:{n * 13 % 60:00}",
            };
            status.Add(line);
            conf.Add($"[program:{program}]");
            conf.Add("command=" + command);
            if (directory != null) conf.Add("directory=" + directory);
            conf.Add("user=" + user);
        }

        for (var i = 0; i < Projects.Length && n < 24; i++)
        {
            var name = Projects[i];
            switch (Kind(i))
            {
                case 0: // Symfony
                    Add($"{name}-messenger-async", $"php {Folder(i)}/bin/console messenger:consume async --time-limit=3600", "www-data");
                    Add($"{name}-scheduler", $"php {Folder(i)}/bin/console messenger:consume scheduler_default", "www-data");
                    break;
                case 1: // Laravel
                    Add($"{name}-queue-default", $"php {Folder(i)}/artisan queue:work --queue=default", "www-data");
                    if (i % 2 == 0) Add($"{name}-horizon", $"php {Folder(i)}/artisan horizon", "www-data");
                    break;
                case 2: // node
                    Add($"{name}-websocket", $"node server.js --port={3000 + i}", "dev", Folder(i));
                    break;
            }
        }
        Add("backup-watcher", "/usr/local/bin/backup-watch --interval 300", "root");

        sb.AppendLine("@@supervisor");
        foreach (var line in status) sb.AppendLine(line);
        sb.AppendLine("@@supervisorconf");
        foreach (var line in conf) sb.AppendLine(line);
    }

    // ---------- Nginx: one site per project, plus a few redirects ----------

    private static void Nginx(StringBuilder sb)
    {
        sb.AppendLine("@@nginx");
        sb.AppendLine("# configuration file /etc/nginx/nginx.conf:");
        sb.AppendLine("http {");
        for (var i = 0; i < Projects.Length; i++)
            if (Kind(i) == 3)
                sb.AppendLine($"upstream {Projects[i]}_backend {{ server 127.0.0.1:{9100 + i}; server 127.0.0.1:{9200 + i}; }}");

        sb.AppendLine("# configuration file /etc/nginx/sites-enabled/default:");
        sb.AppendLine("server { listen 80 default_server; server_name _; root /var/www/html; }");

        for (var i = 0; i < Projects.Length; i++)
        {
            var name = Projects[i];
            var domain = name + ".local";
            if (i % 8 != 7) Hosts[domain] = "127.0.0.1"; // every eighth domain is "forgotten" in hosts

            sb.AppendLine($"# configuration file /etc/nginx/sites-enabled/{domain}:");
            if (i % 6 == 0)
                sb.AppendLine($"server {{ listen 80; server_name www.{domain}; return 301 http://{domain}$request_uri; }}");

            sb.AppendLine("server {");
            if (i % 7 == 3) sb.AppendLine($"    listen {8080 + i};");
            else sb.AppendLine("    listen 80;");
            if (i % 3 == 0)
            {
                sb.AppendLine("    listen 443 ssl;");
                sb.AppendLine($"    ssl_certificate /etc/ssl/local/{domain}.crt;");
            }
            if (i % 11 == 5) sb.AppendLine($"    listen {8100 + i};");
            sb.AppendLine($"    server_name {domain};");

            switch (Kind(i))
            {
                case 0 or 1:
                    sb.AppendLine($"    root {Folder(i)}/public;");
                    sb.AppendLine($"    location ~ \\.php$ {{ fastcgi_pass unix:/run/php/php{PhpVersions[i % PhpVersions.Length]}-fpm.sock; }}");
                    break;
                case 2:
                    sb.AppendLine($"    location / {{ proxy_pass http://127.0.0.1:{3000 + i}; }}");
                    break;
                case 3:
                    sb.AppendLine($"    location / {{ proxy_pass http://{name}_backend; }}");
                    break;
                default:
                    sb.AppendLine($"    root {Folder(i)}/dist;");
                    break;
            }
            sb.AppendLine("}");
        }
        sb.AppendLine("}");
    }

    // ---------- System, disks and services ----------

    private const string Static = """
        @@sys
        host=dev-workstation
        kernel=6.6.87.2-microsoft-standard-WSL2
        os=Ubuntu 24.04.2 LTS
        uptime=187260
        load=2.84 2.31 1.76
        mem=32736428 9182004
        disk=1081101176832 412316860416
        init=systemd
        @@disks
        /          1081101176832  412316860416
        /mnt/c     1023998783488  781204377600
        /mnt/d     4000650883072 3545394806784
        /mnt/e      512105934848  109744451584
        /mnt/f     2000263573504  312475648000
        /mnt/g      128035676160  121634029568
        @@unitfiles
        nginx.service enabled enabled
        mysql.service enabled enabled
        mariadb.service disabled enabled
        postgresql.service enabled enabled
        php8.2-fpm.service enabled enabled
        php8.3-fpm.service enabled enabled
        php8.5-fpm.service enabled enabled
        redis-server.service enabled enabled
        memcached.service enabled enabled
        cron.service enabled enabled
        supervisor.service enabled enabled
        docker.service enabled enabled
        ssh.service enabled enabled
        apache2.service enabled enabled
        rabbitmq-server.service disabled enabled
        elasticsearch.service enabled enabled
        mongod.service disabled enabled
        varnish.service disabled enabled
        @@units
        nginx.service loaded active running A high performance web server and a reverse proxy server
        mysql.service loaded active running MySQL Community Server
        postgresql.service loaded active exited PostgreSQL RDBMS
        php8.2-fpm.service loaded active running The PHP 8.2 FastCGI Process Manager
        php8.3-fpm.service loaded active running The PHP 8.3 FastCGI Process Manager
        php8.5-fpm.service loaded active running The PHP 8.5 FastCGI Process Manager
        redis-server.service loaded active running Advanced key-value store
        memcached.service loaded active running memcached daemon
        cron.service loaded active running Regular background program processing daemon
        supervisor.service loaded active running Supervisor process control system for UNIX
        docker.service loaded active running Docker Application Container Engine
        ssh.service loaded active running OpenBSD Secure Shell server
        apache2.service loaded failed failed The Apache HTTP Server
        elasticsearch.service loaded activating start Elasticsearch
        rabbitmq-server.service loaded inactive dead RabbitMQ Messaging Server
        mongod.service loaded failed failed MongoDB Database Server
        dbus.service loaded active running D-Bus System Message Bus
        rsyslog.service loaded active running System Logging Service
        systemd-journald.service loaded active running Journal Service
        systemd-logind.service loaded active running User Login Management
        systemd-resolved.service loaded active running Network Name Resolution
        systemd-timesyncd.service loaded active running Network Time Synchronization
        systemd-udevd.service loaded active running Rule-based Manager for Device Events and Files
        unattended-upgrades.service loaded active running Unattended Upgrades Shutdown
        containerd.service loaded active running containerd container runtime
        mailpit.service loaded active running Mailpit email testing tool
        fail2ban.service loaded active running Fail2Ban Service
        chrony.service loaded active running chrony, an NTP client/server
        snapd.service loaded active running Snap Daemon
        polkit.service loaded active running Authorization Manager
        packagekit.service loaded active running PackageKit Daemon
        wsl-pro.service loaded active running Bridge to Ubuntu Pro agent on Windows
        node-exporter.service loaded active running Prometheus Node Exporter
        meilisearch.service loaded active running Meilisearch search engine
        minio.service loaded active running MinIO object storage
        @@sysv

        """;
}
