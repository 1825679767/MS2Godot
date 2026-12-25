using Godot;
using Ms2.Ui;
using Ms2Godot.Flow;

namespace Ms2Godot.Ui;

/// <summary>
/// GetCharacterFolder (unit_141274d10_uihelpers.cpp:408): the client's "../../Config/&lt;account id&gt;/&lt;character id&gt;"
/// (FUN_1412756c0 formats both as %I64u, from the account and character the client entered with). Ours is
/// user://Config/&lt;account id&gt;/&lt;character id&gt;, beside user://Config/GameOption.xml.
/// </summary>
public sealed class CharacterFolder : ICharacterFolder
{
    readonly string dir;

    public ulong AccountId { get; }
    public ulong CharacterId { get; }

    public CharacterFolder(long accountId, long characterId)
    {
        AccountId = (ulong)accountId;
        CharacterId = (ulong)characterId;
        dir = $"user://Config/{AccountId}/{CharacterId}";
    }

    CharacterFolder(string dir) => this.dir = dir;

    /// <summary>The install's own folder, user://Config beside GameOption.xml: settings kept for every account and
    /// character on this install (the dungeon revive badge's place).</summary>
    public static CharacterFolder ForInstall() => new("user://Config");

    /// <summary>A hud shot's folder (--ui-folder account,character), for a scene without a chosen character.</summary>
    public static CharacterFolder Shot;

    /// <summary>The chosen character's folder; else the shot's; null when a scene runs without either.</summary>
    public static CharacterFolder ForChosen() =>
        Session.Chosen?.User is { } u ? new CharacterFolder(u.AccountId, u.CharacterId) : Shot;

    public string Read(string file)
    {
        string path = dir + "/" + file;
        if (!Godot.FileAccess.FileExists(path)) return null;
        using var f = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        return f?.GetAsText();
    }

    public void Write(string file, string text)
    {
        if (IsKeys(file) && CheckProfile.Refuses(dir + "/" + file)) return;
        try { Ms2.Formats.Options.AtomicFile.Write(ProjectSettings.GlobalizePath(dir + "/" + file), text ?? "", flush: false); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"{file} not saved: {e.Message}");
        }
    }

    /// <summary>The key table files (UIMainPlayerInfo's keySetting files); the others are places of windows, which a check reads back.</summary>
    static bool IsKeys(string file) => file.StartsWith("keySetting_", StringComparison.Ordinal);

    public void Delete(string file)
    {
        string path = dir + "/" + file;
        if (Godot.FileAccess.FileExists(path)) DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }
}
