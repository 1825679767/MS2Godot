using System.Globalization;
using System.Xml;
using Ms2.Formats.World;

namespace Ms2.Ui;

/// <summary>
/// CInteractDisplayImage's ranking fields (interactobject.cpp:1085-1420): the guild's or the character's name, rank and score
/// one display image shows, by its row's displayURL type (<see cref="InteractObjectRow.DisplayUrlType"/>): 1 a guild's trophy,
/// 2 a character's trophy, 3 a guild's score, 4 a character's build points, 5 a character's score. The guild flag tooltip
/// (UIGuildFlagTooltip::ShowTooltip) reads them.
/// <see cref="InteractDisplayRanking"/> fills them from the CGameRankingCli board (GetURLFromGameRanking @0x141401c20 through
/// ApplyRankEntry @0x141401380) when content 0x32 is on and feature 0x3f is enabled.
/// STILL-OPEN: the KR route without feature 0x3f (GetURLFromIndirectURL @0x141401920, a WinHttp GET of the row's indirect url,
/// its answer through <see cref="ApplyXml"/>) is not ported.
/// </summary>
public sealed class InteractDisplayImage
{
    public string GuildName = "", CharName = "";
    public int GuildRank, GuildTrophy, GuildScore, CharTrophy, CharRank, CharBuildPoint, CharScore;
    /// <summary>The picture ApplyRankEntry gave FUN_1414017b0 (the guild mark's or the profile picture's path), "" before one.</summary>
    public string Picture = "";

    /// <summary>GetDisplayName (@0x141402060): the guild's name for type 1 and 3, the character's for 2, 4 and 5, else "".</summary>
    public string DisplayName(int type) => type is 1 or 3 ? GuildName : type is 2 or 4 or 5 ? CharName : "";

    /// <summary>GetRank (@0x1414021c0): the guild's rank for type 1 and 3, the character's for 2, 4 and 5, else 0.</summary>
    public int Rank(int type) => type is 1 or 3 ? GuildRank : type is 2 or 4 or 5 ? CharRank : 0;

    /// <summary>GetDisplayScore (@0x1414022a0): 1 the guild's trophy, 2 the character's trophy, 3 the guild's score, 4 the
    /// character's build points, 5 the character's score, else 0.</summary>
    public int DisplayScore(int type) => type switch
    {
        1 => GuildTrophy,
        2 => CharTrophy,
        3 => GuildScore,
        4 => CharBuildPoint,
        5 => CharScore,
        _ => 0,
    };

    /// <summary>
    /// FUN_141400800 (@0x141400800, interactobject.cpp:1180-1249): the indirect url's answer, one XML element (TiXmlElement::Parse
    /// takes its attributes whatever its name). Type 1 and 3 read name, rank, trophy and score into the guild's fields; type 2
    /// name, trophy and rank, type 4 name, build_point and rank, type 5 name, score and rank into the character's. A missing
    /// attribute reads 0 or "", text that does not parse changes nothing.
    /// </summary>
    public void ApplyXml(int type, string xml)
    {
        if (type is < 1 or > 5) return;
        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var r = XmlReader.Create(new StringReader(xml ?? ""), new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit });
            if (r.MoveToContent() != XmlNodeType.Element) return;
            if (r.MoveToFirstAttribute())
                do attrs[r.Name] = r.Value; while (r.MoveToNextAttribute());
        }
        catch (XmlException) { return; }
        string Str(string n) => attrs.TryGetValue(n, out var v) ? v : "";
        int Int(string n) => int.TryParse(Str(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
        switch (type)
        {
            case 1:
            case 3:
                GuildName = Str("name");
                GuildRank = Int("rank");
                GuildTrophy = Int("trophy");
                GuildScore = Int("score");
                break;
            case 2:
                CharName = Str("name");
                CharTrophy = Int("trophy");
                CharRank = Int("rank");
                break;
            case 4:
                CharName = Str("name");
                CharBuildPoint = Int("build_point");
                CharRank = Int("rank");
                break;
            case 5:
                CharName = Str("name");
                CharScore = Int("score");
                CharRank = Int("rank");
                break;
        }
    }
}
