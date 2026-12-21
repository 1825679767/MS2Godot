using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// Server extension WebLogin (docs/server-extensions.md): a login server that offers it sends an https address, the client posts
/// the id and password there and sends the ticket it gets in the ticket form. The password never goes into a game packet, and an
/// https failure is a refused login, never a password login. The https server is on loopback with a certificate of a CA made in
/// the test; only the test's own HttpClient trusts that CA (a custom root in its chain policy, default checks otherwise).
/// </summary>
[NonParallelizable]
public class WebLoginTests {
    const string User = "userKR", Password = "pw-web-secret", Ticket = "m2t.test-ticket";
    static readonly string OkAnswer = $"{{\"version\":1,\"status\":\"ok\",\"ticket\":\"{Ticket}\",\"account\":7}}";

    static X509Certificate2 ca, serverCert;

    [OneTimeSetUp] public void MakeCertificates() {
        using var caKey = RSA.Create(2048);
        var caRequest = new CertificateRequest("CN=web login test CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        ca = caRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));

        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        byte[] serial = RandomNumberGenerator.GetBytes(8);
        using var issued = request.Create(ca, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(12), serial);
        // SslStream on Linux wants the key in an exportable form
        serverCert = new X509Certificate2(issued.CopyWithPrivateKey(key).Export(X509ContentType.Pkcs12));
    }

    [OneTimeTearDown] public void Dispose() { ca?.Dispose(); serverCert?.Dispose(); }

    /// <summary>
    /// The test's HttpClient: the web login's client (no redirects, the answer size limit) with the system's validation and the
    /// test CA as its only trusted root.
    /// </summary>
    static HttpClient TrustingClient() {
        var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        policy.CustomTrustStore.Add(ca);
        return WebLogin.NewClient(new SocketsHttpHandler { SslOptions = new SslClientAuthenticationOptions { CertificateChainPolicy = policy } });
    }

    /// <summary>
    /// A one-request https server: keeps the posted body and answers with <paramref name="status"/>, <paramref name="headers"/>
    /// (each line ending in CRLF) and <paramref name="json"/>.
    /// </summary>
    sealed class TicketServer : IDisposable {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        public readonly Task<string> Body;
        public string Url => $"https://127.0.0.1:{((IPEndPoint) listener.LocalEndpoint).Port}/login/ticket";

        public TicketServer(int status, string json, string headers = "") {
            listener.Start();
            Body = Serve(status, json, headers);
        }

        async Task<string> Serve(int status, string json, string headers) {
            using var client = await listener.AcceptTcpClientAsync();
            using var ssl = new SslStream(client.GetStream());
            try { await ssl.AuthenticateAsServerAsync(serverCert); }
            catch (Exception) { return null; }   // the client did not trust the certificate
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n")) {
                if (await ssl.ReadAsync(one) == 0) return null;
                head.Append((char) one[0]);
            }
            int length = 0;
            foreach (var line in head.ToString().Split("\r\n"))
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line[15..].Trim());
            var body = new byte[length];
            await ssl.ReadExactlyAsync(body);
            byte[] answer = Encoding.UTF8.GetBytes(json);
            string reason = status == 200 ? "OK" : "Error";
            await ssl.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\n{headers}Content-Type: application/json\r\nContent-Length: {answer.Length}\r\nConnection: close\r\n\r\n"));
            await ssl.WriteAsync(answer);
            await ssl.FlushAsync();
            return Encoding.UTF8.GetString(body);
        }

