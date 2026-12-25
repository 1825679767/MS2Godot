using System.IO;
using Ms2.Formats.Pack;
using Ms2.Swf;

namespace Ms2.Ui;

/// <summary>
/// The fonts the client's font config gives its language (GFxManager's m_strFontConfig, gfxmanager.cpp:506, read by
/// NiGFxLocalizeManager::LoadFontConfig with GetLanguageCode, :1078-1083). Used for the Chinese files alone: their
/// gfxfontlib has no Chinese letter at all, every one is in fonts_cn.gfx. The other data sets keep the font library's own.
/// </summary>
public static class ClientFonts
{
    const string ConfigFile = "Resource/gfx/fontconfig.txt";

    sealed class Slot { public bool Read; public FontConfig Config; }
    static readonly PackCache<Slot> slots = new();

    /// <summary>The font config of the packs' language; null: every class uses gfxfontlib. Read once per pack set, any thread.</summary>
    public static FontConfig Of(PackSet packs)
    {
        var slot = slots.GetOrCreateValue(packs);
        lock (slot)
        {
            if (slot.Read) return slot.Config;
            slot.Read = true;
            if (LobbyFeatures.LocaleOf(packs) != "CN") return null;
            var file = PackSet.ResolveFile(packs.DataDir, ConfigFile);
            return slot.Config = file != null && File.Exists(file) ? FontConfig.Parse(File.ReadAllText(file), "CN") : null;
        }
    }
}
