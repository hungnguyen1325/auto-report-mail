using System.Globalization;

namespace AutoReportMail.Core;

public static class Schedule
{
    const int CatchUpDays = 7;

    /// <summary>Các lượt gửi trong một ngày, tăng dần.</summary>
    static IEnumerable<DateTime> On(DateTime day, MailSettings mail) => !RunsOn(mail, day) ? [] :
        mail.Times.Select(t => day.Date + TimeSpan.ParseExact(t, @"hh\:mm", CultureInfo.InvariantCulture)).Order();

    static bool RunsOn(MailSettings mail, DateTime day) => mail.Days.Contains(((int)day.DayOfWeek + 6) % 7);

    /// <summary>Lần gửi gần nhất đã đến hạn, kể cả lần bị lỡ khi máy tắt. Lỡ nhiều lần thì chỉ gửi bù lần này.</summary>
    public static DateTime? Latest(MailSettings mail, DateTime now)
    {
        var due = Enumerable.Range(0, CatchUpDays + 1).SelectMany(back => On(now.AddDays(-back), mail))
            .Where(slot => slot <= now).ToList();
        if (due.Count == 0) return null;
        var slot = due.Max();
        return mail.ActiveFrom != "" && slot < DateTime.Parse(mail.ActiveFrom, CultureInfo.InvariantCulture) ? null : slot;
    }

    public static DateTime? Next(MailSettings mail, DateTime now) => Enumerable.Range(0, 8)
        .SelectMany(ahead => On(now.AddDays(ahead), mail)).Where(slot => slot > now).Cast<DateTime?>().FirstOrDefault();
}

/// <summary>Bộ hẹn giờ và quy trình gửi. Notify được gọi từ luồng nền.</summary>
public class Engine(ConfigStore store, LastSend lastSend, Mailer mailer, Func<AppConfig, Report, DateRange, ExportResult> export)
{
    readonly Lock _sendLock = new();
    readonly AutoResetEvent _wake = new(false);
    Dictionary<string, DateTime> _nextTry = [];
    volatile bool _stop;

    /// <summary>(thành công, tên báo cáo, nội dung)</summary>
    public Action<bool, string, string> Notify { get; set; } = (_, _, _) => { };

    public void Start() => new Thread(Loop) { IsBackground = true, Name = "Scheduler" }.Start();

    public void Stop()
    {
        _stop = true;
        _wake.Set();
    }

    /// <summary>Gọi sau khi sửa cấu hình để thử lại ngay.</summary>
    public void ResetRetries()
    {
        _nextTry = [];
        _wake.Set();
    }

    void Loop()
    {
        var lastError = "";
        while (!_stop)
        {
            try
            {
                Tick(DateTime.Now);
                lastError = "";
            }
            catch (Exception e) // luồng nền phải sống sót qua mọi lỗi
            {
                if (e.Message != lastError) Notify(false, "Lỗi bộ hẹn giờ", e.Message);
                lastError = e.Message;
            }
            _wake.WaitOne(TimeSpan.FromSeconds(15));
        }
    }

    static string SlotText(DateTime slot) => slot.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public void Tick(DateTime now)
    {
        var config = store.Get();
        // Luôn tự động gửi, chỉ cần đã có người nhận.
        if (config.Mail.To.Count == 0 || Schedule.Latest(config.Mail, now) is not { } slot) return;
        var retries = _nextTry;
        var key = SlotText(slot);
        if (retries.TryGetValue(key, out var at) && at > now) return;
        if (lastSend.Handled(key)) return;
        try { SendScheduled(slot); }
        catch (SendException e) { retries[key] = now.AddMinutes(e.RetryMinutes); }
    }

    /// <summary>Luôn gửi số liệu của ngày đến hạn, kể cả khi gửi bù vào hôm sau.</summary>
    public void SendScheduled(DateTime slot)
    {
        var range = new DateRange(slot.Date, slot.Date);
        Send(SlotText(slot), range, (config, report) => export(config, report, range), false);
    }

    /// <summary>
    /// Gửi ngay cả ba báo cáo. Báo cáo đang xem thì gửi đúng số liệu trên màn hình, hai báo cáo kia lấy mới từ SQL.
    /// test: chỉ gửi về chính Gmail của mình.
    /// </summary>
    public string SendNow(DateRange range, string viewedId, ExportResult viewed, bool test) =>
        Send("", range, (config, report) => report.Id == viewedId ? viewed : export(config, report, range), test);

    /// <summary>Một mail, mỗi báo cáo một file. Một báo cáo lỗi thì chưa gửi gì, để không có mail thiếu file.</summary>
    string Send(string slotText, DateRange range, Func<AppConfig, Report, ExportResult> produce, bool test)
    {
        string detail;
        List<string> refused;
        lock (_sendLock)
        {
            // Vừa chờ xong lượt gửi khác thì kiểm tra lại, tránh gửi trùng.
            if (slotText != "" && lastSend.Handled(slotText)) return "";
            var config = store.Get();
            var before = lastSend.Mark;
            try
            {
                List<string> recipients = test ? [config.Gmail] : config.Mail.To;
                if (recipients.Count == 0) throw new SendException("Chưa có người nhận trong trang Email.", 60);
                var files = config.Reports.Select(report => (Report: report, File: Produce(config, report))).ToList();
                if (slotText != "" && config.Mail.SkipEmpty) files.RemoveAll(f => f.File.RowCount == 0);
                if (files.Count == 0)
                {
                    detail = $"Không gửi vì không có dữ liệu {range.Text}.";
                    lastSend.Set(slotText, "done"); // chỉ xảy ra khi gửi theo lịch
                    Notify(true, Title, detail);
                    return detail;
                }
                Inputs.CheckSize(files.Sum(f => (long)f.File.Content.Length));
                var name = Report.JoinNames(files.Select(f => f.Report));
                var message = Mailer.Build(config, name, range, files.Select(f => f.File), test,
                    slotText != "" && config.Mail.Times.Count > 1 ? slotText[^5..] : "");
                var summary = $"{name} {range.Text} ({files.Count} file)";
                if (slotText != "") lastSend.Set(slotText, "sending");
                refused = mailer.Send(config, message, recipients);
                detail = test ? $"(Gửi thử) {summary} → {config.Gmail}"
                    : $"{summary} → {recipients.Count - refused.Count} người nhận";
            }
            catch (Exception e)
            {
                var error = e as SendException ?? new SendException($"Lỗi không mong đợi: {e.Message}", 30, inner: e);
                RecordFailure(slotText, before, error);
                if (error == e) throw;
                throw error;
            }
            if (refused.Count > 0) detail += ". Bị từ chối: " + string.Join(", ", refused);
            if (slotText != "") lastSend.Set(slotText, "done");
        }
        Notify(refused.Count == 0, Title, detail);
        return detail;

        ExportResult Produce(AppConfig config, Report report)
        {
            try { return produce(config, report); }
            catch (SendException e) { throw new SendException($"{report.Name}: {e.Message}", e.RetryMinutes, inner: e); }
        }
    }

    const string Title = "Gửi báo cáo";

    void RecordFailure(string slotText, SendMark? before, SendException error)
    {
        if (slotText != "") lastSend.Set(slotText, error.Uncertain ? "uncertain" : "error", error.Message);
        // Thử lại nhiều lần với cùng một lỗi thì chỉ báo một lần.
        if (slotText != "" && before?.Slot == slotText && before.Error == error.Message) return;
        Notify(false, Title, error.Message);
    }
}
