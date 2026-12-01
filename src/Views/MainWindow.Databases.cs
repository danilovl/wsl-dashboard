using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace WslDashboard.Views;

/// <summary>
/// Destructive database actions of the Databases page: empty a database or drop it.
/// Both are irreversible, so each one first writes a compressed dump and only then touches the data,
/// and the user has to type the database name to confirm.
/// </summary>
public partial class MainWindow
{
    /// <summary>Folder inside the distro where the dumps taken before a clear / drop are kept.</summary>
    private const string BackupDir = "/var/backups/wsl-dashboard";

    private const int DatabaseActionTimeoutMs = 60 * 60 * 1000; // a dump of a large database takes a while

    private static readonly Regex SafeDatabaseName = new(@"^[A-Za-z0-9_\-]+$", RegexOptions.Compiled);

    /// <summary>"Clear" / "Drop" button of a database row; Tag holds the action.</summary>
    private async void Database_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Item { Kind: "database" } item, Tag: string action }) return;

        // The row is named "MySQL › shop".
        var parts = item.Name.Split(" › ");
        if (parts.Length != 2) return;
        var (engine, database) = (parts[0], parts[1]);
        if (!SafeDatabaseName.IsMatch(database))
        {
            Log(T("Имя базы содержит недопустимые символы, действие отменено: ", "The database name has unsupported characters, nothing was done: ") + database);
            return;
        }

        var drop = action == "drop";
        var message = drop
            ? T($"УДАЛИТЬ базу данных «{database}» ({engine}) целиком?\n\nБаза со всеми таблицами и данными будет удалена. Это необратимо.\n\nПеред удалением будет автоматически создана резервная копия в {BackupDir}. Если копию снять не удастся, ничего удалено не будет.",
                $"DROP the whole database “{database}” ({engine})?\n\nThe database with all its tables and data will be removed. This cannot be undone.\n\nA backup is written to {BackupDir} first. If the backup fails, nothing is deleted.")
            : T($"ОЧИСТИТЬ базу данных «{database}» ({engine})?\n\nВсе таблицы и данные будут удалены, сама пустая база останется. Это необратимо.\n\nПеред очисткой будет автоматически создана резервная копия в {BackupDir}. Если копию снять не удастся, ничего удалено не будет.",
                $"EMPTY the database “{database}” ({engine})?\n\nAll its tables and data will be removed; the empty database stays. This cannot be undone.\n\nA backup is written to {BackupDir} first. If the backup fails, nothing is deleted.");
        if (!ConfirmTyped(message, database)) return;

        var distro = SelectedDistro;
        if (distro == null) return;
        var script = engine == "PostgreSQL" ? PostgresScript(database, drop) : MySqlScript(database, drop);
        await RunExclusiveAsync($"{(drop ? "drop" : "clear")} database {database} ({engine})",
            () => Wsl.RunRootAsync(distro, script + " </dev/null 2>&1", DatabaseActionTimeoutMs));
        ReloadInsights();
    }

    /// <summary>Dump with mysqldump, then drop the database (and create it again, empty, for "clear").</summary>
    private static string MySqlScript(string database, bool drop) => $$"""
        set -o pipefail
        db='{{database}}'
        dir={{BackupDir}}; mkdir -p "$dir"; chmod 700 "$dir"
        file="$dir/mysql-$db-$(date +%Y%m%d-%H%M%S).sql.gz"
        opt=""; [ -r /etc/mysql/debian.cnf ] && opt="--defaults-file=/etc/mysql/debian.cnf"
        echo "backup: $file"
        if ! mysqldump $opt --single-transaction --routines --triggers --events "$db" | gzip > "$file"; then
          rm -f "$file"
          echo "BACKUP FAILED - nothing was deleted."
          exit 1
        fi
        echo "backup done: $(du -h "$file" | cut -f1)"
        # Remember the character set, so the emptied database is created exactly as it was.
        cs=$(mysql $opt -N -B -e "SELECT CONCAT(DEFAULT_CHARACTER_SET_NAME, ' ', DEFAULT_COLLATION_NAME) FROM information_schema.schemata WHERE schema_name = '$db'")
        mysql $opt -e "DROP DATABASE \`$db\`" || { echo "DROP failed - the database was not changed."; exit 1; }
        if [ "{{(drop ? "drop" : "clear")}}" = clear ]; then
          mysql $opt -e "CREATE DATABASE \`$db\` CHARACTER SET ${cs% *} COLLATE ${cs#* }" && echo "database $db is empty now"
        else
          echo "database $db dropped"
        fi
        echo "to restore: gunzip < $file | mysql $db   (create the database first if it was dropped)"
        """;

    /// <summary>Dump with pg_dump, then drop the database or recreate its public schema.</summary>
    private static string PostgresScript(string database, bool drop) => $$"""
        set -o pipefail
        db='{{database}}'
        dir={{BackupDir}}; mkdir -p "$dir"; chmod 700 "$dir"
        file="$dir/postgresql-$db-$(date +%Y%m%d-%H%M%S).sql.gz"
        echo "backup: $file"
        if ! runuser -u postgres -- pg_dump "$db" | gzip > "$file"; then
          rm -f "$file"
          echo "BACKUP FAILED - nothing was deleted."
          exit 1
        fi
        echo "backup done: $(du -h "$file" | cut -f1)"
        if [ "{{(drop ? "drop" : "clear")}}" = clear ]; then
          owner=$(runuser -u postgres -- psql -AtX -c "select pg_get_userbyid(datdba) from pg_database where datname = '$db'")
          runuser -u postgres -- psql -X -d "$db" -c "DROP SCHEMA public CASCADE; CREATE SCHEMA public AUTHORIZATION \"$owner\"; GRANT ALL ON SCHEMA public TO public;" \
            && echo "database $db is empty now"
        else
          runuser -u postgres -- dropdb "$db" && echo "database $db dropped"
        fi
        echo "to restore: gunzip < $file | psql $db   (create the database first if it was dropped)"
        """;

    /// <summary>
    /// A confirmation that cannot be passed by a stray click: the button stays disabled
    /// until the user types <paramref name="expected"/> exactly.
    /// </summary>
    private bool ConfirmTyped(string message, string expected)
    {
        var input = new TextBox { Margin = new Thickness(0, 6, 0, 0), MinWidth = 360 };
        var proceed = new Button
        {
            Content = T("Выполнить", "Proceed"),
            IsEnabled = false,
            MinWidth = 110,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var cancel = new Button { Content = T("Отмена", "Cancel"), IsCancel = true, IsDefault = true, MinWidth = 110 };
        input.TextChanged += (_, _) => proceed.IsEnabled = input.Text.Trim() == expected;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(proceed);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 });
        panel.Children.Add(new TextBlock
        {
            Text = T($"Чтобы подтвердить, введите имя базы: {expected}", $"To confirm, type the database name: {expected}"),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
            Margin = new Thickness(0, 14, 0, 0),
        });
        panel.Children.Add(input);
        panel.Children.Add(buttons);

        var dialog = new Window
        {
            Title = "WSL Dashboard",
            Owner = this,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
        };
        proceed.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => input.Focus();
        return dialog.ShowDialog() == true;
    }
}
