using AutoReportMail.Core;
using ClosedXML.Excel;

namespace AutoReportMail.Tests;

public class CoreTests
{
    static readonly DateTime Day = new(2026, 12, 28, 17, 0, 0);
    static readonly DateRange Month = DateRange.Of("this_month", Day);
    static readonly MailSettings Weekdays = new() { Times = ["17:00"], Days = [0, 1, 2, 3, 4] };

    [Fact]
    public void Slots()
    {
        var mondayMorning = new DateTime(2026, 12, 28, 8, 0, 0);
        Assert.Equal(new(2026, 12, 25, 17, 0, 0), Schedule.Latest(Weekdays, mondayMorning));
        Assert.Equal(Day, Schedule.Next(Weekdays, mondayMorning));
        Assert.Equal(Day, Schedule.Latest(Weekdays, Day));
        Assert.Equal(Day, Schedule.Next(Weekdays, new(2026, 12, 25, 17, 0, 0)));
    }

    [Fact]
    public void Several_times_a_day()
    {
        var mail = new MailSettings { Times = ["22:00", "08:00", "12:00"], Days = [0, 1, 2, 3, 4] };
        DateTime At(int day, int hour, int minute = 0) => new(2026, 12, day, hour, minute, 0); // 28 là thứ Hai
        Assert.Equal(At(28, 8), Schedule.Latest(mail, At(28, 11, 59)));
        Assert.Equal(At(28, 12), Schedule.Latest(mail, At(28, 12)));
        Assert.Equal(At(28, 22), Schedule.Latest(mail, At(29, 7)));
        Assert.Equal(At(25, 22), Schedule.Latest(mail, At(28, 7)));
        Assert.Equal(At(28, 12), Schedule.Next(mail, At(28, 8)));
        Assert.Equal(At(29, 8), Schedule.Next(mail, At(28, 22)));
        mail.ActivateNow(At(28, 12, 30));
        Assert.Null(Schedule.Latest(mail, At(28, 13)));
    }

    [Fact]
    public void New_schedule_does_not_send_for_past_slot()
    {
        var mail = new MailSettings { Days = Weekdays.Days, Times = Weekdays.Times };
        mail.ActivateNow(new(2026, 12, 28, 18, 0, 30));
        Assert.Null(Schedule.Latest(mail, new(2026, 12, 28, 18, 5, 0)));
        Assert.Equal(new(2026, 12, 29, 17, 0, 0), Schedule.Latest(mail, new(2026, 12, 29, 17, 1, 0)));
    }

    [Fact]
    public void Emails()
    {
        var (good, bad) = Inputs.ParseEmails("a@x.vn; b@y.com\nA@x.vn, sai@, c d");
        Assert.Equal(["a@x.vn", "b@y.com"], good);
        Assert.Equal(["sai@", "c", "d"], bad);
    }

    [Fact]
    public void Statement_and_params()
    {
        var parameters = SqlSource.ParseParams("@Tu = {tu_ngay}\r\n@Den={den_ngay}\n@Kho = NULL\n@Bo =\n@Rong = ''", Month);
        Assert.Equal([("@Tu", "20261201"), ("@Den", "20261228"), ("@Kho", null), ("@Rong", "")], parameters);
        Assert.Equal("EXEC [dbo].[sp_X] @Tu = @p0, @Den = @p1, @Kho = NULL, @Rong = @p3",
            SqlSource.BuildStatement("dbo.sp_X", parameters));
        Assert.Throws<SendException>(() => SqlSource.ParseParams("Tu = 1", Month));
    }

    [Theory]
    [InlineData("")]
    [InlineData("dbo.x; DROP TABLE a")]
    [InlineData("x y")]
    [InlineData("a.b.c.d")]
    [InlineData("[x")]
    [InlineData("x\n")]
    public void Bad_procedure_names_blocked(string name)
    {
        if (name == "x\n") Assert.Equal(["[x]"], SqlSource.QuoteName(name));
        else Assert.Throws<SendException>(() => SqlSource.QuoteName(name));
    }

    [Theory]
    [InlineData("fs_DEL_DATABASE", true)]
    [InlineData("fs_DeletePC1", true)]
    [InlineData("fs_PostHDT", true)]
    [InlineData("fs_HG_CHUYEN_NAM_QUY", true)]
    [InlineData("fs_HG_UpdateDvt", true)]
    [InlineData("fs_HG_BKHDBH_DETAIL", false)]
    [InlineData("fs_HG_BKHDF", false)]
    [InlineData("fs_HG_BCQUY11", false)]
    [InlineData("bc_doanh_thu_nhom", false)]
    public void Writer_names(string name, bool writer) => Assert.Equal(writer, SqlSource.LooksLikeWriter(name));

