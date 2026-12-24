using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// A trial of a phone HUD with less on it, pictures only (<c>--part lean</c>, <c>--boss NPC</c> for a fight): the same scene with
/// everything, with the short form and with its menu open. Everything the short form does is done here, from outside: nothing of
/// it is in the client. Prints a box for each thing on the screen, for the script that checks the pictures.
/// </summary>
public partial class TouchHudDriver
{
    /// <summary>The attack is the large button: it stays when the skills fade. Two rings: jump and two skills, the dodge and four.</summary>
    static readonly TouchPlace[] LeanPlaces =
    {
        LeanAt(TouchButton.Attack, 0f, 0f, 15f),
        LeanAt(TouchButton.Jump, 178f, 14.6f, 10f), LeanAt(TouchButton.Slot1, 133f, 14.6f, 10f), LeanAt(TouchButton.Slot2, 88f, 14.6f, 10f),
        LeanAt(TouchButton.Dash, 178f, 25.8f, 10f), LeanAt(TouchButton.Slot3, 153f, 25.8f, 10f), LeanAt(TouchButton.Slot4, 128f, 25.8f, 10f),
        LeanAt(TouchButton.Slot5, 103f, 25.8f, 10f), LeanAt(TouchButton.Slot6, 78f, 25.8f, 10f),
        LeanAt(TouchButton.Interact, 178f, 37f, 10f), LeanAt(TouchButton.Item2, 145f, 36.2f, 8.4f), LeanAt(TouchButton.Cancel, 120f, 47f, 10f),
    };
    static readonly TouchButton[] LeanSkills = { TouchButton.Slot1, TouchButton.Slot2, TouchButton.Slot3, TouchButton.Slot4, TouchButton.Slot5, TouchButton.Slot6, TouchButton.Dash, TouchButton.Item2 };
    static readonly TouchButton[] LeanGone = { TouchButton.Slot7, TouchButton.Slot8, TouchButton.NextTarget, TouchButton.Page, TouchButton.Item1 };
    /// <summary>What a closed menu hides, by the movie's type.</summary>
    static readonly HashSet<string> LeanInMenu = new() { "UpperHudDialog", "NoticeDialog", "LevelUpPackageWidget" };
    /// <summary>Drawn by the other short forms: not from this scene.</summary>
    static readonly HashSet<string> LeanOther = new() { "QuestGuideDialog", "MessengerDialog", "GroupMessengerBrowser", "PartyDialog" };
    const float LeanMapW = 268f, LeanMapH = 180f, LeanMapBar = 30f, LeanFade = .28f;
    const int LeanColumns = 3, LeanPages = 4;

    static TouchPlace LeanAt(TouchButton b, float degrees, float radius, float size)
    {
        float a = degrees * MathF.PI / 180f;
        return new(b, -MathF.Cos(a) * radius, MathF.Sin(a) * radius, size);
    }

    public int Boss;            // the npc of the fight
    bool lean, leanMenu, leanFight;
    int leanResolved = -1;
    NpcLayer leanNpcs;
    TouchLayout leanFar;        // the faded skills' own layout
    TouchView leanView;
    TouchPaint leanDots;
    readonly Dictionary<AsDisplayObject, bool> leanHidden = new();

    void LeanFrame(double delta)
    {
        leanNpcs?.Process((float)delta);
        if (!lean) return;
        if (layout.Resolved != leanResolved)
        {
            LeanResolve(layout);
            leanResolved = layout.Resolved;
            if (leanFar == null)
            {
                leanFar = new TouchLayout();
                var view = (TouchView)Get("touchView");
                view.GetParent().AddChild(leanView = new TouchView(leanFar, (TouchReader)Get("touchReader"), (TouchSlot[])Get("touchSlots"), (UiAssets)Get("assets")) { Modulate = new Color(1f, 1f, 1f, LeanFade) });
                view.GetParent().AddChild(leanDots = new TouchPaint("LeanDots", DrawLeanDots));
            }
            LeanResolve(leanFar);
        }
        var near = (TouchView)Get("touchView");
        foreach (var b in LeanGone) layout.Show(b, false);
        foreach (var b in LeanSkills)
        {
            bool has = b switch { TouchButton.Dash => near.DashSlot >= 0, TouchButton.Item2 => near.ItemSlot[1] >= 0, _ => true };
            layout.Show(b, has && leanFight);
            leanFar.Show(b, has && !leanFight);
        }
        layout.Show(TouchButton.Interact, !leanFight);
        near.InteractText = leanFight ? "" : "Talk";
        (leanView.DashSlot, leanView.ItemSlot[1], leanView.Camera) = (near.DashSlot, near.ItemSlot[1], near.Camera);
        leanView.SlotVersion = near.SlotVersion;
        leanView.Sync();
        leanDots.Visible = leanFight;

        foreach (var m in AllMovies(GetTree().Root))
        {
            string type = m.Host?.Controller?.TypeName;
            if (type == null || m.View == null) continue;
            if (LeanOther.Contains(type)) m.View.Visible = false;
            else if (LeanInMenu.Contains(type)) m.View.Visible = leanMenu;
        }
        LeanMenuIcons();
        LeanMinimap();
        LeanBuffRow();
    }

