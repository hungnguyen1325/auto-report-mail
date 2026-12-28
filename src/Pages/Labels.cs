using System.Globalization;
using AutoReportMail.Core;

namespace AutoReportMail.Pages;

public static class Labels
{
    public static readonly string[] Days = ["T2", "T3", "T4", "T5", "T6", "T7", "CN"];

    public static string Status(string status) => status == "uncertain" ? "Cần kiểm tra" : "Lỗi gửi tự động";

    /// <summary>"2026-12-28 17:00:05" -> "28/12/2026 17:00"</summary>
    public static string Time(string at) =>
        DateTime.TryParse(at, CultureInfo.InvariantCulture, out var t) ? $"{t:dd/MM/yyyy HH:mm}" : at;

    public static string Upcoming(DateTime slot)
    {
        var day = (slot.Date - DateTime.Today).Days switch { 0 => "hôm nay", 1 => "ngày mai", _ => $"{slot:dd/MM}" };
        return $"Lần tới: {day} lúc {slot:HH:mm}";
    }

    public static string Schedule(MailSettings r)
    {
        if (r.To.Count == 0) return "Chưa có người nhận, hãy nhập ở trang Email";
        var days = r.Days.Count == 7 ? "hằng ngày" : string.Join(" ", r.Days.Order().Select(d => Days[d]));
        var next = Core.Schedule.Next(r, DateTime.Now) is { } slot ? $"  ·  {Upcoming(slot)}" : "";
        return $"{string.Join(", ", r.Times)} {days}  ·  Báo cáo trong ngày{next}";
    }
}
