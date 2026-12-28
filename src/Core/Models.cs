using System.Globalization;
using System.Text.Json.Serialization;

namespace AutoReportMail.Core;

/// <summary>Lỗi khi lấy dữ liệu hoặc gửi mail.</summary>
/// <param name="retryMinutes">Bao lâu thì thử lại.</param>
/// <param name="uncertain">Có thể mail đã đi, không được tự gửi lại.</param>
public class SendException(string message, int retryMinutes = 5, bool uncertain = false, Exception? inner = null)
    : Exception(message, inner)
{
    public int RetryMinutes { get; } = retryMinutes;
    public bool Uncertain { get; } = uncertain;
}

/// <summary>Nội dung config.json (tên khóa dạng snake_case).</summary>
public class AppConfig
{
    public string SenderName { get; set; } = "";
    public string Gmail { get; set; } = "";
    public string Password { get; set; } = "";
    public SqlConfig Sql { get; set; } = new();
    public MailSettings Mail { get; set; } = new();
    public List<Report> Reports { get; set; } = Report.Defaults();

    /// <summary>Luôn có đủ ba báo cáo, đúng thứ tự, đúng tên.</summary>
    public void Normalize()
    {
        if (Mail.Time is { } time) (Mail.Times, Mail.Time) = ([time], null);
        Reports = [.. Report.Defaults().Select(d =>
        {
            var saved = Reports.Find(r => r.Id == d.Id) ?? d;
            saved.Name = d.Name;
            if (saved.Procedure == "") (saved.Procedure, saved.Params) = (d.Procedure, d.Params);
            return saved;
        })];
    }
}

public class SqlConfig
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    /// <summary>"sql" hoặc "windows".</summary>
    public string Auth { get; set; } = "sql";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
}

/// <summary>Người nhận, nội dung mail và lịch gửi, dùng chung cho mọi báo cáo.</summary>
public class MailSettings
{
    public List<string> To { get; set; } = [];
    // Tiêu đề và nội dung không có trên giao diện, cần đổi thì sửa trong config.json.
    public string Subject { get; set; } = "{ten_bao_cao} {khoang_thoi_gian}";
    public string Body { get; set; } =
        "Kính gửi anh/chị,\n\nEm gửi {ten_bao_cao} {khoang_thoi_gian} trong file đính kèm.\n\nTrân trọng.";

    /// <summary>Các giờ gửi trong ngày, dạng HH:mm, tăng dần.</summary>
    public List<string> Times { get; set; } = ["17:00"];
    /// <summary>Cấu hình của bản cũ chỉ có một giờ gửi, được chuyển sang Times khi đọc.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Time { get; set; }
    /// <summary>0 = thứ Hai ... 6 = Chủ nhật.</summary>
    public List<int> Days { get; set; } = [0, 1, 2, 3, 4, 5];
    public bool SkipEmpty { get; set; }
    /// <summary>Chỉ tính các giờ gửi từ mốc này, tránh gửi ngay cho giờ đã qua khi vừa có người nhận hoặc đổi lịch.</summary>
    public string ActiveFrom { get; set; } = "";

    public void ActivateNow(DateTime now) => ActiveFrom = now.ToString("yyyy-MM-ddTHH:mm:00");
}

public class Report
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Procedure { get; set; } = "";
    public string Params { get; set; } = "";

    /// <summary>"Báo cáo bán hàng, trả hàng, sổ quỹ"</summary>
    public static string JoinNames(IEnumerable<Report> reports)
    {
        const string prefix = "Báo cáo ";
        return prefix + string.Join(", ", reports.Select(r => r.Name.StartsWith(prefix) ? r.Name[prefix.Length..] : r.Name));
    }

    // '' = không lọc theo mặt hàng, nhóm, kho, nhân viên, khách
    const string InvoiceParams = "@dFrom = {tu_ngay}\n@dTo = {den_ngay}\n@cMa_vt = ''\n@cMa_nhom = ''\n" +
                                 "@cMa_kho = ''\n@cMa_bpkd = ''\n@cMa_doitac = ''";

    /// <summary>Ba báo cáo cố định. Procedure và tham số không có trên giao diện, cần đổi thì sửa trong config.json.</summary>
    public static List<Report> Defaults() =>
    [
        new() { Id = "ban-hang", Name = "Báo cáo bán hàng", Procedure = "dbo.fs_HG_BKHDBH", Params = InvoiceParams },
        new() { Id = "tra-hang", Name = "Báo cáo trả hàng", Procedure = "dbo.fs_HG_BKHDF", Params = InvoiceParams },
        new()
        {
            Id = "so-quy", Name = "Báo cáo sổ quỹ", Procedure = "dbo.fs_HG_BCQUY11",
            Params = "@dFrom = {tu_ngay}\n@dTo = {den_ngay}\n@cAcct = 111\n@cKhach = ''\n@cNvQuy = ''", // 111: tiền mặt
        },
    ];
}

/// <summary>Khoảng ngày của báo cáo, tính cả hai đầu.</summary>
public record DateRange(DateTime From, DateTime To)
{
    public static readonly (string Key, string Label)[] Presets =
    [
        ("today", "Hôm nay"), ("yesterday", "Hôm qua"), ("last7", "7 ngày qua"),
        ("this_month", "Tháng này"), ("last_month", "Tháng trước"),
    ];

    public static DateRange Of(string preset, DateTime day)
    {
        day = day.Date;
        var month = new DateTime(day.Year, day.Month, 1);
        return preset switch
        {
            "yesterday" => new(day.AddDays(-1), day.AddDays(-1)),
            "last7" => new(day.AddDays(-6), day),
            "this_month" => new(month, day),
            "last_month" => new(month.AddMonths(-1), month.AddDays(-1)),
            _ => new(day, day),
        };
    }

    string Format(string format, string separator)
    {
        string F(DateTime d) => d.ToString(format, CultureInfo.InvariantCulture);
        return From == To ? F(From) : F(From) + separator + F(To);
    }

    /// <summary>01/12/2026 - 28/12/2026</summary>
    public string Text => Format("dd/MM/yyyy", " - ");
    /// <summary>01-12-2026_28-12-2026</summary>
    public string FileText => Format("dd-MM-yyyy", "_");
}

public record Table(string[] Columns, List<object?[]> Rows);

public record ExportResult(string FileName, byte[] Content, int RowCount);