    void LeanResolve(TouchLayout l)
    {
        var insets = (Vector4)Get("touchInsets");
        l.Resolve(layout.Width, layout.Height, (float)Get("touchDpi"), Settings.TouchSize, Settings.TouchLeftHanded, insets.X, insets.Y, insets.Z, insets.W,
            (TouchFloor)Get("touchFloor"), LeanPlaces);
    }

    IEnumerable<MovieDialog> AllMovies(Node n)
    {
        foreach (var k in n.GetChildren())
        {
            if (k is MovieDialog m) yield return m;
            foreach (var d in AllMovies(k)) yield return d;
        }
    }

    void LeanShow(AsDisplayObject o, bool on)
    {
        if (!leanHidden.ContainsKey(o)) leanHidden[o] = o.IsVisible;
        bool want = on && leanHidden[o];
        if (o.IsVisible != want) o.IsVisible = want;
    }

    /// <summary>The menu folds to its own icon, the outermost of the bottom row.</summary>
    void LeanMenuIcons()
    {
        if (Get("gameMenuMovie") is not MovieDialog { Host.Entity: AsContainer e }) return;
        foreach (var k in e.Children)
        {
            if (k == null) continue;
            if (k.InstanceName != "m_menus") { LeanShow(k, leanMenu); continue; }
            var icons = ((AsContainer)k).Children.Where(i => i is AsContainer c && c.Children.Any(b => b?.InstanceName == "m_button")).ToList();
            var outer = icons.Where(i => leanHidden.TryGetValue(i, out bool v) ? v : i.IsVisible).OrderByDescending(i => i.Matrix.D == 0 ? 0 : LeanHome(i).Y).ThenByDescending(i => LeanHome(i).X).First();
            foreach (var i in ((AsContainer)k).Children) if (i != null && i != outer) LeanShow(i, leanMenu);
        }
    }

    readonly Dictionary<AsDisplayObject, Vector2> leanHomes = new();
    Vector2 LeanHome(AsDisplayObject i) => leanHomes.TryGetValue(i, out var at) ? at : leanHomes[i] = MenuHomeOf(i);
    Vector2 MenuHomeOf(AsDisplayObject i)
    {
        // where the script has it, not where the places put it
        foreach (var n in (System.Collections.IList)Get("touchNudges"))
        {
            var t = n.GetType();
            if (t.GetField("Object")!.GetValue(n) == i) return new Vector2((float)(double)t.GetField("HomeX")!.GetValue(n)!, (float)(double)t.GetField("HomeY")!.GetValue(n)!);
        }
        return new Vector2((float)i.Matrix.Tx, (float)i.Matrix.Ty);
    }

    bool leanMapSet;

    /// <summary>The original map at a smaller size of its own, its bar only with the menu.</summary>
    void LeanMinimap()
    {
        if (Get("minimap") is not MovieDialog { Host.Entity: AsContainer e } m) return;
        if (!leanMapSet)
        {
            leanMapSet = true;
            foreach (var k in e.Children) if (k != null) Say($"map child {k.InstanceName ?? "-"} {k.Class.Name} {(k.IsVisible ? "" : "hidden ")}{OnScreen(m, k)}");
            m.Host.Invoke("setSize", (double)LeanMapW, (double)(LeanMapH + LeanMapBar));
            m.Host.Invoke("validateNow");
            m.Host.Invoke("onPlayersHide", (object)null);    // the row of the party's pictures over the map
        }
        foreach (var k in e.Children)
        {
            if (k == null) continue;
            if (k.InstanceName is "m_players" or "m_resize" or "m_controller" or "m_sliderani") LeanShow(k, false);
            else if (k.InstanceName != "m_maxpanel") LeanShow(k, leanMenu);
            else HideTexts((AsContainer)k);
        }
        if (m.Player?.HostLoader is { } loader)
        {
            var t = loader.Matrix;
            double y = leanMenu || TouchPanel(e) is not { } panel ? 0.0 : -panel.Matrix.Ty;
            if (t.Ty == y) return;
            t.Ty = y;
            loader.Matrix = t;
            loader.ScriptMoved();
        }
    }

