# Auto Report Mail

App Windows tự động gửi báo cáo bán hàng, trả hàng và sổ quỹ qua Gmail. Số liệu lấy từ stored procedure trên SQL Server, xuất ra Excel và gửi trong một email kèm 3 file.

## Tính năng

- Tự động gửi báo cáo trong ngày, theo nhiều khung giờ và các ngày trong tuần.
- Xem báo cáo theo khoảng thời gian bất kỳ, mở bằng Excel hoặc gửi ngay.
- Chạy ngầm dưới khay hệ thống, có thể khởi động cùng Windows.
- Tự thử lại khi mất mạng, gửi bù lượt gần nhất nếu máy tắt lúc đến giờ, không gửi trùng.
- Chỉ đọc SQL: từ chối procedure có ghi dữ liệu và luôn ROLLBACK sau khi chạy.

## Cài đặt và sử dụng

Cần Windows 64-bit. Bản đóng gói đã kèm .NET, máy sử dụng không phải cài thêm.

1. Đóng gói app (xem phần dưới), hoặc chép thư mục `dist` có sẵn sang máy cần dùng. Không đặt trong `Program Files` vì app cần ghi vào thư mục của nó.
2. Mở `AutoReportMail.exe`, vào **Cài đặt**:
   - **Kết nối SQL:** máy chủ, database, tài khoản. Nên dùng tài khoản chỉ có quyền xem.
   - **Email gửi:** địa chỉ Gmail và [mật khẩu ứng dụng](https://myaccount.google.com/apppasswords) (cần bật Xác minh 2 bước).
   - Bật **Khởi động cùng Windows**.
3. Vào **Email**, nhập người nhận, giờ gửi, ngày gửi rồi bấm **Lưu**.
4. Vào **Báo cáo**, bấm **Xem báo cáo** rồi **Gửi thử cho tôi** để kiểm tra.

Đến giờ gửi, máy phải bật, có mạng và app đang chạy. Đóng cửa sổ chỉ ẩn app; muốn tắt hẳn, bấm chuột phải vào biểu tượng cạnh đồng hồ và chọn **Thoát**.

## Dữ liệu của app

Nằm trong thư mục `data` cạnh file `.exe`, không được đưa lên Git:

| File | Nội dung |
|---|---|
| `config.json` | Kết nối SQL, Gmail, người nhận, lịch gửi |
| `last-send.json` | Lượt gửi tự động cuối cùng, để không gửi trùng |

Mật khẩu được mã hóa theo tài khoản Windows (DPAPI), nên khi chuyển sang máy khác phải nhập lại.

## Phát triển

Cần [.NET 11 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet test tests     # chạy kiểm thử
.\build.ps1           # đóng gói vào thư mục dist (thoát app trước)
```

Nếu PowerShell chặn script, chạy `powershell -ExecutionPolicy Bypass -File build.ps1`.

| Đường dẫn | Nội dung |
|---|---|
| `src/Core` | Đọc SQL, tạo Excel, gửi mail, hẹn giờ, cấu hình |
| `src/Pages` | Các trang giao diện (WPF) |
| `tests` | Kiểm thử, dùng máy chủ mail giả nên không gửi mail thật |

Thường cần sửa:

- **Procedure và tham số của từng báo cáo:** `Report.Defaults()` trong `src/Core/Models.cs`. Giá trị trong `config.json` được ưu tiên nếu đã có.
- **Tên cột và cột bị ẩn:** `src/Core/Columns.cs`.
- **Mẫu Excel:** `src/Core/ExcelWriter.cs`.

Đặt biến môi trường `AUTOREPORT_DATA` để app dùng thư mục dữ liệu khác khi thử nghiệm.
