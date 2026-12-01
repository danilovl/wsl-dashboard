# AGENTS.md

Instructions for AI agents working with this repository.

## Project

WSL Dashboard is a WPF app (.NET 10, `net10.0-windows`) for Windows: it shows the state of WSL, Docker, supervisor, nginx and systemd services and manages them. The interface is in English and Russian.

## Commands

Run them from the repository root:

```powershell
dotnet build                                 # check that it compiles (uses WslDashboard.slnx)
build.bat                                    # build publish\WslDashboard.exe (one file that can be moved anywhere)
dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish   # the same by hand
publish\WslDashboard.exe --screenshots docs\screenshots   # regenerate README pictures (demo data)
```

`build.bat` wraps the publish commands (`build.bat`, `build.bat run`, `build.bat standalone`) and closes a running copy first. It must keep CRLF line endings.

Close a running `WslDashboard.exe` before publishing by hand, otherwise the file is locked:

```powershell
Get-Process WslDashboard -ErrorAction SilentlyContinue | Stop-Process -Force
```

There are no tests. To verify a change, run the exe and check that the data matches the real state of WSL.

## Structure

```
WslDashboard.slnx        solution file
src/                     the application project (WslDashboard.csproj)
  App.xaml(.cs)          Fluent theme (ThemeMode="Dark"), shared styles, command line switches
  GlobalUsings.cs        global usings for the folders below
  Assets/                app.ico
  Models/                data classes
  Services/              everything that talks to WSL or parses its output
  Localization/          interface texts in two languages
  Data/                  made-up demo data
  Views/                 windows and their logic
docs/screenshots/        README pictures (1000 px) and origin/ (full size)
publish/                 build output (not in git)
```

Folders are namespaces: `WslDashboard.Models`, `WslDashboard.Services`, `WslDashboard.Localization`, `WslDashboard.Data`, `WslDashboard.Views`. One public type per file in `Models`.

| File | Purpose |
|---|---|
| `Services/Wsl.cs` | Running `wsl.exe`, the probe script `ProbeScript`, the versions script `VersionsScript`, parsing helpers |
| `Services/Insights.cs` | The slow background probe script: processes, databases, cron, queues, log errors, certificates, disk usage |
| `Services/Nginx.cs` | Parses the output of `nginx -T` into a list of sites (`server { }`) |
| `Services/WslConfig.cs` | Reads `.wslconfig` and edits single keys |
| `Models/Item.cs` | The universal list row (service, program, container, port, process, …) |
| `Models/ContainerGroup.cs`, `DiskUsage.cs`, `NavItem.cs` | Compose project group, disk usage bar, side menu entry |
| `Models/Palette.cs` | Status colours |
| `Models/Settings.cs` | App settings stored in `%AppData%\WslDashboard\settings.json` |
| `Localization/Loc.cs` | Translations: the `Loc.Map` dictionary |
| `Data/Demo.cs` | Made-up demo data in the format of the probe outputs |
| `Views/MainWindow.xaml` | Window markup, card and row templates |
| `Views/MainWindow.xaml.cs` | Core logic: refresh, parsing of probe sections, button actions, filters, settings, log |
| `Views/MainWindow.Navigation.cs` | Side menu and pages: which elements belong to which page, menu colours and counters |
| `Views/MainWindow.Summary.cs` | The summary card: status line per area and the list of problems |
| `Views/MainWindow.Overview.cs` | Lower part of the overview page: load history charts, events feed, top processes, site tiles |
| `Views/MainWindow.Routes.cs` | Link graphs on a `Canvas` (nginx routes, supervisor programs): nodes, edges, highlighting |
| `Views/MainWindow.Extras.cs` | Package versions and warnings, ports, `nginx -t`, site availability checks |
| `Views/MainWindow.Insights.cs` | Parsing of the background probe, the pages built from it, clean-up, cron and process actions, the "Logs" buttons |
| `Views/MainWindow.DockerResources.cs` | Docker page tiles (CPU, memory, space per object type, free space for Docker data) and per-container CPU / RAM / size |
| `Views/MainWindow.Databases.cs` | Clear / drop of a database with a backup and a typed confirmation |
| `Views/MainWindow.Tray.cs` | Background mode: tray icon, hide on close, failure notifications, "Start with Windows" |
| `Views/MainWindow.Screenshots.cs` | `--screenshots <folder>` mode: saves every page with demo data as a PNG |
| `Views/SettingsWindow.xaml` | Settings dialog; its `DataContext` is the main window, saving goes through `MainWindow.SaveSettings()` |
| `Views/LogWindow.xaml` | Read-only text viewer: logs, port and process details, config files |

