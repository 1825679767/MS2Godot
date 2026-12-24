using System.Collections;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_close_out.tscn, game data) of the other-player close-out items of the field row:
/// - the popup menu target of another player carries the trophy sum of its proxy tally (uipartydialog.cpp:2004-2008);
/// - the ride-on / ride-off effects are inserted with the rider as their actor (PCBase::vfunc_120 / vfunc_121,
///   pcbase.cpp:3324-3330 / 3416-3422), so their attach type 1 parts follow it.
/// - OnUserBattle's emotion on the ridee (PCBase::SetEmotion, scenestategame.cpp:3279-3281) changes nothing the ridee shows: its
///   stand of key 1 is the sequence of key 0 in every riding row; on the own target, the portrait PC (FUN_141bd3620), it puts
///   the weapons in the hands, the face on its battle rest and plays Attack_Idle_A.
/// - the ride off's field object anchor (pcbase.cpp:3367-3376): a ridee stood on a marker puts the rider on the marker's top + 10
///   (when it was on the ground) and hands it its moving platform anchor.
/// - a PvP death (StateDead::vfunc_4, statedead.cpp:113-171): with a PvP point the PC revives in place (body shown, no tomb,
///   MODEPVP_DEAD of its team); without one, on a field with no auto revival, DEAD and the tomb.
/// - an npc's name tag takes its maid title at its first drawn frame and keeps it when the maid record changes later
///   (UIHudEntity::vfunc_15, uihudentity.cpp:362-398; FUN_141a5ff60, uinametag.cpp:540).
/// - the portrait PC's stand feeds the emo_ keys of its sequence to its face (PCBase::TextKeyEvent, pcbase.cpp:1032-1039); the
///   whole list of the male and female bodies' sequence keys is counted, and the portrait's per-frame work allocates 0 B at rest,
///   in battle and on a stand that throws emo_ keys.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteCloseOutCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const int RideId = 21000021, User = 5;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    RegionSkills fx;
    PackSet packs;
    object rec;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        fx = new RegionSkills(packs, builder);
        field.AddChild(fx);
        layer = new RemoteLayer(field, builder, 1);
        var u = new FieldAddUser { ObjectId = User, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        rec = users.Contains(User) ? users[User] : null;
        Check(rec != null, "the player is missing");
        if (rec != null) { Popup(); RideEffects(); TargetBarName(); RideeStand(); RideOffAnchor(); PvpDeath(); }
        MaidTagRetitle();
        BodyEmoKeys(builder);
        GlyphRescale();
        PortraitBattle();
        PortraitFaceKeys();
        PortraitAllocation();
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote close out: ok" : $"remote close out: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    T Field<T>(string name) => (T)rec.GetType().GetField(name).GetValue(rec);

    void Popup()
    {
        var pc = Field<RemotePc>("Pc");
        ulong id = pc.Body.GetInstanceId();
        layer.ProxyTrophy = obj => obj == User ? 123 : null;
        var t = layer.PopupTargetOf(id, (c, p) => "img");
        Check(t is { } x && x.ObjectId == User && x.Target.Trophy == 123, $"popup trophy {t?.Target.Trophy}, the proxy's sum is 123");
        layer.ProxyTrophy = obj => null;
        t = layer.PopupTargetOf(id, (c, p) => "img");
        Check(t is { } y && y.Target.Trophy == 0, $"popup trophy without a proxy {t?.Target.Trophy}");
        GD.Print($"remote close out: popup trophy {t?.Target.Trophy}");
    }

    static List<EffectInstance> PartsOn(Node n, List<EffectInstance> into = null)
    {
        into ??= new();
        foreach (var c in n.GetChildren())
        {
            if (c is EffectInstance e && GodotObject.IsInstanceValid(e) && !e.IsQueuedForDeletion()) into.Add(e);
            PartsOn(c, into);
        }
        return into;
    }

    void RideEffects()
    {
        var visual = Field<Node3D>("Visual");
        var viewer = EffectView.Client(visual.GlobalPosition);
        fx.ViewerOf = () => viewer;
        var before = PartsOn(visual).Count;
        int worldBefore = PartsOn(fx).Count;
        var played = new List<string>();
        layer.RideEffectsPlayed = (id, path) => played.Add(path);
        layer.OnRide(new ResponseRide(0, User, new RideOnAction(0, RideId, 5005, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        int on = PartsOn(visual).Count - before;
        GD.Print($"remote close out: ride on parts on the rider {on} (before {before}), world parts {PartsOn(fx).Count - worldBefore}, played [{string.Join(", ", played)}], children of fx {fx.GetChildCount()}");
        Check(on > 0, $"the ride-on effect made no part on the rider ({on}); world {PartsOn(fx).Count - worldBefore}");
        // the part follows the rider's model when it moves
        var part = PartsOn(visual).FirstOrDefault();
        if (part != null)
        {
            var at = part.GlobalPosition;
            visual.GlobalPosition += new Vector3(40, 0, 25);
            var after = part.GlobalPosition;
            Check(after.DistanceTo(at + new Vector3(40, 0, 25)) < 0.01f, $"the ride-on part stayed behind: {at} -> {after}");
        }
        // the ride off: its effect on the rider too
        int partsBeforeOff = PartsOn(visual).Count;
        layer.OnRide(new ResponseRide(1, User, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
        int off = PartsOn(visual).Count - partsBeforeOff;
        Check(off > 0, $"the ride-off effect made no part on the rider ({off})");
        GD.Print($"remote close out: ride off parts on the rider {off}");
    }

    /// <summary>PC::vfunc_77 (pc.cpp:1527-1535) for the target bar: every riding row of the data set, the mount's name (string
    /// table 0x31 of the row id) when it shows its name tag, else the PC's own; then the layer's bar on the first such row,
    /// kept through the ride on and the ride off.</summary>
    void TargetBarName()
    {
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        int rows = 0, shown = 0, first = 0;
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(e), out int id)) continue;
            RideData row;
            try { row = RideData.Load(packs, id); } catch (Exception) { continue; }
            rows++;
            string got = RemoteLayer.TargetNameOf("Own", row, tables);
            if (row.ShowRideeNameTag) { shown++; if (first == 0) first = id; Check(got == tables.StringTableText(0x31, id), $"riding {id}: name '{got}' is not its string table name"); }
            else Check(got == "Own", $"riding {id} (no name tag): name '{got}'");
        }
        GD.Print($"remote close out: target bar name over {rows} riding row(s), {shown} showing the mount's name");
        Check(rows > 0 && shown > 0, $"no riding row with a ridee name tag among {rows}");
        if (first == 0) return;
        var bar = new Ms2.Ui.Hud.UpperHpBarController();
        layer.TargetBarOf = () => bar;
        var a = bar.Track(User);
        const int Other = 77;
        var u = new FieldAddUser { ObjectId = Other, User = new UserBlock { Name = "Rider", CharacterId = 177, Gender = 1 } };
        u.Stats[0].Health = 100; u.Stats[2].Health = 100;
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        layer._Process(0);
        var b = bar.Track(Other);
        layer.OnRide(new ResponseRide(0, Other, new RideOnAction(0, first, 5077, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        Check(b.Name == tables.StringTableText(0x31, first), $"riding {first}: the bar shows '{b.Name}'");
        layer.OnRide(new ResponseRide(1, Other, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
        Check(b.Name == "Rider", $"after the ride off the bar shows '{b.Name}'");
        GD.Print($"remote close out: bar name on {first}: '{tables.StringTableText(0x31, first)}'");
    }

    /// <summary>The ridee's StateIdle (the same state class, ridee.cpp:365) plays key 1 (BATTLE_IDLE) of its action group 1001
    /// (Ridee::vfunc_57, ridee.cpp:605-609) when its emotion is set, else key 0 (IDLE; PCActionGroupCustom falls back to group
    /// 0, actioncontainer.cpp:335-345): the same sequence, so the ridee's emotion shows nothing, for every riding row.</summary>
    void RideeStand()
    {
        var x = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        string Names(string group, string type) => x.Root?.Elements("group").FirstOrDefault(g => (string)g.Attribute("groupID") == group)?
            .Elements("v").FirstOrDefault(v => (string)v.Attribute("type") == type)?.Attribute("names")?.Value;
        string idle = Names("1001", "IDLE") ?? Names("0", "IDLE"), battle = Names("1001", "BATTLE_IDLE") ?? Names("0", "BATTLE_IDLE");
        Check(idle != null && idle == battle, $"the ridee's stand '{idle}' differs from its battle stand '{battle}'");
        int rows = packs.List("Xml").Count(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase) && int.TryParse(Path.GetFileNameWithoutExtension(e), out _));
        GD.Print($"remote close out: ridee stand '{idle}' = battle stand '{battle}' for {rows} riding row(s)");
    }

    /// <summary>PCBase::vfunc_121 (pcbase.cpp:3367-3376) over every marker of a field with moving platforms: the ridee's touched
    /// entity is that marker, so the rider stands on the marker's top + 10 when the ridee was on the ground (else where the
    /// ridee was) and takes the ridee's anchor; a ridee on no marker changes nothing.</summary>
    void RideOffAnchor()
    {
        const int FieldId = 2000142;
        string xblock = FieldData.XBlockOf(packs, FieldId);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), xblock);
        var markers = new Ms2.Ui.BreakableObjects { Pick = _ => 0 };
        markers.AttachField(map.Entities);
        layer.OnRide(new ResponseRide(0, User, new RideOnAction(0, RideId, 5006, false, 0, 0, 0, 0), null, 0, 0, 0, 0, false));
        var ridee = Field<RemotePc>("Ridee");
        var rider = Field<RemotePc>("Pc");
        Check(ridee != null && rider != null, "no ridee after the ride on");
        if (ridee == null || rider == null) return;
        ridee.Platforms = markers;
        var hit = typeof(RemotePc).GetField("hitBreakable", Private);
        var n = 0;
        foreach (var m in markers.Sorted)
        {
            n++;
            foreach (bool ground in new[] { true, false })
            {
                var at = new Vector3(100 + n, 30, -200);
                rider.Body.Position = at;
                hit.SetValue(ridee, m.Name);
                ridee.Carry.Anchor(m.Name, m.Position);
                rider.Carry.Anchor("other", default);
                bool took = rider.TakeMarkerAnchor(ridee, ground);
                float top = (float)(m.Position.Z + m.Size.Z) + 10f;
                Check(took, $"marker {m.Name}: not taken");
                Check(rider.Carry.Id == m.Name, $"marker {m.Name}: the rider's anchor is '{rider.Carry.Id}'");
                var want = ground ? new Vector3(at.X, top, at.Z) : at;
                Check(rider.Body.Position.IsEqualApprox(want), $"marker {m.Name} ground {ground}: rider at {rider.Body.Position}, wanted {want}");
            }
        }
        hit.SetValue(ridee, null);
        var stay = new Vector3(5, 6, 7);
        rider.Body.Position = stay;
        rider.Carry.Anchor("other", default);
        Check(!rider.TakeMarkerAnchor(ridee, true) && rider.Body.Position == stay && rider.Carry.Id == "other", "a ridee on no marker changed the rider");
        Check(n > 0, "the field has no marker");
        // and through the layer's ride off: the ridee's marker is the rider's anchor afterwards
        var first = markers.Sorted[0];
        hit.SetValue(ridee, first.Name);
        ridee.Carry.Anchor(first.Name, first.Position);
        rider.Carry.Anchor("other", default);
        layer.OnRide(new ResponseRide(1, User, null, new RideOffAction(0, 0), 0, 0, 0, 0, false));
        Check(rider.Carry.Id == first.Name, $"after the ride off the rider's anchor is '{rider.Carry.Id}', not '{first.Name}'");
        GD.Print($"remote close out: ride off anchor over {n} marker(s) of {xblock}, ground and air");
    }

    /// <summary>StateDead::vfunc_4 (statedead.cpp:113-171) on a remote PC: with a PvP point the PC revives in place, the body stays
    /// shown, no tomb is made and MODEPVP_DEAD plays the entry of its PvP team; with no point on a field that has no auto revival the
    /// body hides, DEAD plays and the tomb stands.</summary>
    void PvpDeath()
    {
        var pc = Field<RemotePc>("Pc");
        var enter = typeof(RemoteLayer).GetMethod("EnterDead", Private, null, new[] { rec.GetType() }, null);
        var pvp = rec.GetType().GetField("Pvp");
        var death = Field<RemoteDeath>("Death");
        Check(enter != null && pvp != null, "RemoteLayer.EnterDead or Remote.Pvp is missing");
        if (enter == null || pvp == null || pc == null) return;
        int seen = 0;
        foreach (int team in new[] { 1, 2, 3 })
        {
            pvp.SetValue(rec, new Ms2.Ui.Skills.PvpInfo(10, (byte)team, 1));
            pc.SetBodyShown(true);
            enter.Invoke(layer, new[] { rec });
            Check(pc.Visual.Visible, $"team {team}: the body is hidden by a PvP death");
            Check(death.Tomb == null, $"team {team}: a PvP death made a tomb");
            var want = pc.Anims?.NameAt(ActionAnims.Act.ModePvpDead, team);
            Check(want == null || pc.Anim.CurrentAnimation == want, $"team {team}: plays '{pc.Anim.CurrentAnimation}', wanted '{want}'");
            if (want != null) seen++;
        }
        pvp.SetValue(rec, new Ms2.Ui.Skills.PvpInfo(0, 1, 1));
        enter.Invoke(layer, new[] { rec });
        Check(!pc.Visual.Visible, "a death with no PvP point and no auto revival field left the body shown");
        Check(death.Tomb != null && GodotObject.IsInstanceValid(death.Tomb), "a death with no PvP point made no tomb");
        GD.Print($"remote close out: pvp death entries resolved for {seen}/3 teams");
    }

    /// <summary>The own target of OnUserBattle (the portrait PC): battle on puts the weapons in the hands, the face on its battle
    /// rest and plays Attack_Idle_A; battle off sheathes them, rests the face on "default" and plays Idle_A again.</summary>
    static void TextNodes(Node n, List<Ui.TextNode> into)
    {
        if (n is Ui.TextNode t) { into.Add(t); return; }
        foreach (var c in n.GetChildren()) TextNodes(c, into);
    }

    /// <summary>
    /// A viewport scale change redraws the built glyphs (GFxManager::ResizeMovies, GFxMovie::vfunc_7, gfxmovie.cpp:146: the glyph
    /// cache takes every glyph at the new screen size): an own name tag built at one window and resized to another has the
    /// glyph rasters (font size, label scale, shadow) of a tag built at that window; the round trip returns to the first;
    /// the first window's rasters were not the new window's (so the compare is not empty). The head bar clip has no text.
    /// </summary>
    /// <summary>The npc's tag takes the maid's title the field holds when the tag is first drawn (UIHudEntity::vfunc_15 -> vfunc_5,
    /// setData with CNpc::GetTitle); a maid change after that shows only once the entity is dirty again: UserMaid mode 4 for the npc
    /// (maidmanager.cpp:162-178, FUN_140f48d80) or coming back into range and view (uihudentity.cpp:126-134, 380-399).</summary>
    void MaidTagRetitle()
    {
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        string title = "first";
        tags.MaidTitle = (uid, function) => uid == 7 ? title : function;
        string own = "";
        tags.MaidName = (uid, name) => uid == 7 && own.Length > 0 ? own : name;
        var row = new Ms2.Formats.World.NpcRow { Id = 1, Name = "Maid", Nametag = true, Function = "Fn" };
        Node3D Npc(string name, long uid)
        {
            var root = new Node3D { Name = name }; var visual = new Node3D { Name = "V" };
            visual.AddChild(new Node3D { Name = "Model" });
            AddChild(root); root.AddChild(visual);
            tags.AddNpc(root, visual, row, maidUid: uid);
            return root;
        }
        var a = Npc("MaidA", 7);
        var plain = Npc("Plain", 0);
        Check(tags.ShownName(a) == "Maid", $"the tag of a maid without an own name says '{tags.ShownName(a)}', want the npc's");
        title = "second"; own = "Mia";   // the maid's record changed before the tag was ever drawn
        Check(tags.ShownGuild(a) == "first", $"the tag built with '{tags.ShownGuild(a)}', want the title the maid had when it was added");
        tags.TitleOnShow(a);
        Check(tags.ShownGuild(a) == "second", $"the first drawn frame shows '{tags.ShownGuild(a)}', want the maid's title then");
        Check(tags.ShownName(a) == "Mia", $"the first drawn frame names '{tags.ShownName(a)}', want the maid's own name (CNpc::GetName)");
        Check(tags.ShownName(plain) == "Maid", $"an npc with no maid is named '{tags.ShownName(plain)}'");
        title = "third";   // the maid's record changed after the first drawn frame, no dirty mark yet
        int reads = tags.TitleReads;
        for (int f = 0; f < 3; f++) tags.OnDrawn(a, true);
        Check(tags.TitleReads == reads, $"{tags.TitleReads - reads} title read(s) over 3 drawn frames of a clean tag, want none");
        Check(tags.ShownGuild(a) == "second", $"a clean tag retitled to '{tags.ShownGuild(a)}'");
        tags.MarkNpcDirty(a);   // UserMaid mode 4 for the npc
        tags.OnDrawn(a, true);
        Check(tags.ShownGuild(a) == "third", $"after UserMaid mode 4 the tag shows '{tags.ShownGuild(a)}', want 'third'");
        Check(tags.TitleReads == reads + 1, $"{tags.TitleReads - reads} title read(s) for one dirty mark, want 1");
        title = "fourth";
        tags.OnDrawn(a, false);   // back into range / view after being out of it
        Check(tags.ShownGuild(a) == "fourth", $"coming back into view shows '{tags.ShownGuild(a)}', want 'fourth'");
        tags.MarkNpcDirty(plain);
        tags.OnDrawn(plain, false);
        Check(tags.TitleReads == reads + 2, "an npc with no maid read a title");
        tags.TitleOnShow(plain);
        Check(tags.ShownGuild(plain) == "Fn", $"an npc with no maid shows '{tags.ShownGuild(plain)}', want its function name");
        var all = (IDictionary)typeof(LiveNameTags).GetField("tags", Private).GetValue(tags);
        foreach (var t in all.Values)
            Kinds("an npc tag", (Node)t.GetType().GetField("Node").GetValue(t));
    }

    /// <summary>Every text field under the node is plain and takes a new scale in place: RescaleTree keeps none.</summary>
    void Kinds(string what, Node node)
    {
        var list = new List<Ui.TextNode>();
        TextNodes(node, list);
        int odd = list.Count(t => t.Readable || t.HasSizedRuns || t.HasImages);
        Check(list.Count > 0 && odd == 0, $"{what}: {odd} of {list.Count} text fields are readability text, sized runs or images");
        Check(Ui.TextNode.RescaleTree(node, 1.5) == 0, $"{what}: a text field kept its raster on a scale change");
        Ui.TextNode.RescaleTree(node, 1 / 1.5);
        GD.Print($"remote close out: {what}: {list.Count} text field(s), all plain, all rescale in place");
    }

    void GlyphRescale()
    {
        var constants = Ms2.Ui.FeatureElements.Constants(packs);
        var ui = new Ui.UiAssets(packs);
        (string, int, float, float, bool)[] Look(Ui.PlayerNameTag tag)
        {
            var list = new List<Ui.TextNode>();
            TextNodes(tag, list);
            return list.Select(t => (t.Label.Text, t.Label.LabelSettings.FontSize, t.Label.Scale.X, t.ScreenScale, t.Shadow != null)).ToArray();
        }
        Ui.PlayerNameTag Make(Vector2 window)
        {
            var tag = new Ui.PlayerNameTag(ui, constants, "Me Name", window);
            AddChild(tag);
            tag.SetGuild("Guild");
            return tag;
        }
        var w1 = new Vector2(1280, 720);
        var small = Make(w1);
        var before = Look(small);
        Check(before.Length >= 2, $"the own tag has {before.Length} text fields");
        foreach (var w in new[] { new Vector2(1920, 1080), new Vector2(3840, 2160), new Vector2(1000, 560) })
        {
            var fresh = Look(Make(w));
            small.Resize(w);
            var now = Look(small);
            Check(now.SequenceEqual(fresh), $"resized to {w}: {string.Join(" | ", now)}  vs built there: {string.Join(" | ", fresh)}");
            Check(!before.SequenceEqual(fresh) || w == w1, $"the rasters at {w} are the same as at {w1}: the check proves nothing");
        }
        // the kinds of field the client's glyph cache redraws that a field here keeps only scaled (readability text, sized runs,
        // images: TextNode.Rescale): none is on the own tag or the npc tag, so a resize redraws every glyph either shows
        Kinds("the own tag", small);
        small.Resize(w1);
        Check(Look(small).SequenceEqual(before), "a round trip does not return to the first window's rasters");
        var bar = new Ui.UiMovie(ui, "uihpbar").BuildClass("hpbar_entity_HPBar", 1);
        var barText = new List<Ui.TextNode>();
        if (bar != null) TextNodes(bar, barText);
        Check(bar != null && barText.Count == 0, $"the head bar clip has {barText.Count} text fields (a bar would need its glyphs redrawn)");
        GD.Print($"remote close out: glyph redraw, {before.Length} text fields, 3 windows");
    }

    /// <summary>Whole list: every sequence kf of the male and female bodies (the companion xml keys appended, as the body plays them),
    /// the keys that start with "emo_" and are longer than 4 (PCBase::TextKeyEvent, pcbase.cpp:1032-1039), and the stands the portrait
    /// plays (Idle_A and Attack_Idle_A behind every weapon prefix): a stand with such a key feeds the portrait face when it plays.</summary>
    void BodyEmoKeys(ModelBuilder builder)
    {
        foreach (string dir in new[] { "male", "female" })
        {
            var anims = ActionAnims.Body(packs, builder, null, null, dir);
            string head = dir + "/";
            int seqs = 0, withEmo = 0, emoKeys = 0, stands = 0, standsEmo = 0, bad = 0;
            var emoNames = new List<string>(); var standNames = new List<string>();
            foreach (string e in packs.List(ModelBuilder.ModelArchive).Where(e => e.StartsWith(head, StringComparison.OrdinalIgnoreCase) && e.EndsWith(".kf", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(e);
                if (name.Contains('/')) continue;
                var kf = anims.KfOf(name);
                if (kf == null) { bad++; continue; }
                seqs++;
                int n = kf.TextKeys.Count(k => k.text != null && k.text.Length > 4 && k.text.StartsWith("emo_", StringComparison.Ordinal));
                if (n > 0) { withEmo++; emoKeys += n; emoNames.Add(name); }
                bool stand = name.Equals("idle_a", StringComparison.OrdinalIgnoreCase) || name.EndsWith("attack_idle_a", StringComparison.OrdinalIgnoreCase);
                if (stand) { stands++; if (n > 0) { standsEmo++; standNames.Add(name); } }
            }
            Check(seqs > 0 && bad == 0, $"{dir}: {seqs} sequence kf(s) read, {bad} unreadable");
            GD.Print($"remote close out: {dir} body {seqs} sequence kf(s), {withEmo} with emo_ keys ({emoKeys} keys){(emoNames.Count > 0 ? ": " + string.Join(",", emoNames.Take(12)) : "")}; stands {stands}, {standsEmo} with emo_ keys: {string.Join(",", standNames)}");
        }
    }

    void PortraitBattle()
    {
        var pv = Ui.PortraitView.Create(packs, Settings.NifXml);
        Check(pv != null, "no portrait view");
        if (pv == null) return;
        AddChild(pv);
        Check(!pv.InBattle && pv.Playing == "idle" && !pv.WeaponsHeld && pv.FaceRestName == "default", $"portrait at rest: {pv.Playing}, weapons {pv.WeaponsHeld}, face {pv.FaceRestName}");
        var kfField = typeof(Ui.PortraitView).GetField("playingKf", Private);
        Check(kfField.GetValue(pv) != null, "portrait at rest: the idle stand has no kf (idle_a.kf's keys are not read)");
        pv.SetBattle(true);
        Check(pv.InBattle && pv.Playing.EndsWith("attack_idle_a", StringComparison.Ordinal), $"portrait in battle plays '{pv.Playing}'");
        Check(pv.WeaponsHeld, "portrait in battle: the weapons are not in the hands");
        Check(pv.FaceRestName == "defaultBattle", $"portrait in battle: the face rests on '{pv.FaceRestName}'");
        pv.SetBattle(false);
        Check(kfField.GetValue(pv) != null, "portrait out of battle: the idle stand has no kf (idle_a.kf's keys are not read)");
        Check(!pv.InBattle && pv.Playing == "idle" && !pv.WeaponsHeld && pv.FaceRestName == "default", $"portrait out of battle: {pv.Playing}, weapons {pv.WeaponsHeld}, face {pv.FaceRestName}");
        GD.Print("remote close out: portrait battle on and off");
    }

    /// <summary>
    /// The portrait's emo_ feed changes the face (PCBase::TextKeyEvent, pcbase.cpp:1032-1039): a sequence with a key the face's group
    /// holds plays that face when the key is crossed, once per pass (the face put back to rest is not played again by the frames
    /// after the key), again from the start when the sequence is played again (PlayAnimation throws its keys from 0).
    /// </summary>
    void PortraitFaceKeys()
    {
        var pv = Ui.PortraitView.Create(packs, Settings.NifXml);
        if (pv == null) return;
        AddChild(pv);
        var anim = (AnimationPlayer)typeof(Ui.PortraitView).GetField("anim", Private).GetValue(pv);
        var rest = (Ms2Godot.Look.FaceRest)typeof(Ui.PortraitView).GetField("faceRest", Private).GetValue(pv);
        var seqs = (ActionAnims)typeof(Ui.PortraitView).GetField("anims", Private).GetValue(pv);
        var read = (TextKeyReader)typeof(Ui.PortraitView).GetField("keyRead", Private).GetValue(pv);
        var playKey = typeof(Ui.PortraitView).GetMethod("PlayKey", Private);
        Check(anim != null && rest?.Face != null && seqs != null, "portrait without its player, face or sequences");
        if (anim == null || rest?.Face == null || seqs == null) return;
        string seq = null, name = null;
        foreach (var cand in new[] { "bore_a", "bore_b", "bore_c", "dead_a", "emotion_angry_a", "emotion_smile_a" })
        {
            if (seqs.Sequence(cand) is not { } key) continue;
            foreach (var (_, text) in seqs.Kf[key].TextKeys)
                if (text.Length > 4 && text.StartsWith("emo_", StringComparison.Ordinal) && rest.Face.Group?.Find(text[4..]) != null) { seq = key; name = text[4..]; break; }
            if (seq != null) break;
        }
        Check(seq != null, "no body sequence of the candidates has an emo_ key the portrait's face holds");
        if (seq == null) return;
        for (int pass = 0; pass < 2; pass++)
        {
            playKey.Invoke(pv, new object[] { seq, null });
            Check(read.Mark == TextKeyPass.FromStart, $"pass {pass}: the key read did not restart with the sequence");
            rest.Face.ToRest(true, (long)Time.GetTicksMsec());
            int fires = 0;
            double length = anim.GetAnimation(seq).Length;
            for (double t = 0; t < length - 0.05; t += 1 / 60.0)
            {
                anim.Advance(1 / 60.0);
                pv._Process(1 / 60.0);
                if (rest.Face.Current == name) { fires++; rest.Face.ToRest(true, (long)Time.GetTicksMsec()); }
            }
            Check(fires >= 1, $"pass {pass}: '{seq}' never played its face '{name}'");
            int keys = seqs.Kf[seq].TextKeys.Count(k => k.text == "emo_" + name);
            Check(fires == keys, $"pass {pass}: '{seq}' played '{name}' {fires} time(s), want once per key ({keys})");
        }
        GD.Print($"remote close out: portrait '{seq}' plays its face '{name}' once per key, again after the sequence is played again");
        pv.QueueFree();
    }

    /// <summary>The 0 B/frame check of the portrait's per-frame work (godot-csharp-perf): after a warm-up, PortraitView._Process (the
    /// camera and the emo_ key feed) and the face rest's _Process over 600 frames of the stand, at rest and in battle; the bytes the
    /// calls allocate on this thread, average and worst frame.</summary>
    void PortraitAllocation()
    {
        var pv = Ui.PortraitView.Create(packs, Settings.NifXml);
        if (pv == null) return;
        AddChild(pv);
        var anim = (AnimationPlayer)typeof(Ui.PortraitView).GetField("anim", Private).GetValue(pv);
        var rest = (Node)typeof(Ui.PortraitView).GetField("faceRest", Private).GetValue(pv);
        Check(anim != null && rest != null, "portrait without its player or face rest");
        if (anim == null || rest == null) return;
        foreach (int mode in new[] { 0, 1, 2 })
        {
            bool battle = mode > 0;
            pv.SetBattle(battle);
            if (mode == 2)
            {
                // a stand that throws emo_ keys (the ballet weapon prefix's battle stand): the feed's pass runs each frame
                var seqs = (ActionAnims)typeof(Ui.PortraitView).GetField("anims", Private).GetValue(pv);
                string key = seqs.Sequence("ballet01_attack_idle_a");
                Check(key != null, "no ballet01_attack_idle_a stand");
                GD.Print("remote close out: ballet01_attack_idle_a keys " + string.Join(";", seqs.Kf[key].TextKeys.Select(k => $"{k.time:F2}={k.text}")));
                typeof(Ui.PortraitView).GetMethod("PlayKey", Private).Invoke(pv, new object[] { key, null });
            }
            for (int i = 0; i < 120; i++) { anim.Advance(1 / 60.0); pv._Process(1 / 60.0); rest._Process(1 / 60.0); }
            long total = 0, worst = 0; const int frames = 600;
            for (int i = 0; i < frames; i++)
            {
                anim.Advance(1 / 60.0);
                long a = GC.GetAllocatedBytesForCurrentThread();
                pv._Process(1 / 60.0);
                rest._Process(1 / 60.0);
                long d = GC.GetAllocatedBytesForCurrentThread() - a;
                total += d; if (d > worst) worst = d;
            }
            GD.Print($"remote close out: portrait {(mode == 0 ? "rest" : mode == 1 ? "battle" : "emo_ stand")} stance '{pv.Playing}' {total / (double)frames:F1} B/frame over {frames} frames, worst {worst} B");
            if (mode == 2)
            {
                // the feed's read mark moved over the stand's keys; the face stays on its rest (the stand's emotion
                // 'Ballet01_Attack_Idle_A' is not one FaceEmotion.Play finds on the portrait's face)
                var read = (Ms2.Net.Replay.TextKeyReader)typeof(Ui.PortraitView).GetField("keyRead", Private).GetValue(pv);
                Check(read.Mark > 0, "the emo_ stand's keys were not read by the portrait");
            }
            Check(total == 0, $"portrait {(mode == 0 ? "rest" : mode == 1 ? "battle" : "emo_ stand")}: {total} B over {frames} frames (worst frame {worst} B)");
        }
        pv.QueueFree();
    }
}
