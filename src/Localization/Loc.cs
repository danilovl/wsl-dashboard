using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace WslDashboard.Localization;

/// <summary>UI translations. In XAML: {Binding L[Key]}, in code: L.T("ru", "en").</summary>
public sealed class Loc : INotifyPropertyChanged
{
    private static readonly Dictionary<string, (string Ru, string En)> Map = new()
    {
        ["AutoRefresh"] = ("Автообновление", "Auto-refresh"),
        ["TipAuto"] = (
            "Каждые несколько секунд заново опрашивать WSL и обновлять все статусы. Если выключить — данные обновляются только кнопкой «Обновить».",
            "Poll WSL every few seconds and update all statuses. When off, data changes only when you press Refresh."),
        ["Demo"] = ("Демо", "Demo"),
        ["TipDemo"] = (
            "Демо-режим: окно заполняется вымышленными данными (сервисы, контейнеры, supervisor, nginx) — для скриншотов и проверки интерфейса. Команды при этом не выполняются.",
            "Demo mode: the window is filled with made-up data (services, containers, supervisor, nginx) for screenshots and UI checks. No commands are executed."),
        ["AptUpdate"] = ("Проверить новые версии (apt update)", "Check for new versions (apt update)"),
        ["TipAptUpdate"] = (
            "Спрашивает у репозиториев apt, вышли ли новые версии (apt-get update). Сами пакеты не обновляются. Чтобы просто перечитать то, что установлено сейчас, нажмите «Обновить» в шапке окна.",
            "Asks the apt repositories whether new versions are out (apt-get update). The packages themselves are not upgraded. To simply re-read what is installed now, press Refresh in the window header."),
        ["PackagesHint"] = (
            "Красным — есть неустановленное обновление безопасности или ветка больше не поддерживается; жёлтым — доступна более новая версия. Подробности — при наведении.",
            "Red: a security update is not installed or the release line is no longer supported; yellow: a newer version is available. Hover for details."),
        ["CfgTray"] = ("При закрытии окна оставаться в трее и работать в фоне", "Keep running in the tray when the window is closed"),
        ["CfgNotify"] = ("Уведомлять о сбоях (WSL, сервисы, сайты, supervisor, контейнеры)", "Notify about failures (WSL, services, sites, supervisor, containers)"),
        ["CfgWinStart"] = ("Запускать вместе с Windows (сразу в трее)", "Start with Windows (in the tray)"),
        ["MemGroup"] = ("ПАМЯТЬ", "MEMORY"),
        ["DiskGroup"] = ("ДИСКИ", "DISKS"),
        ["ProcTop"] = ("Процессы внутри WSL, по убыванию занятой памяти", "Processes inside WSL, largest memory users first"),
        ["ProcDocker"] = ("Контейнеры Docker (docker stats)", "Docker containers (docker stats)"),
        ["CronHint"] = ("Время последнего запуска берётся из системного журнала за 2 дня. Результат выполнения cron не записывает, поэтому показать его нельзя.", "The last start time comes from the system journal of the last 2 days. Cron does not record exit codes, so the result cannot be shown."),
        ["ProjectsHint"] = ("Ошибки — записи уровня ERROR и выше в логах проекта (var/log, storage/logs) за последний час. Очереди — число ожидающих сообщений Symfony Messenger (messenger:stats).", "Errors are entries of level ERROR and above in the project logs (var/log, storage/logs) within the last hour. Queues show the number of waiting Symfony Messenger messages (messenger:stats)."),
        ["Summary"] = ("СВОДКА", "SUMMARY"),
        ["ExitBtn"] = ("⏻  Выход", "⏻  Exit"),
        ["TipExit"] = (
            "Полностью закрыть программу: наблюдение и уведомления прекратятся. Крестик окна только прячет её в трей.",
            "Quit the app completely: watching and notifications stop. The window's close button only hides it to the tray."),
        ["DbHint"] = (
            "Clear — удалить все таблицы, оставив пустую базу; Drop — удалить базу целиком. Перед этим автоматически создаётся резервная копия в /var/backups/wsl-dashboard, и нужно ввести имя базы для подтверждения.",
            "Clear removes every table and keeps the empty database; Drop removes the database itself. A backup is written to /var/backups/wsl-dashboard first, and the database name must be typed to confirm."),
        ["TipDbClear"] = (
            "Очистить базу: удалить все таблицы и данные, оставить пустую базу. Сначала создаётся резервная копия.",
            "Empty the database: remove all tables and data, keep the empty database. A backup is made first."),
        ["TipDbDrop"] = (
            "Удалить базу целиком. Сначала создаётся резервная копия.",
            "Drop the whole database. A backup is made first."),
        ["TipProcDetails"] = (
            "Подробнее о процессе: командная строка, файл программы, папка, сервис, кто запустил, какие порты слушает.",
            "More about the process: command line, executable, folder, service, what started it, the ports it listens on."),
        ["TipProcKill"] = (
            "Завершить этот процесс (спросит подтверждение).",
            "End this process (asks for confirmation)."),
        ["TipCronRun"] = (
            "Выполнить команду задания прямо сейчас, от имени его пользователя (спросит подтверждение). Вывод появится в журнале команд.",
            "Run the command of the job right now, as its user (asks for confirmation). The output appears in the command log."),
        ["TipCronToggle"] = (
            "Выключить задание (строка останется в файле закомментированной) или включить выключенное обратно.",
            "Switch the job off (its line stays in the file, commented out) or switch a disabled job back on."),
        ["TipDismiss"] = (
            "Больше не показывать: строка исчезнет из списка и счётчика, уведомлений по ней не будет. Вернуть можно кнопкой под списком.",
            "Do not show any more: the line leaves the list and the counter, and no notifications come for it. It can be brought back with the button under the list."),
        ["RestoreDismissed"] = ("Вернуть", "Restore"),
        ["RestoreAllDismissed"] = ("Вернуть все", "Restore all"),
        ["ProjectErrors"] = ("Ошибки", "Errors"),
        ["TipProjectErrors"] = ("Показать последние ошибки из логов проекта", "Show the recent errors from the project's logs"),
        ["ProjectRead"] = ("✓ Прочитано", "✓ Mark read"),
        ["TipProjectRead"] = ("Эти ошибки просмотрены: проект перестанет подсвечиваться, пока не появится новая ошибка",
                              "These errors are seen: the project stops being highlighted until a new error appears"),
        ["ProjectIgnore"] = ("Игнорировать", "Ignore"),
        ["TipProjectIgnore"] = ("Не следить за этим проектом: без подсветки, без строки в «Требует внимания» и без уведомлений",
                                "Stop watching this project: no highlight, no line in the attention list, no notifications"),
        ["ProjectWatch"] = ("Следить", "Watch"),
        ["TipProjectWatch"] = ("Снова следить за ошибками и очередями этого проекта", "Watch this project's errors and queues again"),
        ["TipRestoreOne"] = ("Снова показывать эту проблему в списке и уведомлять о ней",
                             "Show this problem in the list again and notify about it"),
        ["TipCountdown"] = (
            "Сколько секунд осталось до следующего автообновления. Интервал меняется в настройках.",
            "Seconds left until the next automatic refresh. The interval is changed in the settings."),
        ["CfgAutoRefresh"] = ("Автообновление каждые", "Auto-refresh every"),
        ["CfgRefreshUnit"] = ("секунд", "seconds"),
        ["CfgRefreshHint"] = (
            "От 2 до 3600. Постоянное наблюдение нужно для счётчиков в меню, сводки и уведомлений о сбоях.",
            "From 2 to 3600. Constant watching feeds the menu counters, the summary and the failure notifications."),
        ["TipPortDetails"] = (
            "Показать, какая программа слушает порт: командная строка, файл программы, папка, сервис и кто её запустил.",
            "Show which program listens on the port: command line, executable, folder, service and what started it."),
        ["TipPortKill"] = (
            "Завершить процесс, который слушает этот порт (спросит подтверждение).",
            "End the process that listens on this port (asks for confirmation)."),
        ["TipResetFailed"] = (
            "Сбросить состояние «failed» (systemctl reset-failed): сервис станет просто неактивным и перестанет считаться сбоем. Если он включён в автозапуск, при следующем старте WSL он попробует запуститься снова.",
            "Clear the “failed” state (systemctl reset-failed): the service becomes plain inactive and no longer counts as a failure. If it is enabled, it will try to start again the next time WSL starts."),
        ["TipDisable"] = (
            "Отключить автозапуск (systemctl disable) и сбросить сбой: сервис больше не будет запускаться при старте WSL.",
            "Disable autostart (systemctl disable) and clear the failure: the service will no longer start with WSL."),
        ["HistTitle"] = ("ИСТОРИЯ НАГРУЗКИ", "LOAD HISTORY"),
        ["HistMem"] = ("Память", "Memory"),
        ["HistLoad"] = ("Нагрузка CPU (load, 1 мин)", "CPU load (1 min)"),
        ["HistResponse"] = ("Отклик WSL", "WSL response"),
        ["HistIo"] = ("Диск: чтение + запись", "Disk: read + write"),
        ["TopProc"] = ("БОЛЬШЕ ВСЕГО ПАМЯТИ ЗАНИМАЮТ", "TOP MEMORY USERS"),
        ["TopProcEmpty"] = ("Данные появятся через несколько секунд после запуска.", "The data appears a few seconds after start."),
        ["EventsTitle"] = ("СОБЫТИЯ", "EVENTS"),
        ["ClearEvents"] = ("Очистить", "Clear"),
        ["TipClearEvents"] = ("Удалить все события из списка. Новые сбои и восстановления будут появляться снова.",
                              "Remove all events from the list. New failures and recoveries will keep appearing."),
        ["EventsEmpty"] = ("Пока ничего не произошло. Здесь появятся сбои и восстановления с указанием времени.", "Nothing has happened yet. Failures and recoveries will appear here with their time."),
        ["SitesTitle"] = ("САЙТЫ", "SITES"),
        ["NginxTest"] =("Проверить конфигурацию (nginx -t)", "Test configuration (nginx -t)"),
        ["PortsHint"] = (
            "Какие процессы внутри WSL слушают порты. Зелёный — порт отвечает с Windows через localhost, жёлтый — слушается, но с Windows недоступен.",
            "Which processes inside WSL listen on ports. Green: the port answers from Windows through localhost; yellow: it is listening but not reachable from Windows."),
        ["FAll"] =("Все", "All"),
        ["FActive"] = ("Активные", "Active"),
        ["FInactive"] = ("Не активные", "Not active"),
        ["FProblem"] = ("С проблемами", "With problems"),
        ["Search"] = ("Поиск:", "Search:"),
        ["TipOrigin"] = (
            "Откуда запущен compose-проект: WSL — из папки внутри Linux; Windows — из папки Windows (Docker Desktop); «WSL · диск Windows» — из WSL, но папка лежит на диске Windows (/mnt/c/…).",
            "Where the compose project was started: WSL — from a folder inside Linux; Windows — from a Windows folder (Docker Desktop); “WSL · Windows drive” — from WSL, but the folder is on a Windows drive (/mnt/c/…)."),
        ["Refresh"] = ("⟳  Обновить", "⟳  Refresh"),
        ["TipRefresh"] = (
            "Перечитать данные открытой страницы прямо сейчас, включая то, что обычно обновляется раз в несколько минут (версии пакетов, базы, cron, проекты, размеры папок). На «Обзоре» перечитывается всё.",
            "Re-read the data of the open page right now, including what normally refreshes every few minutes (package versions, databases, cron, projects, folder sizes). On Overview everything is re-read."),
        ["Memory"] = ("Занято внутри Linux", "Used inside Linux"),
        ["Disk"] = ("Диск /", "Disk /"),
        ["VmMem"] = ("WSL занимает в Windows", "Taken by WSL in Windows"),
        ["TipVmMem"] = (
            "Сколько оперативной памяти Windows сейчас занимает виртуальная машина WSL (процесс vmmemWSL в диспетчере задач)",
            "How much Windows RAM the WSL virtual machine currently takes (the vmmemWSL process in Task Manager)"),
        ["QuickActions"] = ("БЫСТРЫЕ ДЕЙСТВИЯ", "QUICK ACTIONS"),
        ["StartServer"] = ("▶  Запустить сервер", "▶  Start server"),
        ["TipStartServer"] = (
            "Запускает php-fpm, nginx, mysql, cron и перезапускает программы supervisor",
            "Starts php-fpm, nginx, mysql, cron and restarts supervisor programs"),
        ["StopServer"] = ("■  Остановить сервер", "■  Stop server"),
        ["TipStopServer"] = (
            "Останавливает php-fpm, nginx, mysql, cron и все программы supervisor",
            "Stops php-fpm, nginx, mysql, cron and all supervisor programs"),
        ["RestartWsl"] = ("⟳  Перезапустить WSL", "⟳  Restart WSL"),
        ["TipRestartWsl"] = ("wsl --shutdown, затем запуск дистрибутива", "wsl --shutdown, then start the distro again"),
        ["ShutdownWsl"] = ("⏻  Выключить WSL (wsl --shutdown)", "⏻  Shut down WSL (wsl --shutdown)"),
        ["StartDistro"] = ("Запустить дистрибутив", "Start distro"),
        ["Services"] = ("Сервисы", "Services"),
        ["RoutesHint"] = (
            "Слева направо: порт → домен → папка сайта → кто обрабатывает запрос. Наведите на блок, чтобы подсветить его путь. Клик по домену оставляет на графе только его (ещё раз или «Показать все» — вернуть), двойной клик открывает домен в браузере, правый клик — меню с конфигурацией nginx этого домена.",
            "Left to right: port → domain → site folder → request handler. Hover a block to highlight its path. Click a domain to keep only it on the graph (click again or “Show all” to restore), double click opens it in the browser, right click gives a menu with the nginx configuration of the domain."),
        ["ShowAll"] = ("←  Показать все", "←  Show all"),
        ["SiteConfig"] = ("Конфигурация nginx", "nginx configuration"),
        ["Log"] =("ЖУРНАЛ КОМАНД", "COMMAND LOG"),
        ["Clear"] = ("Очистить", "Clear"),
        ["Settings"] = ("Настройки", "Settings"),
        ["SettingsBtn"] = ("⚙  Настройки", "⚙  Settings"),
        ["Cancel"] = ("Отмена", "Cancel"),
        ["AppSettings"] = ("ПРОГРАММА", "APPLICATION"),
        ["CfgStart"] = ("Скрипт запуска сервера", "Server start script"),
        ["CfgStop"] = ("Скрипт остановки сервера", "Server stop script"),
        ["CfgScriptHint"] = ("Путь от домашней папки в WSL или абсолютный", "Path relative to the WSL home directory, or absolute"),
        ["CfgRefresh"] = ("Интервал автообновления, секунд", "Auto-refresh interval, seconds"),
        ["CfgAutoStart"] = ("Запускать WSL при старте программы", "Start WSL when the app starts"),
        ["Save"] = ("Сохранить", "Save"),
        ["WslConfig"] = ("ПАРАМЕТРЫ WSL (.wslconfig)", "WSL OPTIONS (.wslconfig)"),
        ["WslCfgHint"] = (
            "Пустое поле — значение по умолчанию. Изменения применяются после перезапуска WSL.",
            "Empty field means default. Changes apply after WSL is restarted."),
    };

    public bool English { get; private set; }

    public string this[string key] => Map.TryGetValue(key, out var v) ? (English ? v.En : v.Ru) : key;

    public string T(string ru, string en) => English ? en : ru;

    public void SetEnglish(bool english)
    {
        English = english;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