## Rules

- **Documentation and code comments are written in English** (README, AGENTS.md, C# and XAML comments). Russian appears only in the Russian half of the interface texts.
- **Every interface text exists in two languages.** In XAML: `{Binding L[Key]}` (the `Loc.Map` dictionary in `Localization/Loc.cs`); in code: `T("ru", "en")`. Never add a string in one language only.
- **Commands in WSL run as root** (`wsl -u root`), without `sudo`: the user's `sudo` asks for a password.
- **Scripts are passed through stdin** (`bash -s`), not as a `-c` argument, which avoids quoting problems. Line endings must be LF, stdin is UTF-8 without BOM.
- **Every script goes through `Wsl.Sealed(...)`** (`RunRootAsync` / `RunUserAsync` do it): it wraps the script in a function that runs with an empty stdin. Without that, a child process that reads stdin (the `docker` stub when Docker Desktop is stopped) swallows the rest of the script and the probe ends early with "Probe failed".
- **`WSL_UTF8=1`** is required when starting `wsl.exe`, otherwise its own output arrives in UTF-16.
- **Names of services, programs, containers and compose projects** are checked with the `SafeName` regex before they go into a command. Never put unchecked strings into the shell.
- **Polling must not wake a stopped distro**: the probe runs only when the state is `Running`.
- **Every `wsl.exe` call needs a timeout** — a hung WSL is the main case the app must show instead of hanging itself.
- Add new dashboard data to `ProbeScript` as a `key=value` line or an `@@name` section, so everything is collected in one call.
- **Slow or rarely changing data stays out of `ProbeScript`**: package versions come from `Wsl.VersionsScript` (every 10 minutes); processes, databases, cron, queues, log errors and certificates come from `Insights.BuildScript` (every minute, folder sizes every 10 minutes); site and port availability is checked from Windows (every 60 / 30 seconds). None of this may delay the refresh.
- **The background probe only reads.** Anything that deletes or changes data (the clean-up buttons) goes through `Cleanup_Click`, which names exactly what will be removed and asks for confirmation. Do not add `docker system prune`: it deletes stopped project containers.
- **Project paths put into the insights script** are checked with the `SafePath` regex first.
- **Demo mode** (the "Demo" button, `Demo.cs`): data in the `ProbeScript` output format goes through the regular parsing, and `RunExclusiveAsync` executes nothing. When you add a section to `ProbeScript`, add its sample to `Demo` too.
- **Link graphs** (nginx, supervisor) are drawn by the shared `RenderGraph` in `MainWindow.Routes.cs`; they are redrawn only when the data (signature) or the width changes.
- **Navigation is a side menu with pages** (`MainWindow.Navigation.cs`). The markup still lists every area inside `ContentPanel` as a header button followed by a body; `InitNavigation` hides the headers and turns each body into a page. To add a page: add the header + body pair to the markup, register it with `Add(...)` in `InitNavigation`, and report whether it has data through `SetSection(header, body, visible)` — never set `Visibility` of a page body directly.
- **Every area is processed inside `Safe("page-key", ...)`**: an exception stays in that area, the others keep refreshing, and the broken page gets "!" in the menu, an error line on the page, a line in the attention list and one log entry. Never call an `Apply*` method from the refresh code outside `Safe`. To check this behaviour, set the environment variable `WSL_DASHBOARD_FAIL` to a page key (for example `cron`) before starting the app.
- **Menu status** comes from the summary: `Row(key, ...)` in `UpdateSummary` fills `_areaStatus[key]`, which colours the menu entry and gives it a counter.
- **`.wslconfig`** is edited only through `WslConfig.Write`: it changes single keys and keeps every other line of the file.
- **The summary card must not depend on section filters**: it reads the unfiltered lists (`_allKeyServices`, `_allPrograms`, `Containers`).
- **Windows Forms is referenced only for the tray icon** (`NotifyIcon`); its implicit usings are removed in the csproj, so refer to it as `Forms.*` and keep WPF type names unambiguous.
- **Notifications fire only on a change** (something was fine and now is not) and only for runtime failures; old packages and full disks are shown in the summary but never notified.
- WPF turns off the implicit `using System.IO` — add it explicitly.
- Collections are updated in place through `Sync(...)`, so lists do not flicker on auto-refresh.
- When verifying, do not press buttons that change the user's system (`wsl --shutdown`, stopping or restarting services) without an explicit request, and do not drive the user's mouse: use UI Automation or the `--screenshots` mode.
