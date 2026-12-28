using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace AutoReportMail.Core;

/// <summary>
/// Chạy stored procedure trên SQL Server, chỉ để đọc. Hai lớp bảo vệ: từ chối procedure có ghi vào bảng thật,
/// và luôn ROLLBACK sau khi chạy (cho SQL động mà lớp đầu không nhìn thấy).
/// </summary>
public static partial class SqlSource
{
    const int QueryTimeout = 600;

    [GeneratedRegex(@"\[(?:[^\]]|\]\])+\]|\w+")]
    private static partial Regex NamePart();

    [GeneratedRegex(@"^(?:\[(?:[^\]]|\]\])+\]|\w+)(?:\.(?:\[(?:[^\]]|\]\])+\]|\w+)){0,2}\z")]
    private static partial Regex FullName();

    [GeneratedRegex(@"^(@\w+)\s*=\s*(.*)$")]
    private static partial Regex ParamLine();

    /// <summary>"dbo.sp_X" -> [dbo], [sp_X]. Chặn mọi thứ không phải tên procedure.</summary>
    public static string[] QuoteName(string name)
    {
        name = name.Trim();
        if (!FullName().IsMatch(name))
            throw new SendException("Tên procedure không hợp lệ. Ví dụ đúng: dbo.sp_BaoCaoNgay", 60);
        return NamePart().Matches(name).Select(m => m.Value[0] == '[' ? m.Value : $"[{m.Value}]").ToArray();
    }

