using System.Windows.Controls;
using AutoReportMail.Core;

namespace AutoReportMail.Pages;

/// <summary>Ba tab báo cáo. Mỗi tab giữ dữ liệu đang xem khi chuyển qua lại.</summary>
public partial class ReportsPage : UserControl, IRefreshable
{
    readonly ReportView[] _views;

    public ReportsPage()
    {
        InitializeComponent();
        var reports = App.Store.Get().Reports;
        _views = [.. reports.Select(r => new ReportView(r.Id))];
        Tabs.ItemsSource = reports;
        Tabs.SelectedIndex = 0;
    }

    void OnTab(object sender, SelectionChangedEventArgs e)
    {
        if (Tabs.SelectedIndex < 0) return;
        Host.Content = _views[Tabs.SelectedIndex];
        Refresh();
    }

    public void Refresh() => _views[Tabs.SelectedIndex].Refresh();
}
