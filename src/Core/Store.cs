using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AutoReportMail.Core;

/// <summary>Mã hóa mật khẩu theo tài khoản Windows (DPAPI).</summary>
public static class Secret
{
    public static string Encrypt(string text) => text == "" ? "" : Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    public static string Decrypt(string token, string owner)
    {
        if (token == "") return "";
        try
        {
            return Encoding.UTF8.GetString(
                ProtectedData.Unprotect(Convert.FromBase64String(token), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            throw new SendException($"Không đọc được mật khẩu {owner} đã lưu, hãy nhập lại.", 60, inner: e);
        }
    }
}

/// <summary>Ghi ra file tạm rồi thay thế, mất điện giữa chừng cũng không hỏng file cũ.</summary>
public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create))
        {
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(true);
        }
        File.Move(temp, path, true);
    }
}

public class ConfigStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        IgnoreReadOnlyProperties = true,
        RespectNullableAnnotations = true,
    };

    readonly Lock _lock = new();
    readonly string _path;
    string _json;

    public string Warning { get; } = "";

    /// <summary>Thư mục "data" cạnh file .exe, để chép cả thư mục sang máy khác.
    /// Biến môi trường AUTOREPORT_DATA đổi sang thư mục khác khi kiểm thử.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("AUTOREPORT_DATA") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "data");

    public ConfigStore(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "config.json");
        _json = JsonSerializer.Serialize(new AppConfig(), Json);
        if (!File.Exists(_path)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_path), Json)
                         ?? throw new JsonException("Rỗng");
            loaded.Normalize();
            _json = JsonSerializer.Serialize(loaded, Json);
        }
        catch (JsonException)
        {
            var backup = Path.Combine(folder, $"config-hong-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(_path, backup, true);
            Warning = $"File cấu hình bị hỏng, đã cất tại {backup}. Hãy thiết lập lại.";
        }
    }

    /// <summary>Trả về bản sao, sửa thoải mái rồi gọi Save.</summary>
    public AppConfig Get()
    {
        lock (_lock) return JsonSerializer.Deserialize<AppConfig>(_json, Json)!;
    }

    public void Save(AppConfig config)
    {
        lock (_lock)
        {
            var json = JsonSerializer.Serialize(config, Json);
            AtomicFile.Write(_path, json);
            _json = json;
        }
    }
}
