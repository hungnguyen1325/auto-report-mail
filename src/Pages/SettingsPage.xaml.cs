using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace AutoReportMail.Pages;

public partial class SettingsPage : UserControl, IEditor
{
    public bool IsDirty => Sql.IsDirty || Gmail.IsDirty;

    public SettingsPage()
    {
        InitializeComponent();
        AutoStart.IsChecked = App.Autostart != null;
        Folder.Text = App.DataFolder;
        Version.Text = $"Auto Report Mail {typeof(App).Assembly.GetName().Version?.ToString(3)}";
    }

    void OnAutoStart(object sender, RoutedEventArgs e)
    {
        if (AutoStart.IsChecked == (App.Autostart != null)) return;
        try { App.SetAutostart(AutoStart.IsChecked == true); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MainWindow.Current.Toast(false, "Không đổi được chế độ khởi động cùng Windows: " + ex.Message);
        }
        AutoStart.IsChecked = App.Autostart != null;
    }

    void OnOpenFolder(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(App.DataFolder) { UseShellExecute = true });
}
