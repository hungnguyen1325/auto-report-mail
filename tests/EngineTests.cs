using System.Text;
using AutoReportMail.Core;
using MailKit.Security;
using MimeKit;

namespace AutoReportMail.Tests;

public sealed class EngineTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("arm-test-").FullName;
    readonly FakeGmail _gmail = new();
    readonly ConfigStore _store;
    readonly LastSend _last;
    readonly Engine _engine;
    readonly Mailer _mailer;
    readonly List<string> _notes = [];
    readonly DateTime _now = DateTime.Now;
    readonly DateTime _slot;
    readonly Report _report;
    readonly MailSettings _mail;
    static readonly DateRange Range = DateRange.Of("today", new(2026, 12, 28));
    ExportResult _export = new("Báo cáo bán hàng_28-12-2026.xlsx", [.. Enumerable.Range(0, 9000).Select(i => (byte)i)], 5);

    public EngineTests()
    {
        _store = new(_dir);
        _last = new(_dir);
        _mailer = new(c => c.Connect("127.0.0.1", _gmail.Port, SecureSocketOptions.None));
        _engine = new(_store, _last, _mailer, (_, _, _) => _export);
        _engine.Notify = (_, _, text) => _notes.Add(text);
        var t = _now.AddMinutes(-1);
        _slot = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0);
        _report = new Report
        {
            Id = "ban-hang", Name = "Báo cáo bán hàng",
        };
        _mail = new MailSettings
        {
            To = ["a@x.vn", "b@x.vn", "c@x.vn"], Days = [0, 1, 2, 3, 4, 5, 6], Times = [$"{_slot:HH:mm}"],
        };
        Save();
    }

    Engine NewEngine() => new(_store, new LastSend(_dir), _mailer, (_, _, _) => _export);

    void Save() => _store.Save(new AppConfig
    {
        SenderName = "Kế toán", Gmail = "me@gmail.com", Password = Secret.Encrypt("abcd"), Mail = _mail, Reports = [_report],
    });

    string? Status => _last.Mark?.Status;

    public void Dispose()
    {
        _gmail.Dispose();
        Directory.Delete(_dir, true);
    }

    [Fact]
    public void Content_is_intact()
    {
        _mail.Body = "Dòng 1\n.dòng bắt đầu bằng chấm\nngày {khoang_thoi_gian}";
        Save();
        _engine.SendNow(Range, _report.Id, _export, false);
        var (recipients, data) = Assert.Single(_gmail.Mails);
        Assert.Equal(["a@x.vn", "b@x.vn", "c@x.vn"], recipients);
        var message = MimeMessage.Load(new MemoryStream(Encoding.Latin1.GetBytes(data)));
        Assert.Equal("Báo cáo bán hàng 28/12/2026", message.Subject);
        Assert.Contains("\n.dòng bắt đầu", message.TextBody!.Replace("\r", ""));
        var part = Assert.IsType<MimePart>(Assert.Single(message.Attachments));
        Assert.Equal("Báo cáo bán hàng_28-12-2026.xlsx", part.FileName);
        var body = new MemoryStream();
        part.Content!.DecodeTo(body);
        Assert.Equal(_export.Content, body.ToArray());
    }

    [Fact]
    public void Test_send_goes_only_to_self()
    {
        _engine.SendNow(Range, _report.Id, _export, true);
        var (recipients, data) = Assert.Single(_gmail.Mails);
        Assert.Equal(["me@gmail.com"], recipients);
        Assert.DoesNotContain("x.vn", data);
    }

    [Fact]
    public void Schedule_sends_once_even_after_restart()
    {
        _engine.Tick(_now);
        _engine.Tick(_now.AddSeconds(30));
        NewEngine().Tick(_now);
        Assert.Single(_gmail.Mails);
        Assert.Equal("done", Status);
    }

    [Fact]
    public void Nothing_is_sent_without_recipients()
    {
        _mail.To = [];
        Save();
        _engine.Tick(_now);
        Assert.Empty(_gmail.Mails);
    }

    [Fact]
    public void Connection_drop_retries_and_logs_once()
    {
        _gmail.Mode = "drop_before";
        foreach (var minutes in new[] { 0, 1, 6 }) _engine.Tick(_now.AddMinutes(minutes));
        Assert.Equal("error", Status);
        Assert.Single(_notes);
        _gmail.Mode = "ok";
        _engine.Tick(_now.AddMinutes(12));
        Assert.Equal("done", Status);
        Assert.Single(_gmail.Mails);
    }

    [Fact]
    public void Uncertain_send_is_never_repeated()
    {
        _gmail.Mode = "drop_after";
        _engine.Tick(_now);
        Assert.Equal("uncertain", Status);
        _gmail.Mode = "ok";
        _engine.ResetRetries();
        _engine.Tick(_now.AddMinutes(30));
        Assert.Single(_gmail.Mails);
    }

    [Fact]
    public void Crash_while_sending_is_not_resent()
    {
        _last.Set($"{_slot:yyyy-MM-dd HH:mm}", "sending");
        var restarted = new LastSend(_dir);
        Assert.True(restarted.Interrupted);
        Assert.Equal("uncertain", restarted.Mark!.Status);
        NewEngine().Tick(_now);
        Assert.Empty(_gmail.Mails);
    }

    [Fact]
    public void Wrong_password_is_reported()
    {
        _gmail.Mode = "auth";
        Assert.Contains("từ chối đăng nhập", Assert.Throws<SendException>(() => _mailer.CheckLogin(_store.Get())).Message);
    }

    [Fact]
    public void Refused_recipients()
    {
        _gmail.Refuse = ["b@x.vn"];
        Assert.Contains("Bị từ chối: b@x.vn", _engine.SendNow(Range, _report.Id, _export, false));
        _gmail.Refuse = ["a@x.vn", "b@x.vn", "c@x.vn"];
        Assert.Contains("tất cả người nhận", Assert.Throws<SendException>(() => _engine.SendNow(Range, _report.Id, _export, false)).Message);
        Assert.Single(_gmail.Mails);
    }

    [Fact]
    public void Too_large_file_fails()
    {
        _export = _export with { Content = new byte[Inputs.MaxFileBytes + 1] };
        Assert.Contains("quá lớn", Assert.Throws<SendException>(() => _engine.SendNow(Range, _report.Id, _export, false)).Message);
        Assert.Empty(_gmail.Mails);
    }

    [Fact]
    public void Empty_report_skipped_on_schedule_but_sent_by_hand()
    {
        _mail.SkipEmpty = true;
        Save();
        _export = _export with { RowCount = 0 };
        _engine.Tick(_now);
        _engine.Tick(_now.AddMinutes(1));
        Assert.Equal("done", Status);
        Assert.Empty(_gmail.Mails);
        _engine.SendNow(Range, _report.Id, _export, false);
        Assert.Single(_gmail.Mails);
    }

    static ExportResult Export(Report report, DateRange range, int rows = 1) =>
        new(ExcelWriter.FileName(report, range), Encoding.UTF8.GetBytes(report.Id), rows);

    void UseThreeReports()
    {
        var config = _store.Get();
        config.Reports = Report.Defaults();
        _store.Save(config);
    }

    static MimeMessage Parse(string data) => MimeMessage.Load(new MemoryStream(Encoding.Latin1.GetBytes(data)));

    static string Text(MimeEntity part)
    {
        var body = new MemoryStream();
        ((MimePart)part).Content!.DecodeTo(body);
        return Encoding.UTF8.GetString(body.ToArray());
    }

    [Fact]
    public void Three_reports_go_in_one_mail_with_three_files()
    {
        UseThreeReports();
        var engine = new Engine(_store, _last, _mailer, (_, r, d) => Export(r, d));
        engine.Tick(_now);
        engine.Tick(_now.AddMinutes(1));
        var (recipients, data) = Assert.Single(_gmail.Mails);
        Assert.Equal(["a@x.vn", "b@x.vn", "c@x.vn"], recipients);
        var message = Parse(data);
        Assert.Equal($"Báo cáo bán hàng, trả hàng, sổ quỹ {_slot:dd/MM/yyyy}", message.Subject);
        Assert.Contains($"Em gửi báo cáo bán hàng, trả hàng, sổ quỹ {_slot:dd/MM/yyyy} trong file đính kèm.", message.TextBody);
        Assert.Equal(["Báo cáo bán hàng", "Báo cáo trả hàng", "Báo cáo sổ quỹ"],
            message.Attachments.Select(a => a.ContentDisposition!.FileName!.Split('_')[0]));
        Assert.Equal(["ban-hang", "tra-hang", "so-quy"], message.Attachments.Select(Text));
        Assert.Equal("done", Status);
    }

    [Fact]
    public void Send_now_uses_viewed_data_and_loads_the_others()
    {
        UseThreeReports();
        var engine = new Engine(_store, _last, _mailer, (_, r, d) => Export(r, d));
        engine.SendNow(Range, "tra-hang", new("dang-xem.xlsx", Encoding.UTF8.GetBytes("đang xem"), 1), false);
        Assert.Equal(["ban-hang", "đang xem", "so-quy"], Parse(Assert.Single(_gmail.Mails).Data).Attachments.Select(Text));
    }

    [Fact]
    public void Each_time_slot_sends_once_with_its_time_in_the_subject()
    {
        var day = new DateTime(2026, 12, 28);
        _mail.Times = ["12:00", "17:00"];
        Save();
        foreach (var hour in new[] { 12, 13, 17, 18 }) _engine.Tick(day.AddHours(hour));
        Assert.Equal(["Báo cáo bán hàng 28/12/2026 - 12:00", "Báo cáo bán hàng 28/12/2026 - 17:00"],
            _gmail.Mails.Select(m => Parse(m.Data).Subject));
    }

    [Fact]
    public void Only_the_latest_scheduled_send_is_remembered()
    {
        _engine.SendNow(Range, _report.Id, _export, true);
        _gmail.Mode = "drop_before";
        Assert.Throws<SendException>(() => _engine.SendNow(Range, _report.Id, _export, false));
        Assert.Null(_last.Mark); // gửi tay không để lại dấu
        _gmail.Mode = "ok";
        _last.Set("2020-01-01 17:00", "done");
        _engine.Tick(_now);
        _engine.Tick(_now.AddMinutes(1));
        Assert.Equal($"{_slot:yyyy-MM-dd HH:mm}", new LastSend(_dir).Mark!.Slot);
        Assert.Equal(2, _gmail.Mails.Count);
    }

    [Fact]
    public void One_failing_report_holds_the_whole_mail_until_retry()
    {
        UseThreeReports();
        var broken = true;
        var engine = new Engine(_store, _last, _mailer, (_, r, d) =>
            broken && r.Id == "so-quy" ? throw new SendException("mất kết nối SQL") : Export(r, d));
        engine.Tick(_now);
        Assert.Empty(_gmail.Mails);
        Assert.Equal("Báo cáo sổ quỹ: mất kết nối SQL", _last.Mark!.Error);
        broken = false;
        engine.Tick(_now.AddMinutes(6));
        Assert.Equal(3, Parse(Assert.Single(_gmail.Mails).Data).Attachments.Count());
    }

    [Fact]
    public void Empty_file_is_left_out_only_when_asked()
    {
        _mail.SkipEmpty = true;
        Save();
        UseThreeReports();
        new Engine(_store, _last, _mailer, (_, r, d) => Export(r, d, r.Id == "tra-hang" ? 0 : 1)).Tick(_now);
        var message = Parse(Assert.Single(_gmail.Mails).Data);
        Assert.Equal(["ban-hang", "so-quy"], message.Attachments.Select(Text));
        Assert.StartsWith("Báo cáo bán hàng, sổ quỹ ", message.Subject);
    }

    [Fact]
    public void Schedule_always_sends_the_slot_day()
    {
        DateRange? used = null;
        new Engine(_store, _last, _mailer, (_, _, r) => { used = r; return _export; }).SendScheduled(_slot.AddDays(-1));
        Assert.Equal(new DateRange(_slot.Date.AddDays(-1), _slot.Date.AddDays(-1)), used);
    }
}
