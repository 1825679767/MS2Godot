using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_enemy_option.tscn) of the Display Enemy Name status option on other players' tags
/// (UINameTag::Entity::FUN_141a60920, uinametag.cpp:554-579): a player the local player's PC::vfunc_122 finds hostile shows its
/// tag by DisplayEnemyName (m_3), any other by DisplayFriendlyName (m_2). Walks every on/off pair of the two flags over a
/// friendly, a party member and a hostile player, a player turning hostile and back (a duel or pvp flag change: the next
/// frame follows), and the option store reloaded from its saved file (a relog). Each pair runs with DisplayPlayerSymbol (m_1) on
/// and off: the entity stays while the name or the symbol option is on (:566, :578), and with the name off NameTag.setData /
/// setSkin (uinametag.gfx) hide only m_name, m_guild and m_bgSkin, so the hostile player's PvP team mark (mode 3, point 0xc9:
/// red_team) stays while its guild line and skin go. With MS2_SHOT_DIR set and a window, saves enemy_on.png and enemy_off.png
/// (the enemy's mark without its name). Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagEnemyOptionCheck : Node3D
{
    static readonly string ShotDir = System.Environment.GetEnvironmentVariable("MS2_SHOT_DIR");
    readonly List<string> fails = new();
    int checks;
    void Check(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

    public override async void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var cam = new Camera3D { Position = new Vector3(0, 1.5f, 6), Current = true };
        AddChild(cam);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var status = GameOptions.Current?.StatusOption;
        if (status == null) { GD.Print("name tag enemy option: FAIL no option store"); GetTree().Quit(1); return; }
        var hostileIds = new HashSet<int> { 3 };
        tags.Hostile = id => hostileIds.Contains(id);
        tags.InParty = cid => cid == 20;

        // a name tag background of the library for the enemy's skin
        var entry = packs.List("Resource/Gfx").First(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonnametag", System.StringComparison.OrdinalIgnoreCase));
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        string skin = lib.Exports.Values.Concat(lib.SymbolClasses.Values).Where(c => c.StartsWith("nametag_bg_")).Select(c => c.Substring(11)).OrderBy(c => c).FirstOrDefault() ?? "";
        Check(skin.Length > 0, "the library has no name tag background");

        var nodes = new Dictionary<string, MovieClipNode>();
        var roots = new Dictionary<string, Node3D>();
        void Add(string name, int objectId, float x, bool redTeam)
        {
            var root = new Node3D { Name = name, Position = new Vector3(x, 0, 0) }; var model = new Node3D { Name = "Model" };
            AddChild(root); root.AddChild(model);
            tags.AddPc(root, model, "Model", new FieldAddUser
            {
                ObjectId = objectId,
                User = new UserBlock { CharacterId = objectId * 10, Name = name, Level = 50 },
                Team = (byte)(redTeam ? 1 : 0), PvpPoint = redTeam ? 0xc9 : 0, PvpMode = (byte)(redTeam ? 3 : 0),
            }, false);
            nodes[name] = tags.TagNode(root);
            roots[name] = root;
        }
        Add("Friend", 1, -1.5f, false); Add("Party", 2, 0, false); Add("Enemy", 3, 1.5f, true);
        Check(tags.Count == 3, $"{tags.Count} tags, want 3");
        Check(tags.SetGuild(roots["Enemy"], "Foes"), "no guild on the enemy's tag");
        Check(tags.SetSkin(roots["Enemy"], skin), $"skin {skin} not set on the enemy's tag");

        static bool On(MovieClipNode node, string child) =>
            node?.Direct(child) is { } c && node.Frame >= c.First && node.Frame <= c.Last && c.Node.Visible;

        bool wasFriendly = status.DisplayFriendlyName, wasEnemy = status.DisplayEnemyName, wasSymbol = status.DisplayPlayerSymbol;
        void Expect(string what)
        {
            tags._Process(0);
            foreach (var (name, node) in nodes)
            {
                bool hostile = name == "Enemy" ? hostileIds.Contains(3) : hostileIds.Contains(name == "Friend" ? 1 : 2);
                bool nameOn = hostile ? status.DisplayEnemyName : status.DisplayFriendlyName;
                bool want = nameOn || status.DisplayPlayerSymbol;
                Check(node.Visible == want, $"{what}: {name} shown {node.Visible}, want {want}");
                Check(On(node, "m_name") == nameOn, $"{what}: {name} name line {On(node, "m_name")}, want {nameOn}");
                Check(On(node, "m_guild") == nameOn, $"{what}: {name} guild line {On(node, "m_guild")}, want {nameOn}");
                if (name != "Enemy") continue;
                Check(On(node, "m_bgSkin") == nameOn, $"{what}: Enemy skin {On(node, "m_bgSkin")}, want {nameOn}");
                string mark = tags.ShownMark(roots[name]);
                string wantMark = status.DisplayPlayerSymbol ? "nametag_mark_red_team" : null;
                Check(mark == wantMark, $"{what}: Enemy mark {mark ?? "none"}, want {wantMark ?? "none"}");
            }
        }
        foreach (bool symbol in new[] { true, false })
            foreach (bool friendly in new[] { true, false })
                foreach (bool enemy in new[] { true, false })
                {
                    status.DisplayPlayerSymbol = symbol; status.DisplayFriendlyName = friendly; status.DisplayEnemyName = enemy;
                    Expect($"symbol {symbol} friendly {friendly} enemy {enemy}");
                }

        // a skin set while the name is off stays hidden (setSkin: m_bgSkin.visible = visibleName)
        status.DisplayPlayerSymbol = true; status.DisplayFriendlyName = true; status.DisplayEnemyName = false;
        Expect("enemy name off");
        tags.SetSkin(roots["Enemy"], skin);
        Check(!On(nodes["Enemy"], "m_bgSkin"), "a skin set with the name off shows");
        tags.SetGuild(roots["Enemy"], "Foes");
        Expect("guild set with the name off");

        // the relation changes (a duel starts, a pvp flag goes on): the same frame's vfunc_122 picks the other option
        hostileIds.Add(1); Expect("friend turned hostile");
        hostileIds.Remove(1); Expect("friend back to friendly");
        hostileIds.Remove(3); Expect("enemy no longer hostile");
        hostileIds.Add(3); Expect("enemy hostile again");

        await Shot("enemy_off.png");
        status.DisplayEnemyName = true; Expect("enemy on");
        await Shot("enemy_on.png");

        // a relog: the saved file loads the flag back
        status.DisplayEnemyName = false;
        GameOptions.Save();
        GameOptions.ReloadAfterImport();
        status = GameOptions.Current?.StatusOption;
        Check(status != null && !status.DisplayEnemyName, $"after reload DisplayEnemyName {status?.DisplayEnemyName}");
        if (status != null) Expect("after reload");

        if (status != null)
        {
            status.DisplayFriendlyName = wasFriendly; status.DisplayEnemyName = wasEnemy; status.DisplayPlayerSymbol = wasSymbol;
            GameOptions.Save();
        }
        GD.Print($"name tag enemy option: {checks} checks");
        GD.Print($"name tag enemy option: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async Task Shot(string name)
    {
        if (string.IsNullOrEmpty(ShotDir) || DisplayServer.GetName() == "headless") return;
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        Check(img != null && img.SavePng(System.IO.Path.Combine(ShotDir, name)) == Error.Ok, $"shot {name}");
    }
}
