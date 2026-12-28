using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace AutoReportMail.Core;

public static partial class ExcelWriter
{
    const int MaxRows = 1_048_500; // chừa chỗ cho tiêu đề
    const string Whole = "#,##0;-#,##0;\"-\""; // số 0 hiện dấu gạch cho dễ đọc
    const int MaxText = 32_767;

    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F\uFFFE\uFFFF]")]
    private static partial Regex IllegalChars();

    /// <summary>Tên file: "Báo cáo bán hàng_01-12-2026_28-12-2026.xlsx"</summary>
    public static ExportResult Export(Report report, DateRange range, List<Table> tables) =>
        new(FileName(report, range), ToExcel(report, range, tables), tables.Sum(Columns.CountDocuments));

    public static string FileName(Report report, DateRange range) => $"{report.Name}_{range.FileText}.xlsx";

    public static string ColumnName(Table table, int index) =>
        table.Columns[index] is { Length: > 0 } name ? name : $"Cột {index + 1}";

    const int HeaderRow = 4;
    const int MaxWidth = 50;
    static readonly XLColor Brand = XLColor.FromHtml("#1A7F4B"), Tint = XLColor.FromHtml("#E3F1E9"), Line = XLColor.FromHtml("#BFC8C3");

    public static byte[] ToExcel(Report report, DateRange range, List<Table> tables)
    {
        using var book = new XLWorkbook();
        for (var t = 0; t < tables.Count; t++)
        {
            if (tables[t].Rows.Count > MaxRows)
                throw new SendException($"Kết quả có {tables[t].Rows.Count:N0} dòng, vượt giới hạn của Excel.", 60);
            WriteSheet(book.AddWorksheet(tables.Count == 1 ? "Báo cáo" : $"Báo cáo {t + 1}"), report, range, tables[t]);
        }
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    static bool HasText(object?[] row, string text) =>
        row.Any(v => v is string s && s.Trim().Equals(text, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tiêu đề, kỳ báo cáo, bảng có STT; số dư đầu ở trên, dòng tổng và số dư cuối ở dưới.</summary>
    static void WriteSheet(IXLWorksheet sheet, Report report, DateRange range, Table table)
    {
        var documents = table.Rows.Where(r => Columns.IsDocument(table, r)).ToList();
        var summaries = table.Rows.Where(r => !Columns.IsDocument(table, r)).ToLookup(r => HasText(r, "DƯ ĐẦU"));
        var (opening, closing) = (summaries[true].ToList(), summaries[false].Select(r => FillTotals(r, documents)).ToList());
        var width = table.Columns.Length + 1;
        // Chỉ định dạng vùng có dữ liệu. Đặt sheet.Style thì ClosedXML ghi thêm độ rộng cho các cột N:XFD ở đầu danh sách,
        // Google Sheets lấy nhầm độ rộng đó cho mọi cột.
        sheet.Range(1, 1, HeaderRow + Math.Max(table.Rows.Count, 1), width).Style.Font.SetFontName("Arial").Font.SetFontSize(10);
        sheet.ShowGridLines = false;

        Heading(1, report.Name.ToUpper(Vietnam)).Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(Brand);
        Heading(2, range.From == range.To ? $"Ngày {range.Text}" : $"Từ ngày {range.Text.Replace(" - ", " đến ngày ")}").Font.SetItalic();
        sheet.Row(1).Height = 28;
        sheet.Row(2).Height = 18;
        sheet.Row(HeaderRow).Height = 28;

        sheet.Cell(HeaderRow, 1).Value = "STT";
        sheet.Column(1).Width = 6;
        List<object?[]> rows = [.. opening, .. documents, .. closing];
        var lines = Enumerable.Repeat(1, rows.Count).ToArray();
        for (var r = 0; r < documents.Count; r++) sheet.Cell(HeaderRow + 1 + opening.Count + r, 1).Value = r + 1;
        for (var c = 0; c < table.Columns.Length; c++)
        {
            var title = ColumnName(table, c);
            sheet.Cell(HeaderRow, c + 2).Value = Clean(title);
            var longest = title.Length + 6;
            for (var r = 0; r < rows.Count; r++)
            {
                var (value, format) = Convert(rows[r][c]);
                if (value.IsBlank) continue;
                var cell = sheet.Cell(HeaderRow + 1 + r, c + 2);
                cell.Value = value;
                if (format != null) cell.Style.NumberFormat.Format = format;
                if (value.IsDateTime) cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
                else cell.Style.Alignment.SetHorizontal(value.IsNumber ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left)
                    .Alignment.SetIndent(1);
                var length = Display(rows[r][c]).Length + 5;
                longest = Math.Max(longest, length);
                if (length <= MaxWidth) continue;
                // Chữ quá dài thì xuống dòng và tăng chiều cao, không để bị che.
                cell.Style.Alignment.SetWrapText();
                lines[r] = Math.Max(lines[r], (int)Math.Ceiling(length / (MaxWidth - 10.0)));
            }
            sheet.Column(c + 2).Width = Math.Clamp(longest, 10, MaxWidth);
        }

        var last = HeaderRow + Math.Max(rows.Count, 1);
        if (rows.Count == 0)
            sheet.Range(last, 1, last, width).Merge().SetValue("Không có dữ liệu").Style
                .Font.SetItalic().Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

        sheet.Rows(HeaderRow + 1, last).Height = 19;
        for (var r = 0; r < rows.Count; r++)
            if (lines[r] > 1) sheet.Row(HeaderRow + 1 + r).Height = Math.Min(6 + 13 * lines[r], 400);
        var whole = sheet.Range(HeaderRow, 1, last, width).Style;
        whole.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin)
            .Border.SetOutsideBorderColor(Line).Border.SetInsideBorderColor(Line)
            .Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        sheet.Range(HeaderRow + 1, 1, last, 1).Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        sheet.Range(HeaderRow, 1, HeaderRow, width).Style
            .Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Brand)
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetWrapText();
        Highlight(HeaderRow + 1, opening.Count);
        Highlight(HeaderRow + 1 + opening.Count + documents.Count, closing.Count);

        sheet.SheetView.FreezeRows(HeaderRow);

        var page = sheet.PageSetup;
        page.PaperSize = XLPaperSize.A4Paper;
        page.PageOrientation = XLPageOrientation.Landscape;
        page.FitToPages(1, 0);
        page.CenterHorizontally = true;
        page.Margins.SetLeft(0.4).SetRight(0.4).SetTop(0.5).SetBottom(0.8).SetFooter(0.3);
        page.SetRowsToRepeatAtTop(HeaderRow, HeaderRow);
        page.Footer.Right.AddText("Trang &P/&N");

        IXLStyle Heading(int row, string text)
        {
            var line = sheet.Range(row, 1, row, width).Merge();
            line.Value = text;
            return line.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        }

        void Highlight(int from, int count)
        {
            if (count > 0) sheet.Range(from, 1, from + count - 1, width).Style.Font.SetBold().Fill.SetBackgroundColor(Tint);
        }
    }

    /// <summary>Procedure để trống vài cột tiền ở dòng "Tổng" thì cộng từ các chứng từ.</summary>
    static object?[] FillTotals(object?[] row, List<object?[]> documents) => !HasText(row, "Tổng") ? row :
        [.. row.Select((value, c) => value ?? (documents.Any(d => d[c] is decimal) ? documents.Sum(d => d[c] as decimal? ?? 0) : null))];

    static string Clean(string text)
    {
        text = IllegalChars().Replace(text, "");
        return text.Length > MaxText ? text[..MaxText] : text;
    }

    static (XLCellValue Value, string? Format) Convert(object? value)
    {
        switch (value)
        {
            case null: return (Blank.Value, null);
            case string s: return (Clean(s), null);
            case bool b: return (b, null);
            case DateTimeOffset o: return Convert(o.DateTime);
            // Excel không có ngày trước 1900
            case DateTime { Year: < 1901 } d: return (Display(d), null);
            case DateTime d: return (d, d.TimeOfDay == TimeSpan.Zero ? "dd/mm/yyyy" : "dd/mm/yyyy hh:mm");
            case TimeSpan t: return (t, "hh:mm:ss");
            // Excel chỉ giữ được 15 chữ số
            case long n when n is >= 1_000_000_000_000_000 or <= -1_000_000_000_000_000:
                return (n.ToString(CultureInfo.InvariantCulture), null);
            case byte or short or int or long or decimal:
                var m = System.Convert.ToDecimal(value);
                return (m, m == decimal.Truncate(m) ? Whole : "#,##0.00");
            case float or double:
                var x = System.Convert.ToDouble(value);
                return (x, x == Math.Truncate(x) ? Whole : "#,##0.00");
            default: return (Clean(Display(value)), null);
        }
    }

    static readonly CultureInfo Vietnam = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Chữ hiển thị trong bảng xem trước.</summary>
    public static string Display(object? value) => value switch
    {
        null => "",
        DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
        DateTimeOffset o => Display(o.DateTime),
        byte[] bytes => "0x" + System.Convert.ToHexString(bytes),
        byte or short or int or long or decimal or float or double => ((IFormattable)value).ToString("#,##0.##", Vietnam),
        _ => value.ToString() ?? "",
    };
}
