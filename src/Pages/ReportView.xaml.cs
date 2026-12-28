using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AutoReportMail.Core;

namespace AutoReportMail.Pages;

public record StatusInfo(string Status, string StatusText);

/// <summary>Một tab: chọn khoảng thời gian, xem số liệu, gửi ngay.</summary>
public partial class ReportView : UserControl
{
    const int GridRows = 5000;
    readonly string _id;
    // Dữ liệu đang xem. Gửi ngay gửi đúng dữ liệu này, kèm hai báo cáo còn lại cùng khoảng thời gian.
    DateRange? _range;
    List<Table> _tables = [];
    bool _settingDates, _busy;

    static MainWindow Shell => MainWindow.Current;
    Report Current => App.Store.Get().Reports.First(r => r.Id == _id);

    public ReportView(string id)
    {
        _id = id;
        InitializeComponent();
        Preset.ItemsSource = DateRange.Presets.Select(p => p.Label).Append("Tùy chọn").ToList();
        Preset.SelectedIndex = 0;
    }

    public void Refresh()
    {
        var config = App.Store.Get();
        // App chạy qua đêm: "Hôm nay" phải sang ngày mới.
        if (!_busy && Preset.SelectedIndex is >= 0 and var i && i < DateRange.Presets.Length &&
            DateRange.Of(DateRange.Presets[i].Key, DateTime.Now).To != To.SelectedDate) OnPreset(this, null);
        ScheduleText.Text = "   " + Labels.Schedule(config.Mail);
        var problem = App.LastSend.Mark is { Status: "error" or "uncertain" } last ? last : null;
        Problem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        if (problem != null)
        {
            Chip.Content = new StatusInfo(problem.Status, Labels.Status(problem.Status));
            LastText.Text = $"{Labels.Time(problem.At)}  ·  {problem.Error}";
            LastText.ToolTip = problem.Error;
        }
        UpdateButtons();
    }

    void UpdateButtons()
    {
        Filter.IsEnabled = !_busy;
        ViewButton.IsEnabled = !_busy;
        ExcelButton.IsEnabled = TestButton.IsEnabled = SendButton.IsEnabled = !_busy && _range != null;
    }

    // ---------- Khoảng thời gian ----------

    void OnPreset(object sender, SelectionChangedEventArgs? e)
    {
        if (_settingDates || Preset.SelectedIndex < 0 || Preset.SelectedIndex >= DateRange.Presets.Length) return;
        var range = DateRange.Of(DateRange.Presets[Preset.SelectedIndex].Key, DateTime.Now);
        _settingDates = true;
        (From.SelectedDate, To.SelectedDate) = (range.From, range.To);
        _settingDates = false;
        ClearData();
    }

    void OnDate(object? sender, SelectionChangedEventArgs e)
    {
        if (_settingDates) return;
        _settingDates = true;
        Preset.SelectedIndex = DateRange.Presets.Length;
        _settingDates = false;
        ClearData();
    }

    /// <summary>Đổi ngày thì bỏ số liệu cũ, tránh gửi nhầm khoảng thời gian.</summary>
    void ClearData()
    {
        _range = null;
        _tables = [];
        Grid.ItemsSource = null;
        Grid.Visibility = Info.Visibility = TablePicker.Visibility = Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        UpdateButtons();
    }

    // ---------- Xem ----------

    /// <summary>Chạy việc lâu ở nền, khóa các nút trong lúc chờ.</summary>
    async Task<T?> Work<T>(Button button, string busy, Func<T> work) where T : class
    {
        var label = button.Content;
        button.Content = busy;
        _busy = true;
        UpdateButtons();
        try { return await Task.Run(work); }
        catch (Exception e)
        {
            Shell.Toast(false, e.Message);
            return null;
        }
        finally
        {
            button.Content = label;
            _busy = false;
            UpdateButtons();
        }
    }

    async void OnView(object sender, RoutedEventArgs e)
    {
        if (From.SelectedDate is not { } from || To.SelectedDate is not { } to)
        {
            Shell.Toast(false, "Hãy chọn đủ từ ngày và đến ngày.");
            return;
        }
        if (from > to)
        {
            Shell.Toast(false, "Từ ngày phải trước hoặc bằng đến ngày.");
            return;
        }
        ClearData();
        var (report, sql, range) = (Current, App.Store.Get().Sql, new DateRange(from.Date, to.Date));
        if (await Work(ViewButton, "Đang tải...", () => SqlSource.Run(sql, report, range)) is not { } tables) return;
        Shell.SetSql(LinkState.Ok);
        ShowData(range, tables);
    }

