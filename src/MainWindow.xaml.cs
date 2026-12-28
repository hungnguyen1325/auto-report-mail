using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using AutoReportMail.Core;
using AutoReportMail.Pages;

namespace AutoReportMail;

/// <summary>Trang tự cập nhật khi có thay đổi ở nền.</summary>
public interface IRefreshable
{
    void Refresh();
}

/// <summary>Trang có dữ liệu nhập dở, cần hỏi trước khi rời đi.</summary>
public interface IEditor
{
    bool IsDirty { get; }
}

public record NavEntry(string Icon, string Title, Func<UserControl> Create);

public enum LinkState { Missing, Unknown, Ok, Failed }

public partial class MainWindow : Window
{
    // Giữ một bản để báo cáo đang xem không mất khi chuyển trang.
    readonly ReportsPage _reports;
    public const int EmailIndex = 1;
    readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly DispatcherTimer _toast = new() { Interval = TimeSpan.FromSeconds(8) };
    TaskCompletionSource<bool>? _dialog;
    LinkState _sql, _gmail;
    bool _navigating, _hinted, _checked;

    public static MainWindow Current { get; private set; } = null!;

    public MainWindow()
    {
        Current = this;
        InitializeComponent();
        _reports = new ReportsPage();
        Nav.ItemsSource = new NavEntry[]
        {
            new("\uE9F9", "Báo cáo", () => _reports),
            new("\uE715", "Email", () => new EmailPage()),
            new("\uE713", "Cài đặt", () => new SettingsPage()),
        };
        Nav.SelectedIndex = 0;
        _refresh.Tick += (_, _) => RefreshPage();
        _refresh.Start();
        _toast.Tick += (_, _) => HideToast();
        ResetLinks();
        IsVisibleChanged += (_, _) => { if (IsVisible && !_checked) { _checked = true; CheckLinks(); } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _dialog != null) { CloseDialog(false); e.Handled = true; }
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
        if (_hinted) return;
        _hinted = true;
        ((App)Application.Current).Balloon(true, "App vẫn đang chạy", "Báo cáo vẫn được gửi đúng giờ. Muốn tắt hẳn, bấm chuột phải vào biểu tượng này và chọn Thoát.");
    }

    // ---------- Chuyển trang ----------

    async void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navigating || Nav.SelectedItem is not NavEntry entry) return;
        if (Host.Content is IEditor { IsDirty: true } &&
            !await Confirm("Bỏ thay đổi?", "Phần bạn vừa sửa chưa được lưu.", "Bỏ thay đổi"))
        {
            SelectNav(e.RemovedItems.Count > 0 ? Nav.Items.IndexOf(e.RemovedItems[0]) : 0);
            return;
        }
        HideToast();
        Host.Content = entry.Create();
        RefreshPage();
    }

    void SelectNav(int index)
    {
        _navigating = true;
        Nav.SelectedIndex = index;
        _navigating = false;
    }

    public void OpenPage(int index)
    {
        SelectNav(index);
        HideToast();
        Host.Content = ((NavEntry)Nav.Items[index]).Create();
        RefreshPage();
    }

    public void RefreshPage() => (Host.Content as IRefreshable)?.Refresh();

    // ---------- Trạng thái kết nối ----------

    public void ResetLinks()
    {
        var config = App.Store.Get();
        SetSql(config.Sql.Server == "" ? LinkState.Missing : LinkState.Unknown);
        SetGmail(config.Gmail == "" || config.Password == "" ? LinkState.Missing : LinkState.Unknown);
    }

    public void SetSql(LinkState state) => Show(_sql = state, "SQL", SqlDot, SqlText);
    public void SetGmail(LinkState state) => Show(_gmail = state, "Gmail", GmailDot, GmailText);

    static void Show(LinkState state, string name, Shape dot, TextBlock text)
    {
        var (brush, label) = state switch
        {
            LinkState.Ok => ("SystemFillColorSuccessBrush", "đã kết nối"),
            LinkState.Failed => ("SystemFillColorCriticalBrush", "lỗi kết nối"),
            LinkState.Unknown => ("SystemFillColorCautionBrush", "chưa kiểm tra"),
            _ => ("TextFillColorTertiaryBrush", "chưa cài đặt"),
        };
        dot.SetResourceReference(Shape.FillProperty, brush);
        text.Text = $"{name}: {label}";
    }

    async void CheckLinks()
    {
        var config = App.Store.Get();
        static async Task<LinkState> Try(Action check)
        {
            try { await Task.Run(check); return LinkState.Ok; }
            catch (Exception) { return LinkState.Failed; }
        }
        var sql = _sql == LinkState.Unknown ? Try(() => SqlSource.Check(config.Sql)) : null;
        var gmail = _gmail == LinkState.Unknown ? Try(() => App.Mailer.CheckLogin(config)) : null;
        // Trong lúc chờ mà người dùng đã đổi cài đặt thì bỏ kết quả cũ.
        if (gmail != null && await gmail is var g && _gmail == LinkState.Unknown) SetGmail(g);
        if (sql != null && await sql is var s && _sql == LinkState.Unknown) SetSql(s);
    }

    /// <summary>Lưu cấu hình, trả về false nếu không ghi được.</summary>
    public bool SaveConfig(AppConfig config)
    {
        try { App.Store.Save(config); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Toast(false, "Không lưu được cấu hình: " + e.Message);
            return false;
        }
        App.Engine.ResetRetries();
        return true;
    }

    // ---------- Thông báo và xác nhận ----------

    public void Toast(bool ok, string text)
    {
        ToastIcon.Text = ok ? "\uE73E" : "\uE783";
        ToastIcon.SetResourceReference(ForegroundProperty, ok ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush");
        ToastText.Text = text;
        ToastBox.Visibility = Visibility.Visible;
        _toast.Stop();
        if (ok) _toast.Start(); // lỗi thì giữ lại đến khi bấm Đóng
    }

    void HideToast()
    {
        _toast.Stop();
        ToastBox.Visibility = Visibility.Collapsed;
    }

    void OnToastClose(object sender, RoutedEventArgs e) => HideToast();

    public Task<bool> Confirm(string title, string text, string ok)
    {
        _dialog?.TrySetResult(false);
        _dialog = new();
        DialogTitle.Text = title;
        DialogText.Text = text;
        DialogOk.Content = ok;
        DialogLayer.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => DialogCancel.Focus());
        return _dialog.Task;
    }

    void CloseDialog(bool result)
    {
        DialogLayer.Visibility = Visibility.Collapsed;
        var dialog = _dialog;
        _dialog = null;
        dialog?.TrySetResult(result);
    }

    void OnDialogOk(object sender, RoutedEventArgs e) => CloseDialog(true);
    void OnDialogCancel(object sender, RoutedEventArgs e) => CloseDialog(false);
}
