using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Net;

/// <summary>
/// Server extension WebLogin (docs/server-extensions.md): a login server that offers it sends an https address before
/// RequestLogin, and the client posts the id and password there instead of putting the password in ResponseLogin. The answer is
/// a one-use ticket, which goes to the login server in the ticket form (<see cref="ResponseLoginB"/>, the ticket in the id's
/// place). TLS is .NET's HttpClient with the system's certificate store and its default validation; nothing here changes either.
/// A failure is a refused login (an existing login notice), never a password login.
/// </summary>
public static class WebLogin {
    /// <summary>
    /// The refusal of a ticket that could not be had: LoginResult 16, the client's passport notice (s_login_err_check_passport,
    /// 0x218), with the HTTP status (0 for none) as its error number.
    /// </summary>
    public const byte TicketRefused = 16;

    /// <summary>
    /// The answer version this client reads, posted as <c>version</c>: the server answers in it or an earlier one. Version 1 has
    /// the statuses <c>ok</c> and <c>refused</c>; later versions (planned: a two-factor code, game server TLS) add statuses and
    /// fields, and a status this client does not know is a refusal.
    /// </summary>
    public const int Version = 1;

    /// <summary>How long the post may take.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>The largest answer read; a longer one is a refusal (an answer is a few hundred bytes).</summary>
    public const int MaxAnswerBytes = 64 * 1024;

    // One client for the process: HttpClient keeps its connections, and the handler's defaults are the system's trust and checks.
    static readonly HttpClient Shared = NewClient(new SocketsHttpHandler());

    /// <summary>
    /// The web login's HttpClient on <paramref name="handler"/>: no redirects (a redirect would post the password again to an
    /// address the login server did not send; it is a refusal with its status), answers up to <see cref="MaxAnswerBytes"/> and
    /// the <see cref="Timeout"/>. The handler's TLS settings are kept.
    /// </summary>
    public static HttpClient NewClient(SocketsHttpHandler handler) {
        handler.AllowAutoRedirect = false;
        return new HttpClient(handler) { Timeout = Timeout, MaxResponseContentBufferSize = MaxAnswerBytes };
    }

    /// <summary>A ticket (and the account it is for), or the refusal to show.</summary>
    public sealed record Answer(string Ticket, long AccountId, LoginResult Refusal) {
        public bool Ok => Ticket != null;
    }

    /// <summary>The address as an https URI; null for anything else (a server cannot send the password over plain HTTP).</summary>
    public static Uri HttpsUri(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;

    public static LoginResult Refusal(byte state, int error = 0, string message = "") =>
        new(state, error, message ?? "", 0, 0, 0, 0, 0, Array.Empty<byte>());

    /// <summary>
    /// Posts <c>{"version", "id", "password"}</c> to <paramref name="url"/> and reads the versioned answer:
    /// <c>{"version", "status": "ok", "ticket", "account"}</c>, or <c>{"version", "status": "refused", "code", "message"}</c> with
    /// the login server's own refusal (3 for a wrong password). An HTTP error, an answer without a version, a status this client
    /// does not know, an ok without a ticket, a redirect, an answer over <see cref="MaxAnswerBytes"/>, a TLS failure or a timeout is <see cref="TicketRefused"/>. A connection the network refused throws its SocketException, as a failed login
    /// connect does. <paramref name="http"/> null is the process's client.
    /// </summary>
    public static async Task<Answer> FetchAsync(string url, string user, string password, HttpClient http = null, CancellationToken ct = default) {
        var uri = HttpsUri(url);
        if (uri == null) return new Answer(null, 0, Refusal(TicketRefused));
        using var content = new ByteArrayContent(Body(user, password));
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        HttpResponseMessage response;
        try {
            response = await (http ?? Shared).PostAsync(uri, content, ct);
        } catch (HttpRequestException e) when (e.InnerException is SocketException socket) {
            ExceptionDispatchInfo.Throw(socket);
            throw;
        } catch (HttpRequestException) {
            return new Answer(null, 0, Refusal(TicketRefused));
        } catch (TaskCanceledException) when (!ct.IsCancellationRequested) {
            return new Answer(null, 0, Refusal(TicketRefused));
        }
        using (response) {
            if (response.StatusCode != HttpStatusCode.OK) return new Answer(null, 0, Refusal(TicketRefused, (int) response.StatusCode));
            try {
                using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
                var root = json.RootElement;
                if (root.GetProperty("version").GetInt32() < 1) return new Answer(null, 0, Refusal(TicketRefused, 200));
                string status = root.GetProperty("status").GetString();
                if (status == "refused") {
                    int code = root.GetProperty("code").GetInt32();
                    string message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : "";
                    return new Answer(null, 0, Refusal(code is > 0 and < 256 ? (byte) code : TicketRefused, 0, message));
                }
                if (status != "ok") return new Answer(null, 0, Refusal(TicketRefused, 200));
                string ticket = root.GetProperty("ticket").GetString();
                long account = root.TryGetProperty("account", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetInt64() : 0;
                if (string.IsNullOrEmpty(ticket)) return new Answer(null, 0, Refusal(TicketRefused, 200));
                return new Answer(ticket, account, null);
            } catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) {
                return new Answer(null, 0, Refusal(TicketRefused, 200));
            }
        }
    }

    static byte[] Body(string user, string password) {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer)) {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WriteString("id", user ?? "");
            w.WriteString("password", password ?? "");
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// The ticket form of ResponseLogin (WriteLoginB, classobject.cpp:147): the ticket in the id's place, an empty hardware id in
    /// the password's, the login type, value 0, the machine id and the two values as the password form sends them.
    /// </summary>
    public static ResponseLoginB TicketForm(byte type, string ticket, short loginType, byte[] machineId) =>
        new(type, ticket, "", loginType, 0, machineId, 0, 0);

    /// <summary>The web login address of an Extension packet body, or null when it is another command or does not read.</summary>
    public static string ReadOffer(RawPacket p) {
        if (p.Body.Length == 0 || p.Body[0] != (byte) ExtensionCommand.WebLogin) return null;
        try {
            var r = p.Reader();
            r.ReadByte();
            string url = r.ReadUnicodeString();
            r.ExpectEnd("Extension WebLogin");
            return url;
        } catch (Exception) { return null; }
    }
}