    void ShowData(DateRange range, List<Table> tables)
    {
        (_range, _tables) = (range, tables);
        Empty.Visibility = Visibility.Collapsed;
        Grid.Visibility = Info.Visibility = Visibility.Visible;
        TablePicker.Visibility = tables.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        TablePicker.ItemsSource = null; // danh sách mới giống hệt danh sách cũ thì WPF giữ lựa chọn và không gọi OnTable
        TablePicker.ItemsSource = tables.Select((_, i) => $"Bảng {i + 1}").ToList();
        TablePicker.SelectedIndex = 0;
        UpdateButtons();
    }

    void OnTable(object sender, SelectionChangedEventArgs e)
    {
        if (TablePicker.SelectedIndex < 0 || _range == null) return;
        var table = _tables[TablePicker.SelectedIndex];
        Grid.ItemsSource = null;
        Grid.Columns.Clear();
        static Style Cell(TextAlignment alignment)
        {
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, alignment));
            style.Setters.Add(new Setter(MarginProperty, new Thickness(6, 0, 10, 0)));
            style.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
            return style;
        }
        var (left, right) = (Cell(TextAlignment.Left), Cell(TextAlignment.Right));
        for (var i = 0; i < table.Columns.Length; i++)
        {
            var numeric = table.Rows.Select(r => r[i]).FirstOrDefault(v => v != null)
                is decimal or double or float or int or long or short or byte;
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = new TextBlock { Text = ExcelWriter.ColumnName(table, i) }, Binding = new Binding($"[{i}]"), MaxWidth = 360,
                ElementStyle = numeric ? right : left,
            });
        }
        Grid.ItemsSource = table.Rows.Take(GridRows).Select(r => r.Select(ExcelWriter.Display).ToArray()).ToList();
        Info.Text = $"{_range.Text}  ·  {ExcelWriter.Display(table.Rows.Count)} dòng" +
                    (table.Rows.Count > GridRows ? $", hiện {ExcelWriter.Display(GridRows)} dòng đầu (file Excel có đủ)" : "");
    }

    async void OnExcel(object sender, RoutedEventArgs e)
    {
        var (report, range, tables) = (Current, _range!, _tables);
        var path = await Work(ExcelButton, "Đang tạo...", () =>
        {
            var result = ExcelWriter.Export(report, range, tables);
            var folder = Path.Combine(App.PreviewFolder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, result.FileName);
            File.WriteAllBytes(file, result.Content);
            return file;
        });
        if (path == null) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Win32Exception) { Shell.Toast(false, "Máy chưa có chương trình mở file Excel. File nằm ở " + path); }
    }

    // ---------- Gửi ----------

    static void AskForRecipients()
    {
        Shell.OpenPage(MainWindow.EmailIndex);
        Shell.Toast(false, "Chưa có người nhận. Hãy nhập ở mục Người nhận rồi bấm Lưu.");
    }

    async void OnTest(object sender, RoutedEventArgs e) => await Send(TestButton, true);

    async void OnSend(object sender, RoutedEventArgs e)
    {
        var config = App.Store.Get();
        var people = config.Mail.To;
        if (people.Count == 0)
        {
            AskForRecipients();
            return;
        }
        var files = config.Reports.Select(r => ExcelWriter.FileName(r, _range!));
        if (await Shell.Confirm($"Gửi {config.Reports.Count} báo cáo đến {people.Count} người?",
                $"Một email gồm {config.Reports.Count} file:\n{string.Join("\n", files)}\n\nNgười nhận:\n{string.Join("\n", people)}", "Gửi ngay"))
            await Send(SendButton, false);
    }

    async Task Send(Button button, bool test)
    {
        var (report, range, tables) = (Current, _range!, _tables);
        var detail = await Work(button, "Đang gửi...", () =>
            App.Engine.SendNow(range, report.Id, ExcelWriter.Export(report, range, tables), test));
        if (detail != null) Shell.Toast(true, "Đã gửi: " + detail);
        Refresh();
    }
}