        public void Dispose() => listener.Stop();
    }

    static async Task<(ushort op, byte[] body)> ReadFrame(NetworkStream s, FakeServer srv) {
        var head = new byte[6]; await s.ReadExactlyAsync(head);
        var frame = new byte[6 + BitConverter.ToInt32(head, 2)]; head.CopyTo(frame, 0);
        await s.ReadExactlyAsync(frame.AsMemory(6));
        return srv.Read(frame);
    }

    static byte[] OfferFrame(FakeServer srv, string url) =>
        srv.Frame(Inbound.Extension, w => { w.WriteByte((byte) ExtensionCommand.WebLogin); w.WriteUnicodeString(url); });

    static byte[] LoginOkFrame(FakeServer srv) => srv.Frame(Inbound.LoginResult, w => {
        w.WriteByte(0); w.WriteInt(0); w.WriteUnicodeString(""); w.WriteLong(42); w.WriteLong(0); w.WriteInt(0); w.WriteByte(0); w.WriteByte(0);
    });

    /// <summary>
    /// The server list login against a fake login server: hello (offering <paramref name="offer"/>), ResponseVersion, the web login
    /// address when <paramref name="url"/> is set, RequestLogin. Returns the ResponseLogin body, or null when the client sent none
    /// and ended the login itself, and the client's answer.
    /// </summary>
    static async Task<(byte[] login, ServerListAnswer answer, Exception failure)> ServerList(ExtensionSet? offer, string url, HttpClient http) {
        var srv = new FakeServer(1, 2, offer: offer);
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        try {
            var accept = l.AcceptTcpClientAsync();
            using var t = new TcpTransport();
            var listing = new LoginClient(t) { WebLoginHttp = http }.ServerListAsync("127.0.0.1", ((IPEndPoint) l.LocalEndpoint).Port, User, Password);
            using var client = await accept;
            var s = client.GetStream();
            await s.WriteAsync(srv.HelloFrame);
            await ReadFrame(s, srv);
            if (url != null) await s.WriteAsync(OfferFrame(srv, url));
            await s.WriteAsync(srv.Frame(Inbound.RequestLogin));
            var read = ReadFrame(s, srv);
            var done = await Task.WhenAny(read, listing.ContinueWith(_ => { }));
            if (done != read) {
                try { return (null, await listing, null); }
                catch (Exception e) { return (null, null, e); }
            }
            var (op, body) = await read;
            Assert.That(op, Is.EqualTo((ushort) Outbound.ResponseLogin));
            await s.WriteAsync(LoginOkFrame(srv));
            await s.WriteAsync(srv.Frame(Inbound.ServerList, w => { w.WriteString("live"); w.WriteByte(0); }));
            return (body, await listing.WaitAsync(TimeSpan.FromSeconds(10)), null);
        } finally { l.Stop(); }
    }

    static bool CarriesPassword(byte[] body) {
        byte[] wide = Encoding.Unicode.GetBytes(Password), narrow = Encoding.ASCII.GetBytes(Password);
        return body.AsSpan().IndexOf(wide) >= 0 || body.AsSpan().IndexOf(narrow) >= 0;
    }

    static readonly ExtensionSet Offered = ExtensionSet.Of(ServerExtension.WebLogin);

    [Test] public void TheBitAndTheCommandAreThoseOfTheDocs() {
        Assert.That((int) ServerExtension.WebLogin, Is.EqualTo(8));
        Assert.That((byte) ExtensionCommand.WebLogin, Is.EqualTo(2));
        Assert.That(ExtensionSet.Implemented.Has(ServerExtension.WebLogin), Is.True, "this client asks for it");
    }

    [Test] public async Task AnOfferGetsATicketOverHttpsAndSendsTheTicketForm() {
        using var http = TrustingClient();
        using var web = new TicketServer(200, OkAnswer);
        var (login, answer, failure) = await ServerList(Offered, web.Url, http);
        Assert.That(failure, Is.Null);
        Assert.That(login, Is.Not.Null, "a ResponseLogin went out");
        var form = ResponseLoginB.Read(new ByteReader(login));
        Assert.That((form.Type, form.User, form.Password, form.LoginType), Is.EqualTo(((byte) 1, Ticket, "", (short) 0)));
        Assert.That(CarriesPassword(login), Is.False, "the password is not in the game packet");
        using var posted = JsonDocument.Parse(await web.Body.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.That(posted.RootElement.GetProperty("id").GetString(), Is.EqualTo(User));
        Assert.That(posted.RootElement.GetProperty("password").GetString(), Is.EqualTo(Password));
        Assert.That(posted.RootElement.GetProperty("version").GetInt32(), Is.EqualTo(WebLogin.Version), "the answer version it reads");
        Assert.That(answer.Refusal, Is.Null);
        Assert.That(answer.List, Is.Not.Null);
    }

    [Test] public async Task NoOfferSendsThePasswordFormByteForByteAsBefore() {
        var (login, answer, failure) = await ServerList(null, null, null);
        Assert.That(failure, Is.Null);
        var w = new ByteWriter();
        new ResponseLogin(1, User, Password, 0, new byte[16], 0, 0, "en").Write(w);
        Assert.That(login, Is.EqualTo(w.Buffer.AsSpan(0, w.Length).ToArray()));
        Assert.That(answer.List, Is.Not.Null);
    }

    [Test] public async Task AnAddressWithoutTheAgreedBitIsNotTaken() {
        // a stock server's stray 0x7E00 (no offer, so no agreement): the password form, as a stock server expects
        var (login, _, failure) = await ServerList(null, "https://127.0.0.1:1/login/ticket", null);
        Assert.That(failure, Is.Null);
        Assert.That(ResponseLogin.Read(new ByteReader(login)).Password, Is.EqualTo(Password));
    }

    [Test] public async Task AnUntrustedCertificateIsARefusalAndNoLoginPacket() {
        // the process's client: the system's trust, which does not hold the test CA
        using var web = new TicketServer(200, OkAnswer);
        var (login, answer, failure) = await ServerList(Offered, web.Url, null);
        Assert.That(failure, Is.Null);
        Assert.That(login, Is.Null, "no ResponseLogin, so no password");
        Assert.That(answer.Refusal.State, Is.EqualTo(WebLogin.TicketRefused));
        Assert.That(await web.Body.WaitAsync(TimeSpan.FromSeconds(10)), Is.Null, "the post never went out");
    }

    [Test] public async Task AWrongPasswordIsTheLoginServersRefusal() {
        using var http = TrustingClient();
        using var web = new TicketServer(200, "{\"version\":1,\"status\":\"refused\",\"code\":3,\"message\":\"Incorrect Password.\"}");
        var (login, answer, _) = await ServerList(Offered, web.Url, http);
        Assert.That(login, Is.Null);
        Assert.That((answer.Refusal.State, answer.Refusal.Message), Is.EqualTo(((byte) 3, "Incorrect Password.")));
    }

    // The answer is versioned with a status: a later server's status this client does not know (a two-factor code), an
    // answer without a version (an endpoint of another shape) or an ok without a ticket is a refusal, never a password login.
    [TestCase("{\"version\":2,\"status\":\"code-needed\",\"challenge\":\"c\"}")]
    [TestCase("{\"code\":0,\"ticket\":\"m2t.x\",\"account\":7}")]
    [TestCase("{\"version\":1,\"status\":\"ok\",\"account\":7}")]
    public async Task AnAnswerThisClientDoesNotReadIsARefusal(string json) {
        using var http = TrustingClient();
        using var web = new TicketServer(200, json);
        var (login, answer, _) = await ServerList(Offered, web.Url, http);
        Assert.That(login, Is.Null, "no ResponseLogin, so no password");
        Assert.That((answer.Refusal.State, answer.Refusal.Const1), Is.EqualTo((WebLogin.TicketRefused, 200)));
    }

    // Fields a later version adds (game server TLS) do not change an ok answer.
    [Test] public async Task ALaterOkAnswersExtraFieldsAreIgnored() {
        using var http = TrustingClient();
        using var web = new TicketServer(200,
            $"{{\"version\":3,\"status\":\"ok\",\"ticket\":\"{Ticket}\",\"account\":7,\"game\":{{\"tls\":true,\"fingerprints\":[\"ab\"]}}}}");
        var (login, answer, _) = await ServerList(Offered, web.Url, http);
        Assert.That(answer.Refusal, Is.Null);
        Assert.That(ResponseLoginB.Read(new ByteReader(login)).User, Is.EqualTo(Ticket));
    }

    [TestCase(429)]
    [TestCase(503)]
    public async Task AnHttpErrorIsARefusalWithTheStatus(int status) {
        using var http = TrustingClient();
        using var web = new TicketServer(status, "{}");
        var (login, answer, _) = await ServerList(Offered, web.Url, http);
        Assert.That(login, Is.Null);
        Assert.That((answer.Refusal.State, answer.Refusal.Const1), Is.EqualTo((WebLogin.TicketRefused, status)));
    }

    // A redirect would post the password again, to an address the login server did not send: it is a refusal with its status.
    [TestCase(307)]
    [TestCase(308)]
    public async Task ARedirectIsARefusalAndIsNotFollowed(int status) {
        using var http = TrustingClient();
        using var elsewhere = new TicketServer(200, OkAnswer);
        using var web = new TicketServer(status, "{}", $"Location: {elsewhere.Url}\r\n");
        var (login, answer, _) = await ServerList(Offered, web.Url, http);
        Assert.That(login, Is.Null, "no ResponseLogin, so no password");
        Assert.That((answer.Refusal.State, answer.Refusal.Const1), Is.EqualTo((WebLogin.TicketRefused, status)));
        await Task.Delay(200);
        Assert.That(elsewhere.Body.IsCompleted, Is.False, "nothing was posted to the redirect's address");
    }

    // An answer longer than the client reads is a refusal (an endpoint that streams without end cannot fill the memory).
    [Test] public async Task ATooLongAnswerIsARefusal() {
        using var http = TrustingClient();
        string padded = $"{{\"version\":1,\"status\":\"ok\",\"ticket\":\"{Ticket}\",\"account\":7,\"pad\":\"{new string('x', WebLogin.MaxAnswerBytes)}\"}}";
        using var web = new TicketServer(200, padded);
        var (login, answer, _) = await ServerList(Offered, web.Url, http);
        Assert.That(login, Is.Null, "no ResponseLogin, so no password");
        Assert.That(answer.Refusal.State, Is.EqualTo(WebLogin.TicketRefused));
    }

    [Test] public async Task APlainHttpAddressIsRefusedWithoutAPost() {
        var (login, answer, _) = await ServerList(Offered, "http://127.0.0.1:1/login/ticket", null);
        Assert.That(login, Is.Null);
        Assert.That(answer.Refusal.State, Is.EqualTo(WebLogin.TicketRefused));
    }

    [Test] public async Task AnOfferWithoutAnAddressIsRefused() {
        var (login, answer, _) = await ServerList(Offered, null, null);
        Assert.That(login, Is.Null);
        Assert.That(answer.Refusal.State, Is.EqualTo(WebLogin.TicketRefused));
    }

    [Test] public async Task ARefusedConnectionIsTheConnectError() {
        var closed = new TcpListener(IPAddress.Loopback, 0); closed.Start();
        int port = ((IPEndPoint) closed.LocalEndpoint).Port; closed.Stop();
        var (login, _, failure) = await ServerList(Offered, $"https://127.0.0.1:{port}/login/ticket", null);
        Assert.That(login, Is.Null);
        Assert.That(failure, Is.InstanceOf<SocketException>(), "the login's connect error box, as a refused login connect");
    }
}
