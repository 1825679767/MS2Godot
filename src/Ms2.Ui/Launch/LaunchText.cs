using Ms2.Formats.World;

namespace Ms2.Ui.Launch;

/// <summary>
/// The texts of the page before the login, by their keys. Where the client's own tables have the word (<see cref="Client"/>) its key is
/// used, so it is there in every language of the data; the rest are ours (<see cref="GameStrings.OwnFlashText"/>). Without a data
/// folder there are no tables, and the page shows the English of here.
/// </summary>
public static class LaunchText
{
    public const string Title = "$s_serverlist_selectserver", Options = "$s_serverlist_option", Quit = "$s_serverlist_exit",
        Edit = "$s_maid_btn_edit", Remove = "$s_mail_delete", Refresh = "$s_blackmarket_btn_refresh", Cancel = "$s_common_cancel",
        Ok = "$s_common_confirm", Save = "$s_common_save", Yes = "$s_common_yes", No = "$s_common_no", Name = "$s_blueprint_create_dialog_name";

    /// <summary>The English of the client's keys, for a page without the client's tables.</summary>
    static readonly Dictionary<string, string> Client = new()
    {
        [Title] = "Select Server", [Options] = "Options", [Quit] = "Quit", [Edit] = "Edit", [Remove] = "Delete", [Refresh] = "Refresh",
        [Cancel] = "Cancel", [Ok] = "OK", [Save] = "Save", [Yes] = "Yes", [No] = "No", [Name] = "Name",
    };

    const string P = "$s_ms2godot_server_";
    public const string Connect = P + "connect", Single = P + "single", Add = P + "add", AddTitle = P + "add_title", EditTitle = P + "edit_title",
        Address = P + "address", AddressHint = P + "address_hint", Game = P + "game", Signal = P + "signal", Korean = P + "korean", Global = P + "global", Chinese = P + "chinese",
        Checking = P + "checking", Up = P + "up", Down = P + "down", Ms = P + "ms", LastPlayed = P + "last", Empty = P + "empty", EmptyHint = P + "empty_hint",
        AskRemove = P + "ask_remove", AskQuit = P + "ask_quit", AskDown = P + "ask_down", Streamer = P + "streamer", NoName = P + "no_name", NoAddress = P + "no_address",
        OneColon = P + "one_colon", NoHost = P + "no_host", HostSpaces = P + "host_spaces", BadPort = P + "bad_port", Gone = P + "gone",
        NotSaved = P + "not_saved", NotRead = P + "not_read", Choose = P + "choose",
        Files = P + "files", FilesDefault = P + "files_default", FilesPick = P + "files_pick", FilesOwn = P + "files_own", FilesHint = P + "files_hint",
        FilesChecking = P + "files_checking", FilesOf = P + "files_of", FilesNone = P + "files_none", FilesGone = P + "files_gone", FilesNoXml = P + "files_no_xml",
        FilesNoModel = P + "files_no_model", FilesPart = P + "files_part", FilesUnread = P + "files_unread", FilesChinese = P + "files_chinese", AskGlobal = P + "ask_global", AskKorean = P + "ask_korean", AskChinese = P + "ask_chinese",
        Restarting = P + "restarting", AskClose = P + "ask_close", Close = P + "close", NotStarted = P + "not_started";

    /// <summary>The text of a key as the tables of the page have it; the English when they do not.</summary>
    public static string Of(string key, Func<string, string> tables = null)
    {
        if (string.IsNullOrEmpty(key)) return "";
        if (tables?.Invoke(key) is { Length: > 0 } text && text != key) return text;
        return Client.TryGetValue(key, out text) || GameStrings.OwnFlashText.TryGetValue(key, out text) ? text : key;
    }

    public static IEnumerable<string> ClientKeys => Client.Keys;
}
