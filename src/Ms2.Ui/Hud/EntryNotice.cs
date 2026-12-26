using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The message box of a notice on the way into a server, where no HUD shows it: CSceneStateMulti::OnNotice (@0x14174f4c0,
/// scenestatemulti.cpp:689). A kind 4 text goes through the trigger strings and GetLocalizedText and flags 0x80 give the box
/// the maintenance exit; a kind 5 text is shown as it is. CSceneStateMove takes no notice; chosen here: a map change's shows the same box.
/// </summary>
public static class EntryNotice
{
    /// <summary>The box, not shown yet; null when the notice has no text here (an id this data does not know), so the caller
    /// says what it says without a notice.</summary>
    public static MessageBoxData Build(NoticeMessage n, bool gms2, GameTables tables, string language, string playerName = "")
    {
        var c = new NoticeController
        {
            Tables = tables,
            ReplaceValueWords = t => tables.ReservedWords.ReplaceValueWords(t, playerName),
            ServerStringKey = gms2 ? Ms2.Formats.Text.Gms2CommonStringIds.Key : Ms2.Formats.Text.CommonStringIds.Key,
        };
        string text = c.Text(n.Text);
        if (n.Kind == 4) text = ServerStringGroup.LocalizedText(tables.TriggerStrings.GetString(text, c.ReplaceValueWords), (language ?? "").ToUpperInvariant(), c.Region);
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool exit = n.Kind == 4 && (n.Flags & (4 | 0x40)) == 0 && (n.Flags & 0x80) != 0;
        return MessageBoxQueue.Create(0, text, null, exit ? NoticeController.MaintenanceExitTag : "");
    }
}