    static AsDisplayObject TouchPanel(AsContainer map) => map.Children.FirstOrDefault(k => k?.InstanceName == "m_maxpanel");

    /// <summary>The names of the places are for the large map.</summary>
    static void HideTexts(AsContainer c)
    {
        foreach (var k in c.Children)
            if (k is AsTextField t) { if (t.IsVisible) t.IsVisible = false; }
            else if (k is AsContainer inner) HideTexts(inner);
    }

    /// <summary>At most five beside the globe, three in a row: harmful ones above, then the others with a count of the rest.</summary>
    void LeanBuffRow()
    {
        if (Get("playerInfo") is not MainPlayerInfoController { BuffStrip.Root.Parent: { } clip, Effects: { } effects } || Get("playerInfoMovie") is not MovieDialog m) return;
        float icon = LeanBuffIcon, unit = Mathf.Abs(m.View.GetGlobalTransformWithCanvas().Scale.X), step = icon * 42f / BuffIcon.Size;
        var globe = PlaceBox(TouchHudPart.StatBar);
        if (globe.Size.X <= 0f) return;
        float right = globe.Position.X - 6f * unit, top = Mathf.Round(globe.GetCenter().Y - step);
        for (int side = 0; side < 2; side++)
        {
            leanBuffs[side] = new Vector2(Mathf.Round(right - icon), Mathf.Round(top + side * step));
            var at = m.View.GetGlobalTransformWithCanvas().AffineInverse() * leanBuffs[side];
            var (x, y) = clip.GlobalToLocal(at.X, at.Y);
            effects.PlaceStrip(side == 0, new BuffRowPlace(Math.Round(x, 2), Math.Round(y, 2), icon / (BuffIcon.Size * unit), 1.7f * layout.PxPerMm / unit, LeanColumns, leanFight ? 1 : 2, true));
        }
    }

    readonly Vector2[] leanBuffs = new Vector2[2];

    float LeanBuffIcon => Mathf.Round(4.6f * layout.PxPerMm);

    /// <summary>A dot for each page of the ring, outside its middle.</summary>
    void DrawLeanDots()
    {
        float mm = layout.PxPerMm * layout.Scale;
        for (int i = 0; i < LeanPages; i++)
        {
            float a = Mathf.DegToRad(108f - (i - (LeanPages - 1) * .5f) * 4.2f);
            var at = new Vector2(layout.PivotPxX - MathF.Cos(a) * 32.6f * mm, layout.PivotPxY - MathF.Sin(a) * 32.6f * mm);
            leanDots.DrawCircle(at, .8f * mm, new Color(0f, 0f, 0f, .6f));
            leanDots.DrawCircle(at, .55f * mm, i == 0 ? new Color(1f, .84f, .38f) : new Color(.92f, .88f, .76f, .55f));
        }
    }

