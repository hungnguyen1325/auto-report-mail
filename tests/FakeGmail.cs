using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AutoReportMail.Tests;

/// <summary>Máy chủ SMTP giả, có thể giả lập sai mật khẩu và đứt mạng.</summary>
public sealed class FakeGmail : IDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    public readonly ConcurrentQueue<(List<string> Recipients, string Data)> Mails = new();
    public volatile string Mode = "ok";
    public HashSet<string> Refuse = [];
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public FakeGmail()
    {
        _listener.Start();
        _ = Task.Run(async () =>
        {
            try { while (true) { var c = await _listener.AcceptTcpClientAsync(); _ = Task.Run(() => Handle(c)); } }
            catch (Exception) { }
        });
    }

    void Handle(TcpClient client)
    {
        using var _ = client;
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.Latin1);
        void Say(string text) => stream.Write(Encoding.ASCII.GetBytes(text + "\r\n"));
        Say("220 fake");
        var recipients = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            var verb = line.ToUpperInvariant();
            if (verb.StartsWith("EHLO")) { Say("250-fake"); Say("250 AUTH PLAIN"); }
            else if (verb.StartsWith("AUTH")) Say(Mode == "auth" ? "535 bad" : "235 ok");
            else if (verb.StartsWith("RCPT"))
            {
                var address = line[(line.IndexOf('<') + 1)..line.IndexOf('>')];
                if (Refuse.Contains(address)) { Say("550 no"); continue; }
                recipients.Add(address);
                Say("250 ok");
            }
            else if (verb == "DATA")
            {
                if (Mode == "drop_before") return;
                Say("354 go");
                var data = new StringBuilder();
                while (reader.ReadLine() is { } d && d != ".") data.Append(d.StartsWith('.') ? d[1..] : d).Append("\r\n");
                Mails.Enqueue((recipients, data.ToString()));
                if (Mode == "drop_after") return;
                Say("250 ok");
            }
            else Say("250 ok");
        }
    }

    public void Dispose() => _listener.Stop();
}