    /// <summary>Mỗi dòng một tham số "@Ten = giá trị". Bỏ trống = dùng mặc định của procedure; NULL; '' = chuỗi rỗng.</summary>
    public static List<(string Name, string? Value)> ParseParams(string text, DateRange range)
    {
        var result = new List<(string, string?)>();
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var match = ParamLine().Match(line);
            if (!match.Success) throw new SendException($"Tham số không đúng dạng @Ten = giá trị: {line}", 60);
            var (name, value) = (match.Groups[1].Value, Inputs.Fill(match.Groups[2].Value.Trim(), "", range));
            if (value == "") continue;
            if (value.Equals("NULL", StringComparison.OrdinalIgnoreCase)) result.Add((name, null));
            else if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'') result.Add((name, value[1..^1]));
            else result.Add((name, value));
        }
        return result;
    }

    // Lớp phụ cho procedure dùng SQL động: tên nói rõ là để ghi hoặc xóa.
    [GeneratedRegex(@"(^|_)(del|drop|insert|update|post|set|calc|chuyen|gen)", RegexOptions.IgnoreCase)]
    private static partial Regex WriterName();

    public static bool LooksLikeWriter(string name) => WriterName().IsMatch(name);

    static SendException NotReadOnly(string procedure, string reason) =>
        new($"App chỉ cho xem dữ liệu nên không chạy {procedure}: {reason}.", 60);

    /// <summary>Từ chối nếu procedure, hoặc procedure nó gọi, có thêm/sửa/xóa trong bảng thật. Không kiểm tra được thì cũng từ chối.</summary>
    static void EnsureReadOnly(SqlConnection connection, string procedure)
    {
        var parts = QuoteName(procedure);
        var prefix = parts.Length == 3 ? parts[0] + "." : "";
        var schema = parts.Length == 1 ? "[dbo]" : parts[^2];
        var queue = new Queue<string>([$"{schema}.{parts[^1]}"]);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (queue.TryDequeue(out var name))
        {
            if (!seen.Add(name)) continue;
            if (LooksLikeWriter(NamePart().Matches(name)[^1].Value.Trim('[', ']')))
                throw NotReadOnly(name, "tên cho thấy procedure này dùng để ghi hoặc xóa");
            if (Query(connection, "SELECT OBJECT_ID(@p0)", prefix + name)[0][0] == null)
                throw new SendException($"Không tìm thấy procedure {prefix}{name}, hoặc tài khoản SQL không có quyền xem.", 60);
            List<object?[]> uses;
            try
            {
                uses = Query(connection,
                    "SELECT DISTINCT ISNULL(r.referenced_schema_name, 'dbo'), r.referenced_entity_name, r.is_updated, " +
                    $"CASE WHEN p.object_id IS NULL THEN 0 ELSE 1 END FROM {prefix}sys.dm_sql_referenced_entities(@p0, 'OBJECT') r " +
                    $"LEFT JOIN {prefix}sys.procedures p ON p.object_id = r.referenced_id WHERE r.referenced_minor_id = 0", name);
            }
            catch (SqlException e)
            {
                throw new SendException($"Không kiểm tra được {name} có chỉ đọc dữ liệu hay không nên app không chạy: {e.Message}", 60, inner: e);
            }
            foreach (var use in uses)
            {
                if (use[2] is true) throw NotReadOnly(name, $"procedure này có sửa bảng {use[1]}");
                if (use[3] is 1) queue.Enqueue($"[{$"{use[0]}".Replace("]", "]]")}].[{$"{use[1]}".Replace("]", "]]")}]");
            }
        }
    }

    public static string BuildStatement(string procedure, List<(string Name, string? Value)> parameters) =>
        $"EXEC {string.Join('.', QuoteName(procedure))} " +
        string.Join(", ", parameters.Select((p, i) => $"{p.Name} = " + (p.Value == null ? "NULL" : $"@p{i}")));

    public static string ConnectionString(SqlConfig sql)
    {
        if (sql.Server == "" || sql.Database == "") throw new SendException("Chưa cài đặt kết nối SQL.", 60);
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = sql.Server,
            InitialCatalog = sql.Database,
            ConnectTimeout = 15,
            Pooling = false,
            // SQL Server nội bộ hầu hết dùng chứng chỉ tự ký: vẫn mã hóa nhưng không xác thực chứng chỉ.
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = true,
            ApplicationName = "AutoReportMail",
        };
        if (sql.Auth == "windows") builder.IntegratedSecurity = true;
        else
        {
            builder.UserID = sql.User;
            builder.Password = Secret.Decrypt(sql.Password, "SQL");
        }
        return builder.ConnectionString;
    }

    static T Session<T>(SqlConfig sql, Func<SqlConnection, T> work)
    {
        SqlConnection connection;
        try { connection = new SqlConnection(ConnectionString(sql)); }
        catch (ArgumentException e) { throw new SendException($"Cài đặt SQL không hợp lệ: {e.Message}", 60, inner: e); }
        using (connection)
        {
            try { connection.Open(); }
            catch (SqlException e) when (e.Number is 18456 or 18452 or 4060)
            {
                throw new SendException($"SQL từ chối đăng nhập: {e.Message}", 60, inner: e);
            }
            catch (Exception e) when (e is SqlException or InvalidOperationException)
            {
                throw new SendException($"Không kết nối được SQL Server: {e.Message}", inner: e);
            }
            try
            {
                // Giao dịch ngầm: mọi lệnh ghi, kể cả sau khi procedure tự COMMIT/ROLLBACK, đều nằm trong giao dịch.
                Execute(connection, "SET IMPLICIT_TRANSACTIONS ON");
                return work(connection);
            }
            catch (SqlException e)
            {
                throw new SendException($"Lỗi khi chạy SQL: {e.Message}", 15, inner: e);
            }
            finally
            {
                try { Execute(connection, "IF @@TRANCOUNT > 0 ROLLBACK"); }
                catch (Exception e) when (e is SqlException or InvalidOperationException) { } // đứt mạng: máy chủ tự hoàn tác
            }
        }
    }

    static void Execute(SqlConnection connection, string text)
    {
        using var command = new SqlCommand(text, connection);
        command.ExecuteNonQuery();
    }

    static List<object?[]> Query(SqlConnection connection, string text, params string[] args)
    {
        using var command = new SqlCommand(text, connection);
        for (var i = 0; i < args.Length; i++) command.Parameters.AddWithValue($"@p{i}", args[i]);
        using var reader = command.ExecuteReader();
        return ReadRows(reader);
    }

    static List<object?[]> ReadRows(SqlDataReader reader)
    {
        var rows = new List<object?[]>();
        while (reader.Read())
        {
            var row = new object?[reader.FieldCount];
            for (var i = 0; i < row.Length; i++)
            {
                if (reader.IsDBNull(i)) continue;
                try { row[i] = reader.GetValue(i); }
                catch (OverflowException) { row[i] = reader.GetSqlDecimal(i).ToDouble(); }
            }
            rows.Add(row);
        }
        return rows;
    }

    public static void Check(SqlConfig sql) => Session(sql, c => Query(c, "SELECT 1"));

    /// <summary>Trả về mọi bảng kết quả của procedure.</summary>
    public static List<Table> Run(SqlConfig sql, Report report, DateRange range)
    {
        var parameters = ParseParams(report.Params, range);
        var statement = BuildStatement(report.Procedure, parameters);
        var tables = Session(sql, connection =>
        {
            EnsureReadOnly(connection, report.Procedure);
            using var command = new SqlCommand("SET NOCOUNT ON; " + statement, connection) { CommandTimeout = QueryTimeout };
            for (var i = 0; i < parameters.Count; i++)
                if (parameters[i].Value is { } value)
                    command.Parameters.Add($"@p{i}", SqlDbType.NVarChar, value.Length > 4000 ? -1 : 4000).Value = value;
            var result = new List<Table>();
            using var reader = command.ExecuteReader();
            do
            {
                if (reader.FieldCount == 0) continue;
                var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
                result.Add(Columns.Localize(new Table(columns, ReadRows(reader))));
            } while (reader.NextResult());
            return result;
        });
        return tables.Count > 0 ? tables
            : throw new SendException("Procedure chạy xong nhưng không trả về bảng dữ liệu nào.", 30);
    }

    public static ExportResult Export(AppConfig config, Report report, DateRange range) =>
        ExcelWriter.Export(report, range, Run(config.Sql, report, range));
}
