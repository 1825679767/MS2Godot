using Ms2.Formats.World;

namespace Ms2.Ui.Launch;

/// <summary>
/// The texts of the page before the login, by their keys. Where the client's own tables have the word (<see cref="Client"/>) its key is
/// used, so it is there in every language of the data; the rest are ours (<see cref="GameStrings.OwnFlashText"/>). Without a data
/// folder there are no tables, and the page uses its built-in translations.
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

    // Shared by the desktop, phone and plain pages. The game's tables may already
    // have filled missing keys with Korean or the built-in English.
    static readonly Dictionary<string, string> ChineseFallback = new()
    {
        [Title] = "选择服务器", [Options] = "设置", [Quit] = "退出", [Edit] = "编辑", [Remove] = "移除", [Refresh] = "刷新",
        [Cancel] = "取消", [Ok] = "确定", [Save] = "保存", [Yes] = "是", [No] = "否", [Name] = "名称",
        [Connect] = "连接", [Single] = "离线游玩", [Add] = "添加", [AddTitle] = "添加服务器", [EditTitle] = "编辑服务器",
        [Address] = "地址", [AddressHint] = "主机地址:端口", [Game] = "版本", [Signal] = "网络",
        [Korean] = "韩服", [Global] = "国际服", [Chinese] = "国服", [Checking] = "检测中", [Up] = "在线", [Down] = "无响应",
        [Ms] = "{0} 毫秒", [LastPlayed] = "上次游玩", [Empty] = "暂无服务器", [EmptyHint] = "添加服务器或离线游玩。",
        [AskRemove] = "从列表中移除“{0}”吗？", [AskQuit] = "确定退出游戏吗？",
        [AskDown] = "“{0}”没有响应。\n仍要尝试连接吗？", [Streamer] = "请先在设置中关闭直播模式，再编辑服务器。",
        [NoName] = "请输入服务器名称。", [NoAddress] = "请输入地址和端口，例如 127.0.0.1:20001。",
        [OneColon] = "请用一个英文冒号分隔地址和端口。", [NoHost] = "请输入主机地址。",
        [HostSpaces] = "主机地址不能含有空格。", [BadPort] = "端口应为 1 到 65535 之间的整数。",
        [Gone] = "这台服务器已被移除。", [NotSaved] = "无法保存服务器列表。",
        [NotRead] = "无法读取原有服务器列表。为避免覆盖，已取消保存。", [Choose] = "请先选择服务器。",
        [Files] = "游戏资源", [FilesDefault] = "默认", [FilesPick] = "选择", [FilesOwn] = "自定义资源",
        [FilesHint] = "首次使用其他游戏资源时，需要预处理约 1 GB 数据。", [FilesChecking] = "正在检查游戏资源……",
        [FilesOf] = "游戏资源：{0}", [FilesNone] = "尚未选择文件夹。", [FilesGone] = "文件夹不存在。",
        [FilesNoXml] = "未找到 Xml.m2d，请选择客户端的 Data 文件夹。",
        [FilesNoModel] = "Resource/Model 目录中没有 .m2d 资源包。", [FilesUnread] = "无法读取此文件夹中的资源。",
        [FilesPart] = "游戏资源不完整，请重新复制整个文件夹。",
        [FilesChinese] = "国服资源仅适用于韩服版本的服务器，无法连接国服服务器。",
        [AskChinese] = "“{0}”是国际服，当前的国服资源仅适用于韩服。\n要更换资源还是继续连接？",
        [AskGlobal] = "“{0}”是国际服，当前使用韩服资源。\n要更换资源还是继续连接？",
        [AskKorean] = "“{0}”是韩服，当前使用国际服资源。\n要更换资源还是继续连接？",
        [Restarting] = "正在使用“{0}”的游戏资源重启……", [AskClose] = "游戏无法自动重启。\n请关闭后重新启动，继续连接“{0}”。",
        [Close] = "关闭", [NotStarted] = "游戏自动重启失败。"
    };

    /// <summary>Prefer the supplied translation, then the selected language's built-in text.</summary>
    public static string Of(string key, Func<string, string> tables = null, bool chinese = false)
    {
        if (string.IsNullOrEmpty(key)) return "";
        string text = tables?.Invoke(key);
        bool missing = string.IsNullOrEmpty(text) || text == key;
        if (!chinese && !missing) return text;
        if (!Client.TryGetValue(key, out var english) && !GameStrings.OwnFlashText.TryGetValue(key, out english)) english = key;
        if (chinese && (missing || text == english || GameStrings.IsKorean(text)) && ChineseFallback.TryGetValue(key, out var cn)) return cn;
        return missing ? english : text;
    }

    public static IEnumerable<string> ClientKeys => Client.Keys;
}
