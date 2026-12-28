using System.Globalization;
using System.Text.RegularExpressions;

namespace AutoReportMail.Core;

/// <summary>Mẫu tự điền, địa chỉ email và giới hạn dung lượng.</summary>
public static partial class Inputs
{
    /// <summary>Gmail giới hạn 25 MB sau khi mã hóa base64 (phình khoảng 37%).</summary>
    public const long MaxFileBytes = 18 * 1024 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9._%+'-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+$")]
    private static partial Regex EmailPattern();

    /// <summary>Tự điền vào tiêu đề, nội dung mail và tham số procedure.</summary>
    public static string Fill(string text, string reportName, DateRange range)
    {
        static string Sql(DateTime d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return text
            .Replace("{ten_bao_cao}", reportName)
            .Replace("{khoang_thoi_gian}", range.Text)
            .Replace("{tu_ngay}", Sql(range.From))
            .Replace("{den_ngay}", Sql(range.To));
    }

    /// <summary>Ngăn cách bằng phẩy, chấm phẩy, khoảng trắng hoặc xuống dòng.</summary>
    public static (List<string> Good, List<string> Bad) ParseEmails(string text)
    {
        var items = text.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToLookup(x => EmailPattern().IsMatch(x));
        return (items[true].ToList(), items[false].ToList());
    }

    /// <summary>Tổng dung lượng các file trong một mail.</summary>
    public static void CheckSize(long size)
    {
        if (size > MaxFileBytes)
            throw new SendException($"Các file báo cáo quá lớn ({size / 1048576.0:0.0} MB), Gmail chỉ nhận khoảng 18 MB.", 30);
    }
}