    [Fact]
    public void Quoted_names() =>
        Assert.Equal(["[DB]", "[dbo]", "[Báo cáo]"], SqlSource.QuoteName("DB.dbo.[Báo cáo]"));

    [Fact]
    public void Unreachable_sql_server()
    {
        var sql = new SqlConfig { Server = "127.0.0.1,1", Database = "d", User = "u", Password = Secret.Encrypt("a;b}c") };
        Assert.Contains("Không kết nối được", Assert.Throws<SendException>(() => SqlSource.Check(sql)).Message);
    }

    [Fact]
    public void Excel_values()
    {
        object?[] row = ["001", 1234.5m, Day.Date, Day, "=1+1\u0001", 100000000000000000L, null, new DateTime(1753, 1, 1), new TimeSpan(8, 5, 0)];
        var table = new Table(["Mã", "Tiền", "Ngày", "Giờ", "Chuỗi", "Dài", "", "Cũ", "TG"], [row]);
        var result = ExcelWriter.Export(Report.Defaults()[0], Month, [table, new(["B"], [])]);
        Assert.Equal(("Báo cáo bán hàng_01-12-2026_28-12-2026.xlsx", 1), (result.FileName, result.RowCount));
        using var book = new XLWorkbook(new MemoryStream(result.Content));
        Assert.Equal(["Báo cáo 1", "Báo cáo 2"], book.Worksheets.Select(w => w.Name));
        var sheet = book.Worksheet(1);
        Assert.Equal("001", sheet.Cell("B5").GetText());
        Assert.Equal(1234.5, sheet.Cell("C5").GetDouble());
        Assert.Equal(Day.Date, sheet.Cell("D5").GetDateTime());
        Assert.Equal(Day, sheet.Cell("E5").GetDateTime());
        Assert.Equal("=1+1", sheet.Cell("F5").GetText());
        Assert.False(sheet.Cell("F5").HasFormula);
        Assert.Equal("100000000000000000", sheet.Cell("G5").GetText());
        Assert.Equal("Cột 7", sheet.Cell("H4").GetText());
        Assert.True(sheet.Cell("H5").IsEmpty());
        Assert.Equal("01/01/1753", sheet.Cell("I5").GetText());
    }

    [Fact]
    public void Excel_layout()
    {
        IXLWorksheet Sheet(Report report, Table table) =>
            new XLWorkbook(new MemoryStream(ExcelWriter.Export(report, Month, [table]).Content)).Worksheet(1);
        var reports = Report.Defaults();

        var sales = Sheet(reports[0], Columns.Localize(new(["So_ct", "DoitacName", "Tong_tien", "Thanh_toan"],
            [[null, "Tổng", null, 324m], ["T1", "A", 100m, 108m], ["T2", "B", 200m, 216m]])));
        Assert.Equal("BÁO CÁO BÁN HÀNG", sales.Cell("A1").GetText());
        Assert.Equal("Từ ngày 01/12/2026 đến ngày 28/12/2026", sales.Cell("A2").GetText());
        Assert.Equal(["STT", "Số chứng từ", "Khách hàng", "Tiền trước thuế", "Thanh toán"], sales.Row(4).CellsUsed().Select(x => x.GetText()));
        Assert.Equal((1, "T1"), (sales.Cell("A5").GetValue<int>(), sales.Cell("B5").GetText()));
        Assert.Equal(("Tổng", 300, 324), (sales.Cell("C7").GetText(), sales.Cell("D7").GetDouble(), sales.Cell("E7").GetDouble()));
        Assert.True(sales.Cell("C7").Style.Font.Bold);
        Assert.False(sales.AutoFilter.IsEnabled); // nút lọc che mất chữ đầu cột

        var cash = Sheet(reports[2], Columns.Localize(new(["So_ct", "Dien_giai", "ps_co"],
            [["", "DƯ ĐẦU", 5m], ["", "PHÁT SINH CÓ", 2m], ["", "DƯ CUỐI", 7m], ["P1", null, 2m]])));
        Assert.Equal(["DƯ ĐẦU", "", "PHÁT SINH CÓ", "DƯ CUỐI"], Enumerable.Range(5, 4).Select(r => cash.Cell(r, 3).GetString()));

        // Google Sheets chỉ đọc đúng độ rộng khi các cột được ghi theo thứ tự và không có dải cột thừa
        var file = ExcelWriter.Export(reports[0], Month, [new(["Số chứng từ", "Khách hàng"], [["T1", "A"]])]).Content;
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(file));
        using var xml = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cols = System.Xml.Linq.XDocument.Load(xml).Descendants().Where(e => e.Name.LocalName == "col")
            .Select(e => ((int)e.Attribute("min")!, (int)e.Attribute("max")!)).ToList();
        Assert.Equal([(1, 1), (2, 2), (3, 3)], cols);

