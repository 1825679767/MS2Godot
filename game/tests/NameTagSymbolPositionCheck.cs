using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_symbol_position.tscn) of m_symbol's offset relative to the name plate
/// (uinametag.gfx NameTag.setSymbol: m_symbol.x = -21, m_symbol.y = -88 with a guild line, -66 without, while m_bgSkin
/// stays at y = -50). Verifies that setting, resizing or clearing a name tag skin (NameTagSkin.Set -> GotoFrame), changing
/// title or name, riding a mount, changing relation colour (plain/party/hostile/self), toggling DisplayPlayerSymbol or
/// resizing the window never resets m_symbol back to its authored timeline y (-88). Sweeps every head-up player form and
/// every skin and insignia mark in the data set's commonNameTag library. Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagSymbolPositionCheck : Node3D
{
    const float WantX = -21f, WantBgY = -50f, WantGuildY = -88f, WantPlainY = -66f;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var fails = new List<string>();
        int checks = 0;
        void Check(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var symTable = tables.NametagSymbols;
        var samplePlayer = new Ms2.Ui.NametagSymbols.Player(50, 10, 0, System.Array.Empty<uint>(), 0);

        // Library skins and marks from commonNameTag.gfx
        var libEntry = packs.List("Resource/Gfx")
            .First(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonnametag", System.StringComparison.OrdinalIgnoreCase));
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", libEntry));
        var libClasses = new HashSet<string>(lib.Exports.Values.Concat(lib.SymbolClasses.Values));
        var skinIds = libClasses.Where(c => c.StartsWith("nametag_bg_")).Select(c => c.Substring(11)).OrderBy(c => c).ToList();
        Check(skinIds.Count >= 2, $"expected >=2 nameplate skins, got {skinIds.Count}");
        string skinA = skinIds.Count > 0 ? skinIds[0] : "";
        string skinB = skinIds.Count > 1 ? skinIds[1] : skinA;

        var symbolIds = new List<ushort>();
        ushort levelId = 0, enchantId = 0;
        for (int id = 1; id < 2000; id++)
        {
            if (symTable.Get((ushort)id) is not { } s) continue;
            if (s.Condition == Ms2.Ui.NametagSymbols.Condition.Enchant) { if (enchantId == 0) enchantId = (ushort)id; continue; }
            if (s.Condition == Ms2.Ui.NametagSymbols.Condition.Level && levelId == 0) levelId = (ushort)id;
            string icon = symTable.Icon((ushort)id, samplePlayer, 2000);
            if (!string.IsNullOrEmpty(icon) && libClasses.Contains("nametag_mark_" + icon)) symbolIds.Add((ushort)id);
        }
        Check(symbolIds.Count > 0, "no resolvable insignia symbols in table");
        ushort sym0 = symbolIds.Count > 0 ? symbolIds[0] : (ushort)0;
        ushort sym1 = symbolIds.Count > 1 ? symbolIds[1] : sym0;

        int titleId = 0;
        for (int id = 10000001; id < 10002000 && titleId == 0; id++)
            if (tables.TitleName(id).Length > 0) titleId = id;
        Check(titleId != 0, "no title id found");
        string titleText = titleId != 0 ? tables.TitleName(titleId) : "Title";

        int rideeId = 0;
        foreach (var e in packs.List("Xml"))
        {
            if (!e.StartsWith("riding/", System.StringComparison.OrdinalIgnoreCase)) continue;
            var idStr = System.IO.Path.GetFileNameWithoutExtension(e);
            if (!int.TryParse(idStr, out int rid)) continue;
            if (tables.StringTableText(0x31, rid).Length > 0) { rideeId = rid; break; }
        }
        var rideShowName = new RideData { Id = rideeId != 0 ? rideeId : 50600001, ShowRideeNameTag = true, NameTagOffsetY = -20, HpBarOffsetY = -20 };
        var ridePlain = new RideData { Id = 50600002, ShowRideeNameTag = false, NameTagOffsetY = -15, HpBarOffsetY = -15 };

        void AssertSymbolAt(MovieClipNode node, bool hasGuild, string what)
        {
            float wantY = hasGuild ? WantGuildY : WantPlainY;
            var sym = node?.FindClip("m_symbol");
            var symChild = node?.Direct("m_symbol");
            var bgChild = node?.Direct("m_bgSkin");
            Check(sym != null && symChild != null, $"{what}: missing m_symbol");
            if (sym == null || symChild == null) return;
            Check(sym.Visible, $"{what}: m_symbol not visible");
            Check(Mathf.Abs(sym.Position.X - WantX) < 0.01f, $"{what}: m_symbol.x={sym.Position.X}, want {WantX}");
            Check(Mathf.Abs(sym.Position.Y - wantY) < 0.01f, $"{what}: m_symbol.y={sym.Position.Y}, want {wantY}");
            Check(Mathf.Abs(symChild.Base.Origin.Y - wantY) < 0.01f, $"{what}: m_symbol Base.Origin.Y={symChild.Base.Origin.Y}, want {wantY}");
            if (bgChild != null)
            {
                float bgY = bgChild.Base.Origin.Y;
                Check(Mathf.Abs(bgY - WantBgY) < 0.01f, $"{what}: m_bgSkin.y={bgY}, want {WantBgY}");
                Check(Mathf.Abs((sym.Position.Y - bgY) - (wantY - WantBgY)) < 0.01f,
                    $"{what}: m_symbol - m_bgSkin = {sym.Position.Y - bgY}, want {wantY - WantBgY}");
            }
        }

        // 1) Own player (PlayerNameTag): every combination of skin, guild, title, mount, special symbol, resize, GotoFrame
        int formsSwept = 0;
        var own = new PlayerNameTag(new UiAssets(packs), Ms2.Ui.FeatureElements.Constants(packs), "Hero", new Vector2(1280, 720));
        AddChild(own);
        var ownNode = own.GetChild<MovieClipNode>(0);

        // Skin set AFTER symbol (the exact live WatchLivePlayer order: Sync -> SetSymbol, then SyncNameTagSkin -> SetSkin)
        own.SetSymbol(sym0, true, 50, 10);
        AssertSymbolAt(ownNode, false, "own plain"); formsSwept++;
        own.SetSkin(skinA);
        AssertSymbolAt(ownNode, false, "own skin after symbol (no guild)"); formsSwept++;
        ownNode.GotoFrame(ownNode.Frame);
        AssertSymbolAt(ownNode, false, "own after GotoFrame (no guild, skin)"); formsSwept++;

        // Title added / changed / cleared with skin active
        own.SetName(titleText + " Hero");
        AssertSymbolAt(ownNode, false, "own with title + skin (no guild)"); formsSwept++;
        own.SetName("Hero");
        AssertSymbolAt(ownNode, false, "own title cleared + skin (no guild)"); formsSwept++;

        // Mounted with showRideeNameTag name change while skin active
        own.SetName(tables.StringTableText(0x31, rideShowName.Id));
        AssertSymbolAt(ownNode, false, "own mounted + skin (no guild)"); formsSwept++;
        own.SetName("Hero");
        AssertSymbolAt(ownNode, false, "own dismounted + skin (no guild)"); formsSwept++;

        // Guild join -> rename -> leave with skin active
        own.SetGuild("GuildA");
        AssertSymbolAt(ownNode, true, "own guild + skin"); formsSwept++;
        own.SetSkin(skinB);
        AssertSymbolAt(ownNode, true, "own guild + switched skin"); formsSwept++;
        own.SetName(titleText + " Hero");
        AssertSymbolAt(ownNode, true, "own guild + title + skin"); formsSwept++;
        own.SetGuild("");
        AssertSymbolAt(ownNode, false, "own left guild + skin"); formsSwept++;

        // Skin removed (""): clearing m_bgSkin must keep m_symbol at -66
        own.SetSkin("");
        AssertSymbolAt(ownNode, false, "own skin cleared (no guild)"); formsSwept++;

        // Skin set BEFORE symbol
        own.SetSymbol(0, false, 50, 10);
        own.SetSkin(skinA);
        own.SetSymbol(sym1, true, 50, 10);
        AssertSymbolAt(ownNode, false, "own symbol after skin (no guild)"); formsSwept++;

        // Special PvP / field / enchant / level symbols on own tag with skin
        own.SetSymbol(0, false, 50, 10, NameTagSymbolLine.FieldOrTeam(null, 0, 0xc9, 3));
        AssertSymbolAt(ownNode, false, "own PvP red_team + skin (no guild)"); formsSwept++;
        own.SetSymbol(0, false, 50, 10, NameTagSymbolLine.FieldOrTeam(("blue_team", "red_team"), 1, 0, 0));
        AssertSymbolAt(ownNode, false, "own field team + skin (no guild)"); formsSwept++;
        if (enchantId != 0)
        {
            own.SetSymbol(enchantId, false, 50, 10, null, null, (12, 5));
            AssertSymbolAt(ownNode, false, "own enchant + skin (no guild)"); formsSwept++;
        }
        if (levelId != 0)
        {
            own.SetSymbol(levelId, true, 65, 10);
            AssertSymbolAt(ownNode, false, "own level + skin (no guild)"); formsSwept++;
        }
        own.SetSymbol(sym0, true, 50, 10);

        // Window resize preserves local offset and scales uniformly with UiScale
        foreach (var win in new[] { new Vector2(1280, 720), new Vector2(1920, 1080), new Vector2(2560, 1440) })
        {
            own.Resize(win);
            own.SetSkin(skinB);
            AssertSymbolAt(ownNode, false, $"own resize {win} + skin (no guild)");
            float wantScale = UiScale.For(win);
            Check(Mathf.Abs(ownNode.Scale.X - wantScale) < 1e-4f && Mathf.Abs(ownNode.Scale.Y - wantScale) < 1e-4f,
                $"own scale {ownNode.Scale} != {wantScale} at {win}");
            formsSwept++;
        }
        own.Resize(new Vector2(1280, 720));

        // DisplayPlayerSymbol toggle off -> on with skin
        var status = GameOptions.Current?.StatusOption;
        if (status != null)
        {
            bool was = status.DisplayPlayerSymbol;
            status.DisplayPlayerSymbol = false;
            own._Process(0);
            own.SetSkin(skinA);
            status.DisplayPlayerSymbol = true;
            own._Process(0);
            AssertSymbolAt(ownNode, false, "own after DisplayPlayerSymbol off->on + skin"); formsSwept++;
            status.DisplayPlayerSymbol = was;
        }

        // 2) Other players (LiveNameTags): plain PC, party, hostile/PvP, replay-self colour forms x guild x title x skin x mount
        var colorForms = new (string Name, bool Self, Color Color, byte PvpMode, int PvpPoint)[]
        {
            ("other_pc", false, new Color(1, 1, 1), 0, 0),
            ("party_pc", false, new Color(0.549f, 0.686f, 1f), 0, 0),
            ("hostile_pvp_red", false, new Color(1, 0.2f, 0.2f), 3, 0xc9),
            ("hostile_pvp_blue", false, new Color(1, 0.2f, 0.2f), 3, 0xca),
            ("replay_self", true, new Color(1, 0.812f, 0.106f), 0, 0),
        };
        int objId = 10;
        foreach (var form in colorForms)
        {
            foreach (bool startGuild in new[] { false, true })
                foreach (bool startTitle in new[] { false, true })
                {
                    var root = new Node3D { Name = $"{form.Name}_{objId}" };
                    var model = new Node3D { Name = "Model" };
                    AddChild(root); root.AddChild(model);
                    tags.AddPc(root, model, "Model", new FieldAddUser
                    {
                        ObjectId = objId,
                        Title = startTitle ? titleId : 0,
                        User = new UserBlock
                        {
                            CharacterId = objId * 10, Name = "Player" + objId, Level = 55, PrestigeLevel = 20,
                            GuildName = startGuild ? "Guild" : "",
                        },
                        Insignia = (short)sym0, InsigniaShown = true,
                        PvpMode = form.PvpMode, PvpPoint = form.PvpPoint,
                    }, form.Self);
                    objId++;
                    var node = tags.TagNode(root);
                    AssertSymbolAt(node, startGuild, $"{form.Name} initial g={startGuild} t={startTitle}");

                    // Equip skin, switch skin, recolor (party/PvP/self), change title, mount, dismount, toggle guild, clear skin
                    tags.SetSkin(root, skinA);
                    AssertSymbolAt(node, startGuild, $"{form.Name} + skinA g={startGuild} t={startTitle}");
                    NpcPresence.Recolor(node, form.Color);
                    AssertSymbolAt(node, startGuild, $"{form.Name} recolor + skinA g={startGuild}");
                    tags.SetTitle(root, startTitle ? 0 : titleId);
                    AssertSymbolAt(node, startGuild, $"{form.Name} title toggle + skinA g={startGuild}");
                    tags.Ride(root, rideShowName);
                    AssertSymbolAt(node, startGuild, $"{form.Name} mounted(showRideeNameTag) + skinA g={startGuild}");
                    tags.Ride(root, ridePlain);
                    AssertSymbolAt(node, startGuild, $"{form.Name} mounted(plain) + skinA g={startGuild}");
                    tags.Ride(root, null);
                    AssertSymbolAt(node, startGuild, $"{form.Name} dismounted + skinA g={startGuild}");

                    // Toggle guild with skin active
                    tags.SetGuild(root, startGuild ? "" : "OtherGuild");
                    AssertSymbolAt(node, !startGuild, $"{form.Name} guild toggled + skinA");
                    tags.SetSkin(root, skinB);
                    AssertSymbolAt(node, !startGuild, $"{form.Name} guild toggled + skinB");
                    tags.SetGuild(root, "");
                    AssertSymbolAt(node, false, $"{form.Name} guild cleared + skinB");
                    tags.SetSkin(root, "");
                    AssertSymbolAt(node, false, $"{form.Name} skin cleared (no guild)");
                    node.GotoFrame(node.Frame);
                    AssertSymbolAt(node, false, $"{form.Name} GotoFrame (no guild)");

                    formsSwept++;
                    tags.Remove(root);
                    root.QueueFree();
                }
        }

        // Window resize on LiveNameTags
        var rRoot = new Node3D { Name = "ResizePc" }; var rModel = new Node3D { Name = "Model" };
        AddChild(rRoot); rRoot.AddChild(rModel);
        tags.AddPc(rRoot, rModel, "Model", new FieldAddUser
        {
            ObjectId = 900, User = new UserBlock { CharacterId = 9000, Name = "ResizePc", Level = 50, PrestigeLevel = 10 },
            Insignia = (short)sym0, InsigniaShown = true,
        }, false);
        tags.SetSkin(rRoot, skinA);
        var rNode = tags.TagNode(rRoot);
        foreach (var win in new[] { new Vector2(1280, 720), new Vector2(1920, 1080), new Vector2(2560, 1440) })
        {
            tags.Resize(win);
            tags.SetSkin(rRoot, skinB);
            AssertSymbolAt(rNode, false, $"other resize {win} + skin (no guild)");
            float wantScale = UiScale.For(win);
            Check(Mathf.Abs(rNode.Scale.X - wantScale) < 1e-4f && Mathf.Abs(rNode.Scale.Y - wantScale) < 1e-4f,
                $"other scale {rNode.Scale} != {wantScale} at {win}");
            formsSwept++;
        }
        tags.Resize(new Vector2(1280, 720));

        // 3) Whole-list sweep: every skin in commonNameTag.gfx on own & other player (with and without guild)
        foreach (var sid in skinIds)
        {
            own.SetGuild(""); own.SetSkin(sid);
            AssertSymbolAt(ownNode, false, $"own skin {sid} no guild");
            own.SetGuild("G"); own.SetSkin(sid);
            AssertSymbolAt(ownNode, true, $"own skin {sid} guild");

            tags.SetGuild(rRoot, ""); tags.SetSkin(rRoot, sid);
            AssertSymbolAt(rNode, false, $"other skin {sid} no guild");
            tags.SetGuild(rRoot, "G"); tags.SetSkin(rRoot, sid);
            AssertSymbolAt(rNode, true, $"other skin {sid} guild");
        }

        // 4) Whole-list sweep: every resolvable insignia symbol in NametagSymbols with skin active (with and without guild)
        own.SetSkin(skinA); tags.SetSkin(rRoot, skinA);
        foreach (var id in symbolIds)
        {
            own.SetGuild(""); own.SetSymbol(id, true, 50, 10, null, 2000);
            AssertSymbolAt(ownNode, false, $"own symbol {id} + skin no guild");
            own.SetGuild("G"); own.SetSymbol(id, true, 50, 10, null, 2000);
            AssertSymbolAt(ownNode, true, $"own symbol {id} + skin guild");

            tags.SetGuild(rRoot, ""); tags.SetSymbol(rRoot, id, true);
            AssertSymbolAt(rNode, false, $"other symbol {id} + skin no guild");
            tags.SetGuild(rRoot, "G"); tags.SetSymbol(rRoot, id, true);
            AssertSymbolAt(rNode, true, $"other symbol {id} + skin guild");
        }

        GD.Print($"name tag symbol position: {formsSwept} forms, {skinIds.Count} skins, {symbolIds.Count} symbols, {checks} checks, {fails.Count} fails");
        GD.Print($"name tag symbol position: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails.Take(30)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