    void LeanBoxes(string when)
    {
        void Box(string name, Rect2 r, bool touch = false) { if (r.Size.X > 0f && r.Size.Y > 0f) Say($"box {when} {name} {r.Position.X:0.0} {r.Position.Y:0.0} {r.Size.X:0.0} {r.Size.Y:0.0}{(touch ? " touch" : "")}"); }
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
            if (layout.Shown(b) || lean && leanFar.Shown(b))
                Box($"{b}{(layout.Shown(b) ? "" : "-faded")}", new Rect2(layout.X(b) - layout.Radius(b), layout.Y(b) - layout.Radius(b), 2f * layout.Radius(b), 2f * layout.Radius(b)), true);
        foreach (var m in Movies(GetTree().Root)) Box($"movie-{m.Host.Controller.TypeName}-{m.TouchLayer}", OnScreen(m, (AsDisplayObject)m.Host.Entity));
        foreach (var p in Parts) if (MovieDialog.IsViewShown(PartMovie(p))) Box($"part-{p}", PlaceBox(p));
        for (int side = 0; lean && side < 2; side++)
            if (side == 1 || leanFight)
                {
                // without harmful ones the others have both rows
                float step = LeanBuffIcon * 42f / BuffIcon.Size, up = leanFight ? 0f : step;
                Box(side == 0 ? "harmful" : "buffs", new Rect2(leanBuffs[side] - new Vector2((LeanColumns - 1) * step, up), new Vector2((LeanColumns - 1) * step + LeanBuffIcon, up + LeanBuffIcon)));
            }
        Box("part-MenuRow", PlaceBox(TouchHudPart.MenuRow), true);
        if (Get("gameMenuMovie") is MovieDialog { Host.Entity: AsContainer e } g)
        {
            int n = 0;
            foreach (var i in (System.Collections.IList)Get("touchNudges"))
                if (i.GetType().GetField("Cell")!.GetValue(i) is Rect2 { Size.X: > 0f } cell && ((AsDisplayObject)i.GetType().GetField("Object")!.GetValue(i))!.EffectivelyVisible) Box($"icon-{++n}", cell, true);
            foreach (var k in e.Children) if (k is { IsVisible: true } && k.InstanceName != "m_menus") Box($"menu-{k.InstanceName ?? "-"}", OnScreen(g, k));
        }
        if (Get("minimap") is MovieDialog { Host.Entity: AsContainer map } mm)
            foreach (var k in map.Children) if (k is { IsVisible: true }) Box($"map-{k.InstanceName ?? "-"}", OnScreen(mm, k));
    }

    void LeanBoss()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var row = table.Find(Boss);
        Check(row is { IsBoss: true }, $"npc {Boss} is no boss of this data");
        var player = (Player)Get("touchPlayer");
        var at = player.GlobalPosition;
        var cam = GetViewport().GetCamera3D();
        var ahead = at - cam.GlobalPosition;
        ahead.Y = 0f;
        ahead = ahead.Normalized();
        var spot = at + ahead * 420f + ahead.Cross(Vector3.Up) * 160f;
        var holder = new Node3D { Name = "LeanBoss" };
        player.GetParent().AddChild(holder);
        leanNpcs = new NpcLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), table, holder) { TargetBar = () => hud.TargetBar };
        var n = new Ms2.Net.Packets.FieldAddNpc { ObjectId = 77001, NpcId = Boss, Position = new System.Numerics.Vector3(spot.X, -spot.Z, spot.Y),
            Rotation = new System.Numerics.Vector3(0f, 0f, Mathf.RadToDeg(MathF.Atan2(-ahead.X, -ahead.Z))) };
        n.Stats[0].Health = 12_000_000; n.Stats[1].Health = 12_000_000; n.Stats[2].Health = 7_400_000;
        leanNpcs.Add(new Ms2.Net.Replay.NpcAddedEvent(0, n));
        player.SetBattleStance(true, 9999f);
        Say($"boss {Boss} at {spot}, the player at {at}");
        var bar = hud.TargetBar.Track(77001);
        (bar.IsNpc, bar.NpcClass, bar.Tag4, bar.IsBoss) = (true, row.Class, true, true);
        (bar.Hp, bar.MaxHp, bar.PrevHp, bar.Name, bar.Level, bar.Race) = (7_400_000, 12_000_000, 12_000_000, "Balrog", 60, 2);
        hud.TargetBar.Hit(bar, hud.TargetBar.LocalTargetId);
    }

    IEnumerator<int> Lean()
    {
        ProcessPriority = 100;      // after the HUD
        string at = Boss != 0 ? "boss" : "town";
        leanFight = Boss != 0;
        Buffs(leanFight ? 5 : 3, leanFight ? 3 : 0);
        for (int i = 1; i <= 12; i++) HudScene.ChatLog.AddSystemLine($"Line {i} of the chat log, long enough to fill a row of the window", 0);
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();
        if (leanFight) LeanBoss();
        yield return Settle(5000);
        if (leanFight) Cast();
        yield return 60;
        LeanBoxes($"{at}-full");
        Shot($"lean-{at}-full");
        yield return 1;
        lean = true;
        yield return Settle(4000);
        if (leanFight) Cast();
        yield return 60;
        LeanBoxes(at);
        Shot($"lean-{at}");
        yield return 1;
        if (leanFight) yield break;
        leanMenu = true;
        yield return Settle(3000);
        LeanBoxes("menu");
        Shot("lean-menu");
        yield return 1;
    }
}
