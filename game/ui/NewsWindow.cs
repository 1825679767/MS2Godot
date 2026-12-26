using System.Collections.Generic;
using Godot;
using Ms2.Ui.Launch;
using Ms2.Ui.Phone;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>The window of what is new: by itself at the first start after an update, and from the options' Backup section.</summary>
static class NewsWindow
{
    public const string NodeName = "NewsLayer";

    public static OwnWindow Open(IReadOnlyList<WhatsNew.Version> versions) => OwnWindow.Open(NodeName, new NewsView(versions, Korean));

    /// <summary>The notes are in Korean where the game's own texts are: the kr folder of a translated data set can be in another
    /// language, and one of our own rows tells (GameStrings.FillFlashTable).</summary>
    internal static bool Korean => NativeUi.Init() && Ms2.Formats.World.GameStrings.IsKorean(NativeUi.Str("$s_ms2godot_bag_use"));

    static OwnWindow byItself;

    /// <summary>Opens it with the versions since the player's last start, once. Returns whether it did.</summary>
    public static bool OpenAfterUpdate()
    {
        var due = WhatsNew.Due(WhatsNew.All, Godot.FileAccess.FileExists(Settings.UserConfig), Settings.NewsSeen);
        if (due.Count == 0 || (byItself = Open(due)) == null) return false;
        Settings.SaveNewsSeen(WhatsNew.Newest);
        return true;
    }

    /// <summary>The next state of the game's flow begins: the window that opened by itself goes, so it never holds the keys there.</summary>
    public static void FlowGoesOn()
    {
        if (GodotObject.IsInstanceValid(byItself)) byItself.Close();
        byItself = null;
    }
}