        // Nội dung dài ở dòng xa vẫn được tính độ rộng, quá dài thì xuống dòng
        var rows = Enumerable.Range(1, 300).Select(i => new object?[] { $"T{i}", i == 299 ? new string('x', 30) : i == 300 ? new string('y', 120) : "A" });
        var wide = Sheet(reports[0], new(["Số chứng từ", "Khách hàng"], [.. rows]));
        Assert.Equal(50, wide.Column(3).Width);
        Assert.True(wide.Cell("C304").Style.Alignment.WrapText && wide.Row(304).Height > 40);
        Assert.False(wide.Cell("C303").Style.Alignment.WrapText);

        Assert.Equal("Không có dữ liệu", Sheet(reports[1], new(["Số chứng từ"], [])).Cell("A5").GetText());
    }

    [Fact]
    public void Columns_are_vietnamese_and_technical_ones_hidden()
    {
        var table = Columns.Localize(new(["Stt_rec", "ngay_ct", "DoitacName", "Cot_moi", "SortOrder"],
            [["HD1", "ngày", "Khách A", 5, 1], [null, null, "Tổng", 9, 0]]));
        Assert.Equal(["Ngày chứng từ", "Khách hàng", "Cot_moi"], table.Columns);
        Assert.Equal(new object?[] { "ngày", "Khách A", 5 }, table.Rows[0]);
        Assert.Equal(new object?[] { null, "Tổng", 9 }, table.Rows[1]);
    }

    [Fact]
    public void Total_and_balance_rows_do_not_count_as_data()
    {
        Table Sales(params object?[][] rows) => Columns.Localize(new(["So_ct", "DoitacName"], [.. rows]));
        int Count(Table t) => ExcelWriter.Export(Report.Defaults()[0], Month, [t]).RowCount;
        Assert.Equal(0, Count(Sales([null, "Tổng"], ["", "DƯ ĐẦU"])));
        Assert.Equal(1, Count(Sales([null, "Tổng"], ["T77", "Khách A"])));
    }

    [Fact]
    public void Config_always_has_three_reports()
    {
        var dir = Directory.CreateTempSubdirectory("arm-test-").FullName;
        var file = Path.Combine(dir, "config.json");
        File.WriteAllText(file,
            """{"sender_name":"Kế toán","gmail":"me@gmail.com","password":"","sql":{"server":"s"},"reports":[{"id":"so-quy","name":"cũ","procedure":"dbo.q","to":["cu@x.vn"]}],"mail":{"time":"22:00","days":[0,6]}}""");
        var store = new ConfigStore(dir);
        var config = store.Get();
        Assert.Equal("", store.Warning);
        Assert.Equal(["Báo cáo bán hàng", "Báo cáo trả hàng", "Báo cáo sổ quỹ"], config.Reports.Select(r => r.Name));
        Assert.Equal(("Kế toán", "s", "dbo.q"), (config.SenderName, config.Sql.Server, config.Reports[2].Procedure));
        Assert.Equal("dbo.fs_HG_BKHDBH", config.Reports[0].Procedure);
        Assert.All(config.Reports, r => SqlSource.ParseParams(r.Params, Month));
        store.Save(config);
        Assert.Equal([0, 6], new ConfigStore(dir).Get().Mail.Days);
        Assert.Equal(["22:00"], new ConfigStore(dir).Get().Mail.Times); // cấu hình cũ chỉ có một giờ
        Assert.DoesNotContain("\"time\"", File.ReadAllText(file));
        File.WriteAllText(file, "{hong");
        Assert.NotEqual("", new ConfigStore(dir).Warning);
        Assert.Single(Directory.GetFiles(dir, "config-hong-*.json"));
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("today", "28-12-2026", "28/12/2026")]
    [InlineData("yesterday", "27-12-2026", "27/12/2026")]
    [InlineData("last7", "22-12-2026_28-12-2026", "22/12/2026 - 28/12/2026")]
    [InlineData("this_month", "01-12-2026_28-12-2026", "01/12/2026 - 28/12/2026")]
    [InlineData("last_month", "01-11-2026_30-11-2026", "01/11/2026 - 30/11/2026")]
    public void Ranges(string preset, string file, string text)
    {
        var range = DateRange.Of(preset, Day);
        Assert.Equal((file, text), (range.FileText, range.Text));
    }

    [Fact]
    public void Password_roundtrip()
    {
        var token = Secret.Encrypt("matkhau123");
        Assert.DoesNotContain("matkhau123", token);
        Assert.Equal("matkhau123", Secret.Decrypt(token, "Gmail"));
        Assert.Throws<SendException>(() => Secret.Decrypt("AAAA", "Gmail"));
    }
}
