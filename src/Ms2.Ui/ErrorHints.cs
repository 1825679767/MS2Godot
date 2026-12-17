using System.Globalization;

namespace Ms2.Ui;

/// <summary>
/// Plain-English hints appended to raw numeric socket, connect, field-move, and login error codes
/// while preserving the original client message and numeric code for bug reports.
/// </summary>
public static class ErrorHints
{
    /// <summary>Actionable English hint for a Winsock / reconnect error code.</summary>
    public static string SocketHint(int code) => code switch
    {
        0 => "The server closed the session. Return to login to reconnect.",
        7 => "Could not reconnect after multiple attempts. Check your connection or return to login.",
        10051 => "Network is unreachable. Check your internet connection.",
        10052 => "Connection dropped due to a network reset. Try reconnecting.",
        10053 => "Connection was aborted by your network or firewall. Try reconnecting.",
        10054 => "Connection was reset by the server. Check your internet or server status and reconnect.",
        10060 => "Connection timed out. Check your internet connection or server status.",
        10061 => "Server refused the connection. The server may be offline or restarting.",
        10064 => "Server host is down. Check server status and try again later.",
        10065 => "Server host is unreachable. Check your internet connection or firewall.",
        11001 => "Server address could not be resolved. Check your DNS or server hostname.",
        11002 => "Temporary DNS lookup failure. Wait a moment and try again.",
        _ => "Check your internet connection or server status and try again.",
    };

    /// <summary>Appends <see cref="SocketHint"/> to <paramref name="baseText"/> while keeping the numeric code visible.</summary>
    public static string AppendSocketHint(string baseText, int code)
    {
        string hint = SocketHint(code);
        string codeText = code.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(baseText))
            return $"Disconnected (error {codeText}).\n{hint}";
        if (!baseText.Contains(codeText, System.StringComparison.Ordinal))
            return $"{baseText} (error {codeText})\n{hint}";
        return $"{baseText}\n{hint}";
    }

    /// <summary>
    /// Actionable English hint for an unlisted <see cref="FieldMoveError"/> code (codes that fall through to
    /// <see cref="FieldMoveError.DefaultKey"/> and otherwise show only a bare integer). Returns null for known codes
    /// that already carry a specific client message.
    /// </summary>
    public static string FieldMoveHint(int error) =>
        FieldMoveError.Key(error) == FieldMoveError.DefaultKey
            ? $"Map transfer failed (error {error.ToString(CultureInfo.InvariantCulture)}). Please try again in a moment."
            : null;

    /// <summary>Appends <see cref="FieldMoveHint"/> when <paramref name="error"/> has no specific client string.</summary>
    public static string AppendFieldMoveHint(string baseText, int error)
    {
        string hint = FieldMoveHint(error);
        if (string.IsNullOrEmpty(hint)) return baseText ?? "";
        if (string.IsNullOrEmpty(baseText)) return hint;
        return $"{baseText}\n{hint}";
    }

    /// <summary>
    /// Actionable English hint for a <see cref="LoginRefusalBox"/> result that only displays a generic string or bare
    /// error integer (result 16 with numeric error, or unlisted result codes). Returns null for specific known results.
    /// </summary>
    public static string LoginRefusalHint(int result, int error)
    {
        if (result == 16)
            return $"Login failed (error {error.ToString(CultureInfo.InvariantCulture)}). Please try again or check server status.";
        bool listed = result is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 10 or 11 or 12
            or 0xe or 0xf or 0x12 or 0x13 or 0x14 or 0x15 or 22 or 0x18 or 0x19 or 0x1a;
        if (!listed)
            return error != 0
                ? $"Unexpected login error (code {result.ToString(CultureInfo.InvariantCulture)}, error {error.ToString(CultureInfo.InvariantCulture)}). Please try again."
                : $"Unexpected login error (code {result.ToString(CultureInfo.InvariantCulture)}). Please try again.";
        return null;
    }

    /// <summary>Appends <see cref="LoginRefusalHint"/> when the refusal result has no specific message.</summary>
    public static string AppendLoginRefusalHint(string baseText, int result, int error)
    {
        string hint = LoginRefusalHint(result, error);
        if (string.IsNullOrEmpty(hint)) return baseText ?? "";
        if (string.IsNullOrEmpty(baseText)) return hint;
        return $"{baseText}\n{hint}";
    }
}
