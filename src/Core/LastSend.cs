using System.Text.Json;

namespace AutoReportMail.Core;

/// <param name="Slot">Lượt gửi theo lịch, "yyyy-MM-dd HH:mm".</param>
/// <param name="Status">sending, done, error, uncertain (có thể mail đã đi).</param>
public record SendMark(string Slot, string Status, string At, string Error);

/// <summary>
/// Dấu của đúng một lượt gửi tự động cuối cùng (last-send.json), lượt sau ghi đè lượt trước.
/// Cần có để mở lại app không gửi trùng mail. Gửi tay không để lại dấu.
/// </summary>
public class LastSend
{
    readonly string _path;

    public SendMark? Mark { get; private set; }

    /// <summary>Lần trước app bị tắt giữa lúc gửi: không rõ mail đã đi chưa nên không tự gửi lại.</summary>
    public bool Interrupted { get; }

    public LastSend(string folder)
    {
        _path = Path.Combine(folder, "last-send.json");
        if (!File.Exists(_path)) return;
        try { Mark = JsonSerializer.Deserialize<SendMark>(File.ReadAllText(_path)); }
        catch (JsonException) { }
        if (Mark is not { Status: "sending" } mark) return;
        Interrupted = true;
        Set(mark.Slot, "uncertain", "App bị tắt khi đang gửi. Hãy kiểm tra mục Đã gửi của Gmail.");
    }

    public bool Handled(string slot) => Mark is { } mark && mark.Slot == slot && mark.Status != "error";

    public void Set(string slot, string status, string error = "")
    {
        var mark = new SendMark(slot, status, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}", error);
        AtomicFile.Write(_path, JsonSerializer.Serialize(mark));
        Mark = mark;
    }
}
