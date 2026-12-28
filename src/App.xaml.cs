using System.Windows;
using System.Windows.Threading;
using AutoReportMail.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AutoReportMail;

public partial class App : Application
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppId = "AutoReportMail";

    public static ConfigStore Store { get; private set; } = null!;
    public static LastSend LastSend { get; private set; } = null!;
    public static Engine Engine { get; private set; } = null!;
    public static Mailer Mailer { get; } = new();
    public static string DataFolder => ConfigStore.DefaultFolder;
    public static string PreviewFolder => Path.Combine(Path.GetTempPath(), "AutoReportMail");

    // Mỗi thư mục dữ liệu là một bản chạy riêng (dùng khi kiểm thử).
    static string SignalName => @"Local\AutoReportMail.Show" +
        (Environment.GetEnvironmentVariable("AUTOREPORT_DATA") is { Length: > 0 } custom ? "." + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(custom))) : "");

    EventWaitHandle? _showSignal;
    Forms.NotifyIcon? _tray;
    MainWindow _window = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Chỉ chạy một bản: mở lần hai thì hiện cửa sổ của bản đang chạy.
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName, out var isFirst);
        if (!isFirst)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);
        DispatcherUnhandledException += OnUnhandled;

        try
        {
            Store = new ConfigStore(DataFolder);
            LastSend = new LastSend(DataFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Không ghi được vào thư mục dữ liệu:\n{DataFolder}\n\n{ex.Message}\n\n" +
                            "Hãy chuyển app sang thư mục khác, ví dụ D:\\AutoReportMail (không đặt trong Program Files).",
                "Auto Report Mail", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }
        Engine = new Engine(Store, LastSend, Mailer, SqlSource.Export);
        Engine.Notify = (ok, title, text) => Dispatcher.BeginInvoke(() =>
        {
            Balloon(ok, title, text);
            _window.RefreshPage();
        });

        _window = new MainWindow();
        CreateTray();
        CleanPreviews();
        if (Autostart is { } old && old != RunCommand && Environment.GetEnvironmentVariable("AUTOREPORT_DATA") == null)
            SetAutostart(true); // app đã được chuyển sang thư mục khác

        if (!e.Args.Contains("--minimized")) ShowWindow();
        if (Store.Warning != "") _window.Toast(false, Store.Warning);
        if (LastSend.Interrupted) Balloon(false, "Auto Report Mail", "Lần trước app bị tắt khi đang gửi. Hãy kiểm tra mục Đã gửi của Gmail.");
        Engine.Start();
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        _window.Toast(false, "Lỗi không mong đợi: " + e.Exception.Message);
    }

    void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Mở", null, (_, _) => ShowWindow());
        menu.Items.Add("Thoát", null, (_, _) => Quit());
        using var icon = GetResourceStream(new Uri("app.ico", UriKind.Relative)).Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize),
            Text = "Auto Report Mail", ContextMenuStrip = menu, Visible = true,
        };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowWindow(); };
        _tray.BalloonTipClicked += (_, _) => ShowWindow();
    }

    public void Balloon(bool ok, string title, string text) => _tray?.ShowBalloonTip(
        5000, title is "" ? "Auto Report Mail" : title, text is "" ? " " : text,
        ok ? Forms.ToolTipIcon.Info : Forms.ToolTipIcon.Warning);

    void ShowWindow()
    {
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    void Quit()
    {
        Engine.Stop();
        _tray?.Dispose();
        Shutdown();
    }

    /// <summary>File xem trước có số liệu kinh doanh, không để lại lâu trong thư mục tạm.</summary>
    static void CleanPreviews()
    {
        try { if (Directory.Exists(PreviewFolder)) Directory.Delete(PreviewFolder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // đang mở trong Excel
    }

    // ---------- Khởi động cùng Windows ----------

    static string RunCommand => $"\"{Environment.ProcessPath}\" --minimized";

    public static string? Autostart
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(AppId) as string;
        }
    }

    public static void SetAutostart(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(AppId, RunCommand);
        else key.DeleteValue(AppId, false);
    }
}
