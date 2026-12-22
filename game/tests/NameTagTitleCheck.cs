using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_title.tscn) of the title prefix on the players' name tags (setData's
/// StringFormat("{0} {1}", FUN_141b720b0(title), name), UINameTag::Entity::FUN_141a5ff60, uinametag.cpp:477-478):
/// - a player added with a title shows "{title} {name}", one without shows the name alone;
/// - UserEnv mode 1 (PC::FUN_141661c70, pc.cpp:2651, then FUN_141a60f00's refresh) sets a new title, and title 0 takes it off;
/// - a title with "$male:..,female:..$" words takes the form of the tag's player;
/// - a root with no tag is not changed (false).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagTitleCheck : Node3D
{
    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        int first = 0, second = 0;
        for (int id = 10000001; id < 10001000 && second == 0; id++)
            if (tables.TitleName(id).Length > 0) { if (first == 0) first = id; else second = id; }
        Check(second != 0, "no two titles with names");
        string t1 = tables.TitleName(first), t2 = tables.TitleName(second);

        Node3D Add(string name, int title, int objectId, byte gender = 0)
        {
            var root = new Node3D { Name = name }; var model = new Node3D { Name = "Model" };
            AddChild(root); root.AddChild(model);
            tags.AddPc(root, model, "Model", new FieldAddUser
            {
                ObjectId = objectId, Title = title,
                User = new UserBlock { CharacterId = objectId * 10, Name = name, Level = 50, Gender = gender },
            }, false);
            return root;
        }
        var a = Add("A", first, 1);
        var b = Add("B", 0, 2);
        Check(tags.ShownName(a) == t1 + " A", $"a player added with a title shows '{tags.ShownName(a)}'");
        Check(tags.ShownName(b) == "B", $"a player added without a title shows '{tags.ShownName(b)}'");
        Check(tags.SetTitle(b, second) && tags.ShownName(b) == t2 + " B", $"a title put on shows '{tags.ShownName(b)}'");
        Check(tags.SetTitle(a, second) && tags.ShownName(a) == t2 + " A", $"a title changed shows '{tags.ShownName(a)}'");
        Check(tags.SetTitle(a, 0) && tags.ShownName(a) == "A", $"a title taken off shows '{tags.ShownName(a)}'");
        Check(tags.SetTitle(b, 0x7ffffffe) && tags.ShownName(b) == "B", $"a title id with no name shows '{tags.ShownName(b)}'");
        int formed = 0;
        for (int id = 10000001; id < 10005000 && formed == 0; id++) if (tables.TitleName(id, 0) != tables.TitleName(id, 1)) formed = id;
        if (formed != 0)
            foreach (byte g in new byte[] { 0, 1 })
            {
                var c = Add("C", g == 0 ? formed : 0, 3 + g, g);
                if (g == 1) tags.SetTitle(c, formed);
                string want = tables.TitleName(formed, g);
                Check(want.Length > 0 && !want.Contains('$') && tags.ShownName(c) == want + " C", $"title {formed} on gender {g} shows '{tags.ShownName(c)}'");
            }
        var stray = new Node3D();
        Check(!tags.SetTitle(stray, first), "a root with no tag was changed");
        stray.Free();

        GD.Print($"name tag title: titles {first} / {second} / {formed}");
        GD.Print($"name tag title: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
