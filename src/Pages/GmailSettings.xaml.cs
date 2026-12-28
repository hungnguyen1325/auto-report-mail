using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using AutoReportMail.Core;

namespace AutoReportMail.Pages;

/// <summary>Tài khoản Gmail dùng để gửi, nằm trong trang Cài đặt.</summary>
public partial class GmailSettings : UserControl, IEditor
{
    (string, string, string) _snapshot;

    static MainWindow Shell => MainWindow.Current;

    public GmailSettings()
    {
        InitializeComponent();
        var config = App.Store.Get();
        (Sender.Text, Address.Text) = (config.SenderName, config.Gmail);
        ShowSaved(config);
    }

    (string, string, string) Values => (Sender.Text, Address.Text, Password.Password);

    public bool IsDirty => Values != _snapshot;

    void ShowSaved(AppConfig config)
    {
        Saved.Visibility = config.Password == "" ? Visibility.Collapsed : Visibility.Visible;
        _snapshot = Values;
    }

    AppConfig? Save()
    {
        var config = App.Store.Get();
        var (good, bad) = Inputs.ParseEmails(Address.Text);
        var password = string.Concat(Password.Password.Where(c => !char.IsWhiteSpace(c)));
        if (bad.Count > 0 || good.Count != 1)
        {
            Shell.Toast(false, "Địa chỉ Gmail dùng để gửi không đúng.");
            return null;
        }
        if (password == "" && (config.Password == "" || good[0] != config.Gmail))
        {
            Shell.Toast(false, "Hãy nhập mật khẩu ứng dụng của Gmail này.");
            return null;
        }
        var accountChanged = password != "" || good[0] != config.Gmail;
        if (password != "") config.Password = Secret.Encrypt(password);
        (config.Gmail, config.SenderName) = (good[0], Sender.Text.Trim());
        if (!Shell.SaveConfig(config)) return null;
        Password.Clear();
        ShowSaved(config);
        if (accountChanged) Shell.SetGmail(LinkState.Unknown);
        return config;
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        if (Save() != null) Shell.Toast(true, "Đã lưu email gửi.");
    }

    async void OnCheck(object sender, RoutedEventArgs e)
    {
        if (Save() is not { } config) return;
        (CheckButton.IsEnabled, CheckButton.Content) = (false, "Đang kiểm tra...");
        try
        {
            await Task.Run(() => App.Mailer.CheckLogin(config));
            Shell.SetGmail(LinkState.Ok);
            Shell.Toast(true, "Đăng nhập Gmail thành công.");
        }
        catch (Exception ex)
        {
            Shell.SetGmail(LinkState.Failed);
            Shell.Toast(false, ex.Message);
        }
        finally { (CheckButton.IsEnabled, CheckButton.Content) = (true, "Lưu và kiểm tra"); }
    }

    void OnLink(object sender, RequestNavigateEventArgs e) =>
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
}
