using System.Windows;
using System.Windows.Controls;
using AutoReportMail.Core;

namespace AutoReportMail.Pages;

/// <summary>Kết nối SQL, nằm trong trang Cài đặt.</summary>
public partial class SqlSettings : UserControl, IEditor
{
    (string, string, string, string, bool?) _snapshot;

    public SqlSettings()
    {
        InitializeComponent();
        var sql = App.Store.Get().Sql;
        (Server.Text, Database.Text, User.Text) = (sql.Server, sql.Database, sql.User);
        (sql.Auth == "windows" ? WindowsAuth : SqlAuth).IsChecked = true;
        ShowSaved(sql);
    }

    (string, string, string, string, bool?) Values =>
        (Server.Text, Database.Text, User.Text, Password.Password, SqlAuth.IsChecked);

    public bool IsDirty => Values != _snapshot;

    void ShowSaved(SqlConfig sql)
    {
        Saved.Visibility = sql.Password == "" ? Visibility.Collapsed : Visibility.Visible;
        _snapshot = Values;
    }

    void OnAuth(object sender, RoutedEventArgs e)
    {
        if (Login != null) Login.Visibility = SqlAuth.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    SqlConfig? Save()
    {
        var shell = MainWindow.Current;
        var config = App.Store.Get();
        var old = config.Sql;
        var sql = new SqlConfig
        {
            Server = Server.Text.Trim(), Database = Database.Text.Trim(), User = User.Text.Trim(),
            Auth = SqlAuth.IsChecked == true ? "sql" : "windows",
        };
        if (sql.Server == "" || sql.Database == "" || (sql.Auth == "sql" && sql.User == ""))
        {
            shell.Toast(false, "Hãy nhập đủ máy chủ, database và tài khoản.");
            return null;
        }
        if (sql.Auth == "sql")
        {
            if (Password.Password != "") sql.Password = Secret.Encrypt(Password.Password);
            else if (old.Password != "" && (old.Server, old.User) == (sql.Server, sql.User)) sql.Password = old.Password;
            else
            {
                shell.Toast(false, "Hãy nhập mật khẩu của tài khoản SQL.");
                return null;
            }
        }
        config.Sql = sql;
        if (!shell.SaveConfig(config)) return null;
        Password.Clear();
        ShowSaved(sql);
        shell.SetSql(LinkState.Unknown);
        return sql;
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        if (Save() != null) MainWindow.Current.Toast(true, "Đã lưu kết nối SQL.");
    }

    async void OnCheck(object sender, RoutedEventArgs e)
    {
        if (Save() is not { } sql) return;
        var shell = MainWindow.Current;
        (CheckButton.IsEnabled, CheckButton.Content) = (false, "Đang kiểm tra...");
        try
        {
            await Task.Run(() => SqlSource.Check(sql));
            shell.SetSql(LinkState.Ok);
            shell.Toast(true, "Kết nối SQL thành công.");
        }
        catch (Exception ex)
        {
            shell.SetSql(LinkState.Failed);
            shell.Toast(false, ex.Message);
        }
        finally { (CheckButton.IsEnabled, CheckButton.Content) = (true, "Lưu và kiểm tra"); }
    }
}
