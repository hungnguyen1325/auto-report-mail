using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.Utils;

namespace AutoReportMail.Core;

/// <summary>Gửi mail qua Gmail. Tham số connect cho phép kiểm thử với máy chủ giả.</summary>
public class Mailer(Action<SmtpClient>? connect = null)
{
    readonly Action<SmtpClient> _connect =
        connect ?? (c => c.Connect("smtp.gmail.com", 465, SecureSocketOptions.SslOnConnect));

    sealed class Request(MimeMessage message, MailboxAddress sender, IEnumerable<MailboxAddress> recipients)
        : SmtpSendRequest(message, sender, recipients)
    {
        public readonly List<string> Refused = [];

        // Một địa chỉ bị từ chối thì vẫn gửi cho những người còn lại.
        public override void OnRecipientNotAccepted(MailboxAddress mailbox, SmtpResponse response) =>
            Refused.Add(mailbox.Address);

        public override void OnNoRecipientsAccepted() =>
            throw new SendException("Gmail từ chối tất cả người nhận: " + string.Join(", ", Refused), 60);
    }

    sealed class Progress : ITransferProgress
    {
        public bool AllSent;
        public void Report(long bytes, long total) => AllSent |= bytes >= total;
        public void Report(long bytes) { }
    }

    SmtpClient Open(AppConfig config)
    {
        if (config.Gmail == "" || config.Password == "")
            throw new SendException("Chưa nhập Gmail và mật khẩu ứng dụng trong trang Cài đặt.", 60);
        var password = Secret.Decrypt(config.Password, "Gmail");
        var client = new SmtpClient { Timeout = 60_000, CheckCertificateRevocation = false };
        try
        {
            _connect(client);
            client.Authenticate(config.Gmail, password);
            return client;
        }
        catch (AuthenticationException e)
        {
            client.Dispose();
            throw new SendException("Gmail từ chối đăng nhập. Kiểm tra địa chỉ và mật khẩu ứng dụng 16 ký tự.", 60, inner: e);
        }
        catch (Exception e)
        {
            client.Dispose();
            throw new SendException($"Không kết nối được Gmail, kiểm tra mạng: {e.Message}", inner: e);
        }
    }

    public void CheckLogin(AppConfig config) => Open(config).Dispose();

    public static MimeMessage Build(AppConfig config, string name, DateRange range, IEnumerable<ExportResult> files, bool test,
        string time = "")
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(config.SenderName, config.Gmail));
        if (test) message.To.Add(new MailboxAddress("", config.Gmail));
        else message.To.AddRange(config.Mail.To.Select(x => new MailboxAddress("", x)));
        var subject = string.Join(' ', Inputs.Fill(config.Mail.Subject, name, range)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (time != "") subject += " - " + time; // nhiều khung giờ trong ngày: để người nhận phân biệt
        message.Subject = test ? "[GỬI THỬ] " + subject : subject;
        message.MessageId = MimeUtils.GenerateMessageId("autoreportmail.local");
        var body = new BodyBuilder { TextBody = Inputs.Fill(config.Mail.Body, char.ToLower(name[0]) + name[1..], range) };
        foreach (var file in files)
            body.Attachments.Add(file.FileName, file.Content, ContentType.Parse(MimeTypes.GetMimeType(file.FileName)));
        message.Body = body.ToMessageBody();
        return message;
    }

    /// <summary>Trả về các địa chỉ bị từ chối.</summary>
    public List<string> Send(AppConfig config, MimeMessage message, IReadOnlyCollection<string> recipients)
    {
        using var client = Open(config);
        var progress = new Progress();
        var request = new Request(message, new MailboxAddress("", config.Gmail),
            recipients.Select(x => new MailboxAddress("", x))) { TransferProgress = progress };
        try
        {
            client.Send(request);
            return request.Refused;
        }
        catch (SendException) { throw; }
        catch (SmtpCommandException e)
        {
            throw new SendException($"Gmail từ chối thư: {e.Message}", 60, inner: e);
        }
        catch (Exception e) when (progress.AllSent)
        {
            throw new SendException("Mất kết nối ngay sau khi gửi, không rõ mail đã đi chưa. " +
                                    "Hãy kiểm tra mục Đã gửi của Gmail.", uncertain: true, inner: e);
        }
        catch (Exception e)
        {
            throw new SendException($"Mất kết nối khi đang gửi: {e.Message}", inner: e);
        }
    }
}
