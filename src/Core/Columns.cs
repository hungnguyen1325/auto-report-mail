namespace AutoReportMail.Core;

/// <summary>Tên cột tiếng Việt và các cột kỹ thuật được ẩn. Áp dụng cho cả bảng xem lẫn file Excel.</summary>
public static class Columns
{
    const string DocumentNumber = "Số chứng từ";

    static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ngay_ct"] = "Ngày chứng từ", ["So_ct"] = DocumentNumber, ["Ngay_gio"] = "Ngày giờ",
        ["Ma_doitac"] = "Mã khách hàng", ["DoitacName"] = "Khách hàng", ["BpkdName"] = "Nhân viên",
        ["Tong_tien"] = "Tiền trước thuế", ["Tien_ck"] = "Chiết khấu", ["Thanh_toan"] = "Thanh toán",
        ["Tien_mat"] = "Tiền mặt", ["Tien_chuyen_khoan"] = "Chuyển khoản", ["Tien_khach_no"] = "Khách nợ",
        // Sổ quỹ: đối tượng gồm cả khách hàng và nhà cung cấp
        ["Ma_khach"] = "Mã đối tượng", ["Ten_khach"] = "Đối tượng", ["Dien_giai"] = "Diễn giải",
        ["Ten_nvquay"] = "Nhân viên quầy", ["Ten_nvquy"] = "Nhân viên quỹ",
        ["ps_no"] = "Phát sinh nợ", ["ps_co"] = "Phát sinh có",
    };

    /// <summary>Khóa nội bộ, cột sắp xếp và các mã đã có cột tên hoặc số chứng từ đi kèm.</summary>
    static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "Stt_rec", "SortOrder", "datetime2", "Ma_bpkd", "Ma_ct", "Ma_kho", "Nv_Quay", "Nv_Quy",
    };

    /// <summary>Dòng chứng từ, phân biệt với dòng tổng và số dư. Bảng không có cột số chứng từ thì mọi dòng đều tính.</summary>
    public static bool IsDocument(Table table, object?[] row)
    {
        var column = Array.IndexOf(table.Columns, DocumentNumber);
        return column < 0 || !string.IsNullOrWhiteSpace(row[column]?.ToString());
    }

    public static int CountDocuments(Table table) => table.Rows.Count(row => IsDocument(table, row));

    /// <summary>Cột chưa có trong danh sách thì giữ nguyên tên, không bị mất.</summary>
    public static Table Localize(Table table)
    {
        var keep = Enumerable.Range(0, table.Columns.Length).Where(i => !Hidden.Contains(table.Columns[i])).ToArray();
        return new Table([.. keep.Select(i => Titles.GetValueOrDefault(table.Columns[i], table.Columns[i]))],
            [.. table.Rows.Select(row => keep.Select(i => row[i]).ToArray())]);
    }
}
