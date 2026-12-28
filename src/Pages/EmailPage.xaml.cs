using System.Windows.Automation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AutoReportMail.Core;

namespace AutoReportMail.Pages;

/// <summary>Người nhận và lịch gửi.</summary>
public partial class EmailPage : UserControl, IEditor
{
    readonly ToggleButton[] _days;
    readonly List<(ComboBox Hour, ComboBox Minute, Button Remove)> _times = [];
    string _snapshot;

    static MainWindow Shell => MainWindow.Current;

    public EmailPage()
    {
        InitializeComponent();
        var mail = App.Store.Get().Mail;
        To.Text = string.Join(", ", mail.To);
        foreach (var time in mail.Times) AddTime(time);
        _days = [.. Labels.Days.Select((label, i) => new ToggleButton
        {
            Content = label, Style = (Style)FindResource("Day"), IsChecked = mail.Days.Contains(i),
        })];
        foreach (var day in _days) DayButtons.Children.Add(day);
        SkipEmpty.IsChecked = mail.SkipEmpty;
        _snapshot = Serialize();
    }

    // ---------- Các khung giờ gửi ----------

    void AddTime(string time)
    {
        static ComboBox Box(IEnumerable<int> values, string text, string name)
        {
            var box = new ComboBox { IsEditable = true, Width = 72, ItemsSource = values.Select(v => $"{v:00}").ToList(), Text = text };
            AutomationProperties.SetName(box, name);
            return box;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 24, 10) };
        var hour = Box(Enumerable.Range(0, 24), time[..2], "Giờ");
        var minute = Box(Enumerable.Range(0, 12).Select(m => m * 5), time[3..], "Phút");
        var remove = new Button { Content = "✕", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 5, 8, 6), ToolTip = "Bỏ giờ này" };
        AutomationProperties.SetName(remove, "Bỏ giờ này");
        var entry = (hour, minute, remove);
        remove.Click += (_, _) =>
        {
            _times.Remove(entry);
            TimeRows.Children.Remove(row);
            ShowRemove();
        };
        row.Children.Add(hour);
        row.Children.Add(new TextBlock { Text = ":", Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(minute);
        row.Children.Add(remove);
        TimeRows.Children.Add(row);
        _times.Add(entry);
        ShowRemove();
    }

    /// <summary>Luôn còn ít nhất một giờ gửi.</summary>
    void ShowRemove()
    {
        foreach (var time in _times) time.Remove.Visibility = _times.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnAddTime(object sender, RoutedEventArgs e)
    {
        var used = _times.Select(t => t.Hour.Text.Trim().PadLeft(2, '0')).ToHashSet();
        var hour = new[] { 12, 17, 22, 8 }.Concat(Enumerable.Range(0, 24)).Select(h => $"{h:00}").FirstOrDefault(h => !used.Contains(h), "12");
        AddTime(hour + ":00");
    }

    string Serialize() => JsonSerializer.Serialize(new object[]
    {
        Collect().Mail, To.Text,
    });

    public bool IsDirty => Serialize() != _snapshot;

    (MailSettings Mail, List<string> Problems) Collect()
    {
        var problems = new List<string>();
        List<string> Emails(TextBox box)
        {
            var (good, bad) = Inputs.ParseEmails(box.Text);
            if (bad.Count > 0) problems.Add("Email không đúng: " + string.Join(", ", bad));
            return good;
        }
        var mail = new MailSettings
        {
            To = Emails(To),
            Times = [.. _times.Select(t => $"{t.Hour.Text.Trim().PadLeft(2, '0')}:{t.Minute.Text.Trim().PadLeft(2, '0')}").Distinct().Order()],
            Days = [.. Enumerable.Range(0, 7).Where(i => _days[i].IsChecked == true)],
            SkipEmpty = SkipEmpty.IsChecked == true,
        };
        foreach (var time in mail.Times.Where(t => !TimeOnly.TryParseExact(t, "HH:mm", out _))) problems.Add($"Giờ gửi không hợp lệ: {time}");
        if (mail.Days.Count == 0) problems.Add("Chọn ít nhất một ngày gửi.");
        return (mail, problems);
    }

    AppConfig? Save()
    {
        var (mail, problems) = Collect();
        var config = App.Store.Get();
        var old = config.Mail;
        // Vừa có người nhận hoặc đổi lịch thì tính từ bây giờ, tránh gửi ngay cho giờ đã qua.
        (mail.Subject, mail.Body, mail.ActiveFrom) = (old.Subject, old.Body, old.ActiveFrom);
        if (old.To.Count == 0 || !mail.Times.SequenceEqual(old.Times) || !mail.Days.SequenceEqual(old.Days.Order())) mail.ActivateNow(DateTime.Now);
        if (problems.Count > 0)
        {
            Shell.Toast(false, string.Join("\n", problems.Distinct()));
            return null;
        }
        config.Mail = mail;
        if (!Shell.SaveConfig(config)) return null;
        _snapshot = Serialize();
        return config;
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        if (Save() is not { } config) return;
        if (config.Mail.To.Count == 0) Shell.Toast(false, "Đã lưu, nhưng chưa có người nhận nên báo cáo chưa được gửi tự động.");
        else if (Schedule.Next(config.Mail, DateTime.Now) is { } slot)
            Shell.Toast(true, $"Đã lưu. {Labels.Upcoming(slot)}, gửi 1 email gồm 3 báo cáo đến {config.Mail.To.Count} người.");
    }
}
