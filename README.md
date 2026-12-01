# WSL Dashboard

A small Windows app (WPF, .NET 10) that shows the state of WSL and lets you manage the services inside a distro with one click.

![Overview](docs/screenshots/01-overview.png)

## Requirements

- Windows 10/11 with WSL 2
- To run: [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- To build: .NET 10 SDK

## Features

- **WSL health** — running, stopped or hung (when `wsl -l -v` or the distro itself does not answer within the timeout); response time, kernel, uptime, load.
- **Side menu** — one page per area (overview, services, nginx, supervisor, Docker, databases, projects, cron, processes, disk space, packages, ports); every entry shows a status colour and a counter.
- **Summary** — on the overview page: one status line per area (click it to open the page) and a list of everything that needs attention. A line can be dismissed (hidden from the list) and brought back later.
- **Load history** — small charts of memory, CPU load, WSL response time and disk throughput for the last 15 minutes.
- **Events** — a feed of what failed or recovered and when (WSL, services, sites, supervisor programs, containers), kept while the app runs.
- **Sites at a glance** — one tile per nginx site with its last HTTP status, broken ones first; plus the top memory users.
- **Resources** — two separate blocks: memory (used inside Linux and taken by the WSL virtual machine in Windows, the `vmmemWSL` process) and disks (`/` and the Windows drives under `/mnt/c`, `/mnt/d`, … with the current read/write speed).
- **Services** — nginx, mysql, cron, php-fpm, supervisor, apache2 and other well-known ones, split into active and not active, with the package version on the card; Start / Restart / Stop / Reload / Status buttons. A failed service also gets **Reset failed** (clear the red state) and **Disable** (stop starting it with WSL).
- **Installed packages** — versions of PHP, Composer, Node.js, Python, Go, MySQL, Docker and others, with warnings: a security update that is not installed, a newer version available, or a release line that is no longer supported.
- **Nginx routes** — a graph *port → domain → site folder → handler (php-fpm / proxy)*. Every domain shows whether it is in the Windows hosts file and what it answers (HTTP status and time). Click a domain to keep only its path, double click to open it in the browser, right click to see its nginx configuration file. The result of `nginx -t` is always visible, and the configuration is tested automatically before nginx is reloaded or restarted.
- **Ports** — which process listens on which port (`ss -ltnp`) and whether the port answers from Windows through localhost; **Details** tells what the program is (command line, executable, folder, service, parent), **Kill** ends it.
- **Supervisor** — status of every program, buttons per program and `Reread` / `Update` / `Restart all` / `Stop all`; a graph *program → project* (the project folder comes from `command` / `directory` in the config).
- **Docker** — is the daemon reachable, its version; containers grouped by compose project, with a label telling whether the project was started from WSL or from Windows; buttons per project and per container.
- **Logs** — a **Logs** button on every service (`journalctl -u`), supervisor program (its stderr and stdout), container (`docker logs`) and for the nginx `error.log`; shown in a separate window with a refresh button.
- **Processes** — the biggest memory and CPU users inside WSL, with **Details** and **Kill** per process, and the load of every running container (`docker stats`).
- **Disk space** — size of the WSL and Docker Desktop virtual disks on the Windows side, Docker images / volumes / build cache (`docker system df`), the heaviest folders (projects, their logs and caches, database data); clean-up buttons that ask for confirmation.
- **Databases** — MySQL / MariaDB, PostgreSQL and Redis: does the server answer queries, connections, long-running queries, size of every database. **Clear** empties a database and **Drop** removes it: both write a compressed backup to `/var/backups/wsl-dashboard` first and require typing the database name.
- **SSL certificates** — expiry date of the certificate of every https site in the nginx graph; yellow three weeks before the end, red after it.
- **Cron** — all jobs from `/etc/crontab`, `/etc/cron.d` and user crontabs, with the time each one last started; **Run now** executes a job by hand, **Disable** / **Enable** switches it off and on (its line is commented out, not deleted).
- **Projects** — errors (level ERROR and above) in the project logs within the last hour, and the number of waiting and failed Symfony Messenger messages; a notification on a sudden burst of errors.
- **Filters and search** — All / Active / Not active / With problems in the services, supervisor and Docker sections; text search in Docker, supervisor and the nginx graph.
- **Quick actions** — run `bin/start-server.sh` and `bin/stop-server.sh`, restart or shut down WSL (`wsl --shutdown`), start the distro.
- **Command log** — the output of every command that was run (hidden while empty).
- **Refresh** — the header shows the seconds left until the next automatic refresh; the **Refresh** button re-reads the data of the open page right away and shows its progress. The interval and the on/off switch are in the settings.
- **One broken area does not stop the rest** — if the data of one page cannot be processed, the others keep refreshing, and that page is marked with `!` and shows the error.
- **Settings dialog** — script paths, auto-refresh interval, WSL autostart, background mode and 15 popular `.wslconfig` options, without editing files by hand.
- **WSL autostart** — if the distro is stopped, the app starts it on launch.
- **Background mode** — closing the window keeps the app in the tray, where it goes on polling; a Windows notification appears when WSL stops answering or a service, site, supervisor program or container fails. Can start together with Windows, straight into the tray.
- **Demo mode** — the **Demo** button fills the window with a large set of made-up data for screenshots and UI checks; no commands are executed.
- **Two languages** — English and Russian, switched in the window header.

## Screenshots

Full-size originals: [`docs/screenshots/origin`](docs/screenshots/origin).

### The window

![The window](docs/screenshots/00-window.png)

### Services

![Services](docs/screenshots/02-services.png)

### Nginx routes

![Nginx routes](docs/screenshots/03-nginx.png)

One domain isolated with a click:

![One domain](docs/screenshots/20-nginx-one-domain.png)

### Supervisor

![Supervisor](docs/screenshots/04-supervisor.png)

### Docker

![Docker](docs/screenshots/05-docker.png)

### Databases

![Databases](docs/screenshots/06-databases.png)

### Projects: log errors and queues

![Projects](docs/screenshots/07-projects.png)

### Cron

![Cron](docs/screenshots/08-cron.png)

### Processes

![Processes](docs/screenshots/09-processes.png)

### Disk space

![Disk space](docs/screenshots/10-disk.png)

### Installed packages

![Installed packages](docs/screenshots/11-packages.png)

### Ports

![Ports](docs/screenshots/12-ports.png)

### Other running services

![Other services](docs/screenshots/13-other.png)

### Log viewer

![Log viewer](docs/screenshots/22-logs.png)

### Settings

![Settings](docs/screenshots/21-settings.png)


## Building the exe

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.

The quick way is `build.bat` in the project folder (double click it, or run it from a terminal):

| Command | Result |
|---|---|
| `build.bat` | regular build → `publish\WslDashboard.exe` |
| `build.bat run` | the same, then starts the app |
| `build.bat standalone` | one self-contained file → `dist\WslDashboard.exe` |

It closes a running copy of the app first, because a running exe cannot be replaced. The same builds by hand, from PowerShell in the project folder:

**Regular build** — one small file (about 0.6 MB); the PC that runs it needs the .NET 10 Desktop Runtime:

```powershell
dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

The result is a single `publish\WslDashboard.exe`. It does not depend on any file next to it, so it can be copied or moved anywhere (the desktop, another PC with the runtime installed).

**Standalone build** — one file of about 140 MB that runs on any 64-bit Windows 10/11 without installing .NET:

```powershell
dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

The result is a single `dist\WslDashboard.exe` that can be copied anywhere.

If the build fails with `file is being used by another process`, the app is still running — close it first:

```powershell
Get-Process WslDashboard -ErrorAction SilentlyContinue | Stop-Process -Force
```

To run from source without building an exe:

```powershell
dotnet run --project src
```

## Project layout

```
WslDashboard.slnx     solution file
src/                  the application (WslDashboard.csproj)
  Assets/             icon
  Models/             data classes
  Services/           running wsl.exe, probe scripts, parsers
  Localization/       interface texts (English and Russian)
  Data/               made-up data for the demo mode
  Views/              windows and their logic
docs/screenshots/     pictures for this README
```

## How it works

- Every command runs through `wsl.exe -d <distro> -u root`, so no `sudo` password is needed. The server start/stop scripts also run as root, from the user's home directory.
- The state is collected by one bash script (`ProbeScript` in `src/Services/Wsl.cs`) that is passed to WSL through stdin.
- Polling never starts a stopped distro — only the app launch (when autostart is on) or the **Start distro** button does.
- **Restart WSL** and **Shut down WSL** stop every distro, including Docker Desktop, and ask for confirmation.
- Package versions are read separately, once every 10 minutes. Update warnings come from apt inside the distro; end-of-life dates come from [endoflife.date](https://endoflife.date) once a day — only product names (php, nginx, …) are sent.
- Site availability is checked from Windows once a minute with a real `GET /` request to each nginx site, so these requests appear in the nginx logs.
- A second, slower probe runs in the background about once a minute (processes, databases, cron, queues, log errors, certificates) and measures folder sizes every 10 minutes. It only reads. MySQL is queried through the maintenance account from `/etc/mysql/debian.cnf`; queue sizes come from `php bin/console messenger:stats`, run as the user of the supervisor program.

## Settings

Everything is changed in the dialog opened by the **⚙ Settings** button in the header; no files need to be edited by hand.

App settings are stored in `%AppData%\WslDashboard\settings.json` and apply right after saving. WSL options are written to `%UserProfile%\.wslconfig` (only the changed keys; other lines are kept) and apply after WSL is restarted.

| Setting | Default | Description |
|---|---|---|
| `Language` | Windows language | `RU` or `EN` |
| `AutoStartWsl` | `true` | Start a stopped distro when the app starts |
| `Distro` | default distro | Which distro to show |
| `StartScript` | `bin/start-server.sh` | Server start script (relative to the home directory, or absolute) |
| `StopScript` | `bin/stop-server.sh` | Server stop script |
| `RefreshSeconds` | `5` | Auto-refresh interval |
| `AutoRefresh` | `true` | Whether auto-refresh is on |
| `MinimizeToTray` | `true` | Closing the window hides it to the tray; exit through the tray menu |
| `Notifications` | `true` | Windows notifications about failures |

**Start with Windows** is not stored in the file: it adds `WslDashboard.exe --background` to the current user's `Run` registry key.

## License

WSL Dashboard is open-sourced software licensed under the [MIT license](https://opensource.org/licenses/MIT).
