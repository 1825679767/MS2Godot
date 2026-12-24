using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/item_drag.tscn) of the drags of a worn part on a real dressed body (ItemPartDrag over EquipApplier):
/// <list type="bullet">
/// <item>a hat that sits on the hair (11300000), dragged: the redrawn hat's root is at the point of the hair under the moved place,
/// and a second body dressed with the dragged item draws the hat at the same vertices;</item>
/// <item>a hat with turn limits (11300002), turned by both buttons: its angles stay in the limits, its mesh turns, and the second
/// body draws the same;</item>
/// <item>the meshes a mark takes are the hat's;</item>
/// <item>the six hairs with loose pony parts: the control map of the hair is there and lets a part be put somewhere, the dragged
/// part's root is at the point of the hair, the second part follows on the other side, a size and a preset are drawn, and a
/// second body dressed with the dragged hair draws the parts at the same places;</item>
/// <item>a hat dragged onto a pony tail or off it leaves the tail as it is until the item's update;</item>
/// <item>a makeup: the face's skin gives the place under the cursor and the drawn decal has the dragged values, on the second
/// body too.</item>
/// </list>
/// The screen here is a plain view along +y in the skeleton's space, ten pixels a unit.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
/// </summary>
public partial class ItemDragCheck : Node3D
{
    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"item drag: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>One dressed body, worn by hand.</summary>
    sealed class Body : IBeautyAvatar
    {
        public Node3D Visual;
        public EquipApplier Equip;
        public List<EquipItem> Items;
        public IReadOnlyList<EquipItem> Worn => Items;
        public EquipItem Clone(EquipItem i) => i.Clone();
        void IBeautyAvatar.Equip(EquipItem i) { Items = Items.Where(w => w.Uid != i.Uid && w.Slot != i.Slot).Append(i).ToList(); Equip.Reapply(Visual, Items); }
        void IBeautyAvatar.Reshape(EquipItem i) { Items = Items.Where(w => w.Uid != i.Uid).Append(i).ToList(); Equip.Reapply(Visual, Items, reshaped: true); }
        public void Unequip(EquipItem i) { Items = Items.Where(w => w.Uid != i.Uid).ToList(); Equip.Reapply(Visual, Items); }
        public bool IsRealItem(EquipItem i) => true;
        public int GetSkinColor(int n) => 0;
        public void SetSkinColor(int n, int c) { }
        public void SetSlotHidden(EquipSlot s, bool h) { }
    }

    sealed class Host : IItemDragHost
    {
        public Body B;
        public ItemDragHit LastSurface;
        public readonly List<MeshInstance3D> Marked = new();
        public ItemDragInput Input { get; } = new();
        public int ViewStamp => 0;
        public bool OverUi => false;
        public bool BoxUp => false;
        public bool CameraTurning => false;
        public bool Ctrl => false;
        static (Vector3 O, Vector3 D) At(float x, float y) => (new Vector3(x / 10, -300, -y / 10), new Vector3(0, 1, 0));
        public bool PickPart(EquipSlot slot, IReadOnlyList<string> names, float x, float y, out ItemDragHit hit) { var (o, d) = At(x, y); return B.Equip.PickPart(B.Visual, slot, names, o, d, out hit); }
        public bool PickSurface(string mesh, float x, float y, out ItemDragHit hit)
        {
            var (o, d) = At(x, y);
            bool any = B.Equip.PickNamed(B.Visual, mesh, o, d, out hit);
            if (any) LastSurface = hit;
            return any;
        }
        public float SurfaceControl(string mesh, float u, float v) => B.Equip.ControlAt(B.Visual, mesh, u, v);
        public bool PonySpace(int pony, out Xform attach) { attach = Xform.Identity; return B.Equip.PonySpace(B.Visual, pony, out var t) && To(t, out attach); }
        public bool InFittingPose => true;
        public bool Held;
        public void HoldPose(bool hold) => Held = hold;
        public double Time { get; set; }
        public void DrawDecalSize(float size) => B.Equip.DrawDecalSize(B.Visual, size);
        public bool HasSurface(string mesh) => B.Equip.HasNamed(B.Visual, mesh);
        public bool Ray(float x, float y, out Vec3 origin, out Vec3 dir) { var (o, d) = At(x, y); origin = V(o); dir = V(d); return true; }
        public bool RootOnScreen(EquipSlot slot, int part, out float x, out float y)
        {
            x = y = 0;
            if (!B.Equip.RootOrigin(B.Visual, slot, part, out var o)) return false;
            x = o.X * 10; y = -o.Z * 10;
            return true;
        }
        public bool MeshOrigin(EquipSlot slot, out Vec3 origin) { bool any = B.Equip.MeshOrigin(B.Visual, slot, out var o); origin = V(o); return any; }
        public bool AttachSpace(EquipSlot slot, int part, out Xform attach)
        {
            attach = Xform.Identity;
            return B.Equip.AttachSpace(B.Visual, slot, part, out var t) && To(t, out attach);
        }
        static bool To(Transform3D t, out Xform attach)
        {
            float s = t.Basis.X.Length();
            var b = t.Basis;
            attach = new Xform(V(t.Origin), new double[] { b.X.X / s, b.Y.X / s, b.Z.X / s, b.X.Y / s, b.Y.Y / s, b.Z.Y / s, b.X.Z / s, b.Y.Z / s, b.Z.Z / s }, s);
            return true;
        }
        public void Mark(EquipSlot slot, string mesh, ItemDragMark mark) { Marked.Clear(); if (mark != ItemDragMark.None) B.Equip.CollectMeshes(B.Visual, slot, mesh, Marked); }
        static Vec3 V(Vector3 v) => new(v.X, v.Y, v.Z);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var (visual, _, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        int gender = bodyDir == "male" ? 0 : 1;
        visual.Free();
        var start = Look.PlayerLook.OfflineWorn.Where(i => i.Slot != EquipSlot.CP).ToList();
        var models = new ItemModelTable(packs);

        Body Dress(IEnumerable<EquipItem> items, string name)
        {
            var b = new Body { Visual = builder.Build(md, name), Equip = new EquipApplier(packs, builder), Items = items.ToList() };
            AddChild(b.Visual);
            b.Equip.Apply(b.Visual, md, gender, b.Items);
            return b;
        }

        foreach (int id in new[] { 11300000, 11300002 })
        {
            var hat = new EquipItem { Id = id, Uid = 9100 + id % 10, Slot = EquipSlot.CP, Appearance = new float[13] };
            var own = Dress(start.Append(hat), "Own" + id);
            await Settle();
            var host = new Host { B = own };
            var model = models.GetCustomize(id);
            var cu = new BeautyCustomize(own) { DragHost = host, DragModelOf = i => i == id ? model : ItemCustomizeModel.None };
            cu.SelectSlot((int)EquipSlot.CP);
            if (cu.Drag == null) { fails.Add($"{id}: no drag controller"); continue; }
            if (!host.RootOnScreen(EquipSlot.CP, 0, out float cx, out float cy)) { fails.Add($"{id}: no root"); continue; }

            // a pixel of the hat, searched round its root
            (float X, float Y)? at = null;
            for (int r = 0; r <= 200 && at == null; r += 5)
                for (int a = 0; a < 16 && at == null; a++)
                {
                    float x = cx + r * MathF.Cos(a * MathF.Tau / 16), y = cy + r * MathF.Sin(a * MathF.Tau / 16);
                    host.Input.Move(x, y);
                    cu.UpdateEditItems();
                    if (cu.IsDragging) at = (x, y);
                }
            if (at is not { } p) { fails.Add($"{id}: the hat is nowhere under the cursor"); continue; }
            if (host.Marked.Count == 0) fails.Add($"{id}: nothing is marked under the cursor");
            var before = Vertices(own);

            host.Input.Button(true, true, p.X, p.Y);
            cu.UpdateEditItems();
            host.Input.Move(p.X + 12, p.Y - 9);
            cu.UpdateEditItems();
            host.Input.Button(true, false, p.X + 12, p.Y - 9);
            cu.UpdateEditItems();
            await Settle();
            var app = own.Items.First(i => i.Slot == EquipSlot.CP).Appearance;
            GD.Print($"item drag {id}: floats [{string.Join(", ", app.Select(f => f.ToString("0.###")))}]");
            if (model.CapAttach)
            {
                own.Equip.RootOrigin(own.Visual, EquipSlot.CP, 0, out var root);
                var want = new Vector3((float)host.LastSurface.Point.X, (float)host.LastSurface.Point.Y, (float)host.LastSurface.Point.Z);
                if (host.LastSurface.Mesh == null) fails.Add($"{id}: no hair under the drag");
                else if (root.DistanceTo(want) > 0.05f) fails.Add($"{id}: the root is at {root}, the hair's point is {want}");
            }
            else if (app[9] == 0 && app[10] == 0) fails.Add($"{id}: the left drag did not turn it");
            else if (MathF.Abs(app[9]) > 15 || MathF.Abs(app[10]) > 15) fails.Add($"{id}: past its limits");
            Compare(fails, $"{id} left drag", before, own, Dress(own.Items, "Other" + id));

            before = Vertices(own);
            at = null;
            own.Equip.RootOrigin(own.Visual, EquipSlot.CP, 0, out var now);
            for (int r = 0; r <= 200 && at == null; r += 5)
                for (int a = 0; a < 16 && at == null; a++)
                {
                    float x = now.X * 10 + r * MathF.Cos(a * MathF.Tau / 16), y = -now.Z * 10 + r * MathF.Sin(a * MathF.Tau / 16);
                    host.Input.Move(x, y);
                    cu.UpdateEditItems();
                    if (cu.IsDragging) at = (x, y);
                }
            if (at is not { } q) { fails.Add($"{id}: the dragged hat is nowhere under the cursor"); continue; }
            Cost(fails, id.ToString(), cu, host, EquipSlot.CP, model.CapAttach ? CapDrag.AttachParts : null, q.X, q.Y);
            float z = own.Items.First(i => i.Slot == EquipSlot.CP).Appearance[11];
            host.Input.Button(false, true, q.X, q.Y);
            cu.UpdateEditItems();
            host.Input.Move(q.X - 80, q.Y);
            cu.UpdateEditItems();
            host.Input.Button(false, false, q.X - 80, q.Y);
            cu.UpdateEditItems();
            await Settle();
            float turned = own.Items.First(i => i.Slot == EquipSlot.CP).Appearance[11] - z;
            if (MathF.Abs(Mathf.Wrap(turned, -180f, 180f) - 40) > 0.01f) fails.Add($"{id}: turned by {turned}, not 40");
            Compare(fails, $"{id} right drag", before, own, Dress(own.Items, "Turned" + id));

            cu.StopDrag();
            if (host.Marked.Count != 0) fails.Add($"{id}: the mark stays after the close");
            cu.RestoreSlotAndSelect((int)EquipSlot.CP);
            await Settle();
            if (own.Items.First(i => i.Slot == EquipSlot.CP).Appearance.Any(f => f != 0)) fails.Add($"{id}: the reset leaves a turn");
            own.Visual.Free();
        }
        await Ponies(fails, models, start, Dress);
        await HatOnTail(fails, start, Dress);
        await Makeup(fails, models, start, Dress);
    }

    /// <summary>The hairs whose parts can be moved (both data sets have the same six).</summary>
    static readonly int[] PonyHairs = { 10200008, 10200010, 10200011, 10200012, 10200138, 10200221 };

    async System.Threading.Tasks.Task Ponies(List<string> fails, ItemModelTable models, List<EquipItem> start, Func<IEnumerable<EquipItem>, string, Body> dress)
    {
        foreach (int id in PonyHairs)
        {
            var model = models.GetCustomize(id);
            var hair = new EquipItem { Id = id, Uid = 9200 + id % 1000, Slot = EquipSlot.HR, Appearance = model.NewAppearance(EquipSlot.HR, new Random(1)) };
            var own = dress(start.Where(i => i.Slot != EquipSlot.HR).Append(hair), "Hair" + id);
            await Settle();
            var host = new Host { B = own };
            var cu = new BeautyCustomize(own) { DragHost = host, DragModelOf = i => i == id ? model : ItemCustomizeModel.None };
            cu.SelectSlot((int)EquipSlot.HR);
            if (cu.Drag is not PonyDrag) { fails.Add($"{id}: no pony drag"); own.Visual.Free(); continue; }
            int parts = model.Ponies.Count, placed = 0;
            float[] App() => own.Items.First(i => i.Slot == EquipSlot.HR).Appearance;
            (float X, float Y)? at = null;
            for (int y = 0; y <= 2200 && at == null; y += 15)
                for (int x = -900; x <= 900 && at == null; x += 15)
                {
                    host.Input.Move(x, -y);
                    cu.UpdateEditItems();
                    if (cu.IsDragging) at = (x, -y);
                }
            if (at is not { } p) { fails.Add($"{id}: no part under the cursor from the front"); own.Visual.Free(); continue; }
            host.PickPart(EquipSlot.HR, PonyDrag.Parts, p.X, p.Y, out var grabbed);
            host.Input.Button(true, true, p.X, p.Y);
            cu.UpdateEditItems();
            if (!host.Held) fails.Add($"{id}: the avatar does not stand still");
            float least = 1, most = 0;
            for (int dy = -400; dy <= 400; dy += 40)
                for (int dx = -400; dx <= 400; dx += 40)
                {
                    var was = (float[])App().Clone();
                    host.LastSurface = default;
                    host.Input.Move(p.X + dx, p.Y + dy);
                    cu.UpdateEditItems();
                    if (host.LastSurface.Mesh == null) continue;
                    float c = own.Equip.ControlAt(own.Visual, host.LastSurface.Mesh, host.LastSurface.U, host.LastSurface.V);
                    least = MathF.Min(least, c); most = MathF.Max(most, c);
                    if (was.SequenceEqual(App())) continue;
                    placed++;
                    var want = new Vector3((float)host.LastSurface.Point.X, (float)host.LastSurface.Point.Y, (float)host.LastSurface.Point.Z);
                    own.Equip.RootOrigin(own.Visual, EquipSlot.HR, 1 + grabbed.Pony, out var root);
                    if (root.DistanceTo(want) > 0.05f) { fails.Add($"{id}: part {grabbed.Pony} is at {root}, the hair's point is {want}"); dy = 401; break; }
                    if (parts > 1)
                    {
                        own.Equip.RootOrigin(own.Visual, EquipSlot.HR, 2 - grabbed.Pony, out var other);
                        if (other.DistanceTo(new Vector3(-want.X, want.Y, want.Z)) > 0.05f) { fails.Add($"{id}: the other part is at {other}, not across from {want}"); dy = 401; break; }
                    }
                }
            host.Input.Button(true, false, host.Input.X, host.Input.Y);
            cu.UpdateEditItems();
            if (host.Held) fails.Add($"{id}: the avatar stands still after the drag");
            GD.Print($"item drag {id}: {parts} parts, placed {placed} times, control {least:0.##}..{most:0.##}, limit {model.Ponies[0].Placeable / 255f:0.##}, floats [{string.Join(", ", App().Select(f => f.ToString("0.##")))}]");
            if (placed == 0) fails.Add($"{id}: the part went nowhere (control {least}..{most})");
            if (own.Equip.RootOrigin(own.Visual, EquipSlot.HR, 1 + grabbed.Pony, out var lies)) Cost(fails, id.ToString(), cu, host, EquipSlot.HR, PonyDrag.Parts, lies.X * 10, -lies.Z * 10);
            // the places the hair's makers put its tails at lie where its map lets a tail be, read the way round it is and no other
            for (int n = 0; n < model.Ponies[0].Presets; n++)
            {
                cu.ReshapeEditItem(a => model.SetPosition(a, n));
                for (int part = 0; part < parts; part++)
                {
                    if (!own.Equip.RootOrigin(own.Visual, EquipSlot.HR, 1 + part, out var root) || Nearest(own, "HR", root) is not { } s) continue;
                    float limit = model.Ponies[part].Placeable / 255f;
                    bool Free(float u, float v) => own.Equip.ControlAt(own.Visual, s.Mesh, u, v) > limit;
                    presets++;
                    if (Free(s.U, s.V)) asRead++;
                    if (Free(s.U, 1 - s.V)) upsideDown++;
                    if (Free(1 - s.U, s.V)) mirrored++;
                }
            }
            // the wheel's size and the draw of another body
            cu.ReshapeEditItem(a => model.SetSize(a, 0, 0.8f));
            await Settle();
            var twin = dress(own.Items, "HairTwin" + id);
            await Settle();
            for (int part = 0; part < parts; part++)
            {
                own.Equip.RootFrame(own.Visual, EquipSlot.HR, 1 + part, out var a);
                twin.Equip.RootFrame(twin.Visual, EquipSlot.HR, 1 + part, out var b);
                float off = MathF.Max(a.Origin.DistanceTo(b.Origin), MathF.Max(a.Basis.X.DistanceTo(b.Basis.X), a.Basis.Y.DistanceTo(b.Basis.Y)));
                if (off > 0.01f || MathF.Abs(a.Basis.X.Length() - 0.8f) > 0.01f) fails.Add($"{id}: part {part} is drawn {off} away on another body, size {a.Basis.X.Length()}");
            }
            twin.Visual.Free();
            cu.StopDrag();
            own.Visual.Free();
        }
        GD.Print($"item drag: of {presets} preset places of tails the control map lets {asRead} be; upside down {upsideDown}, mirrored {mirrored}");
        if (asRead * 2 <= presets || asRead <= 2 * Math.Max(upsideDown, mirrored)) fails.Add($"the control map is read the wrong way round: {asRead} of {presets} preset places, upside down {upsideDown}, mirrored {mirrored}");
    }

    int presets, asRead, upsideDown, mirrored;

    /// <summary>The point of a drawn mesh nearest to a place, of rays to it from all round.</summary>
    static ItemDragHit? Nearest(Body b, string mesh, Vector3 at)
    {
        ItemDragHit? best = null;
        double least = double.MaxValue;
        const int Rays = 400;
        for (int i = 0; i < Rays; i++)
        {
            float z = 1 - (2 * i + 1f) / Rays, r = MathF.Sqrt(1 - z * z), a = i * 2.399963f;
            var from = new Vector3(r * MathF.Cos(a), r * MathF.Sin(a), z);
            if (!b.Equip.PickNamed(b.Visual, mesh, at + from * 30, -from, out var hit)) continue;
            double d = new Vector3((float)hit.Point.X, (float)hit.Point.Y, (float)hit.Point.Z).DistanceTo(at);
            if (d < least) { least = d; best = hit; }
        }
        return best;
    }

    /// <summary>A hat that a drag puts onto a pony tail hides it, and one taken off it gives it back, only with the item's update
    /// (CEquipment::FUN_1411e5c10 alone in a drag, FUN_1411e6ab0 with the update).</summary>
    async System.Threading.Tasks.Task HatOnTail(List<string> fails, List<EquipItem> start, Func<IEnumerable<EquipItem>, string, Body> dress)
    {
        // a hat of the free kind whose model has collision volumes; most of them have none and hide no tail
        var hat = new EquipItem { Id = 11300291, Uid = 9401, Slot = EquipSlot.CP, Appearance = new float[13] };
        var hair = new EquipItem { Id = 10200055, Uid = 9402, Slot = EquipSlot.HR, Appearance = Array.Empty<float>() };
        var b = dress(start.Where(i => i.Slot != EquipSlot.HR).Append(hair).Append(hat), "HatOnTail");
        await Settle();
        if (!b.Equip.RootOrigin(b.Visual, EquipSlot.HR, 1, out var tail) || !b.Equip.AttachSpace(b.Visual, EquipSlot.CP, 0, out var attach)) { fails.Add("hat on tail: no tail or hat"); b.Visual.Free(); return; }
        bool Hidden() => b.Equip.PonyOf(b.Visual).Any(p => p.Hidden || !p.Drawn);
        void Put(Vector3 at)
        {
            var local = attach.AffineInverse() * at;
            var moved = hat.Clone();
            moved.Appearance = new float[13];
            (moved.Appearance[6], moved.Appearance[7], moved.Appearance[8], moved.Appearance[12]) = (local.X, local.Y, local.Z, 1);
            ((IBeautyAvatar)b).Reshape(moved);
        }
        void Step(string what, Vector3 at, bool dragged, bool updated)
        {
            Put(at);
            bool inDrag = Hidden();
            b.Equip.Reapply(b.Visual, b.Items);
            bool after = Hidden();
            GD.Print($"item drag hat {what} the tail: hidden {inDrag} in the drag, {after} with the update");
            if (inDrag != dragged || after != updated) fails.Add($"hat {what} the tail: hidden {inDrag} in the drag and {after} with the update, want {dragged} and {updated}");
        }
        var far = tail + new Vector3(0, 0, 500);
        Put(far);
        b.Equip.Reapply(b.Visual, b.Items);
        Step("onto", tail, false, true);
        Step("off", far, true, false);
        b.Visual.Free();
    }

    async System.Threading.Tasks.Task Makeup(List<string> fails, ItemModelTable models, List<EquipItem> start, Func<IEnumerable<EquipItem>, string, Body> dress)
    {
        const int id = 10400002;
        var model = models.GetCustomize(id);
        if (!model.Translation || !model.Rotation) { fails.Add($"{id}: not a makeup that moves and turns"); return; }
        var decal = new EquipItem { Id = id, Uid = 9301, Slot = EquipSlot.FD, Appearance = new float[] { 0, 0, 0.1f, 0 } };
        var own = dress(start.Where(i => i.Slot != EquipSlot.FD).Append(decal), "Face");
        await Settle();
        var host = new Host { B = own };
        var cu = new BeautyCustomize(own) { DragHost = host, DragModelOf = i => i == id ? model : ItemCustomizeModel.None };
        cu.SelectSlot((int)EquipSlot.FD);
        (float X, float Y)? at = null;
        for (int y = 0; y <= 2200 && at == null; y += 10) if (host.PickSurface(MakeupDrag.FaceMesh, 40, -y, out _)) at = (40, -y - 30);
        if (at is not { } p) { fails.Add("makeup: the face is nowhere under the cursor"); return; }
        bool Face(float y, float way, out ItemDragHit hit) =>
            own.Equip.PickNamed(own.Visual, MakeupDrag.FaceMesh, new Vector3(p.X / 10, y, -p.Y / 10), new Vector3(0, way, 0), out hit);
        // the face mesh goes round the head: from its middle only the inner sides are on the way
        if (!Face(-300, 1, out var front) || !Face(300, -1, out var back)) fails.Add("makeup: the head is not picked from the front and the back");
        else if (Face((float)(front.Point.Y + back.Point.Y) / 2, -1, out var inner)) fails.Add($"makeup: the face is picked from inside the head at {inner.Point}");
        host.Input.Button(true, true, p.X, p.Y); cu.UpdateEditItems();
        host.Input.Move(p.X + 10, p.Y - 10); cu.UpdateEditItems();
        host.Input.Button(true, false, p.X + 10, p.Y - 10); cu.UpdateEditItems();
        host.Input.Button(false, true, p.X, p.Y); cu.UpdateEditItems();
        host.Input.Move(p.X + 45, p.Y); cu.UpdateEditItems();
        host.Input.Button(false, false, p.X + 45, p.Y); cu.UpdateEditItems();
        host.Time = 0.17; cu.UpdateEditItems();
        Vector4 Drawn(Body b) => (Vector4)b.Equip.SkinDecalMaterial(b.Visual).GetShaderParameter(ShaderParam.DecalTransform);
        var app = own.Items.First(i => i.Slot == EquipSlot.FD).Appearance;
        var small = Drawn(own);
        host.Time = 1; cu.UpdateEditItems();
        var rest = Drawn(own);
        var twin = dress(own.Items, "FaceTwin");
        await Settle();
        GD.Print($"item drag makeup: floats [{string.Join(", ", app.Select(f => f.ToString("0.###")))}], drawn {rest}, in the bounce {small.W}");
        if (app[0] == 0 && app[1] == 0 || MathF.Abs(app[3] - Mathf.Pi / 4) > 1e-3f) fails.Add("makeup: the drags did not move and turn it");
        if (rest != new Vector4(app[0], app[1], app[3], app[2])) fails.Add($"makeup: drawn {rest}");
        if (!(small.W < app[2] * 0.9f)) fails.Add($"makeup: no bounce ({small.W})");
        if (Drawn(twin) != rest) fails.Add($"makeup: another body draws {Drawn(twin)}");
        Cost(fails, "makeup", cu, host, EquipSlot.FD, null, p.X, p.Y);
        twin.Visual.Free(); own.Visual.Free();
    }

    /// <summary>What a frame costs with the cursor still, and with a part that is dragged; a pick makes no vertex array.</summary>
    static void Cost(List<string> fails, string what, BeautyCustomize cu, Host host, EquipSlot slot, IReadOnlyList<string> names, float x, float y)
    {
        const int n = 40;
        (double Us, long Bytes) Of(Action<int> frame)
        {
            for (int i = 0; i < 3; i++) frame(i);
            long b = GC.GetAllocatedBytesForCurrentThread(), t = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) frame(i);
            return (System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds / n, (GC.GetAllocatedBytesForCurrentThread() - b) / n);
        }
        host.Input.Move(x, y); cu.UpdateEditItems();
        var idle = Of(_ => cu.UpdateEditItems());
        var pick = Of(_ => { if (slot == EquipSlot.FD) host.PickSurface(MakeupDrag.FaceMesh, x, y, out ItemDragHit _); else host.PickPart(slot, names, x, y, out ItemDragHit _); });
        host.Input.Button(true, true, x, y); cu.UpdateEditItems();
        bool moving = cu.Drag.Moving;
        var move = Of(i => { host.Input.Move(x + (i & 1) * 2, y); cu.UpdateEditItems(); });
        host.Input.Button(true, false, x, y); cu.UpdateEditItems();
        GD.Print($"item drag cost {what}: idle {idle.Us:0.0} us {idle.Bytes} B, pick {pick.Us:0} us {pick.Bytes} B, {(moving ? "dragged" : "beside it")} {move.Us:0} us {move.Bytes} B");
        if (idle.Bytes != 0) fails.Add($"{what}: a still frame allocates {idle.Bytes} bytes");
        if (pick.Bytes > PickBytes) fails.Add($"{what}: a pick allocates {pick.Bytes} bytes");
    }

    /// <summary>The most a pick may allocate: the skins' bind matrices, no vertices.</summary>
    const int PickBytes = 4096;

    /// <summary>The drag moved the drawn hat, and another character with the same item draws it at the same place.</summary>
    static void Compare(List<string> fails, string what, List<Vector3> before, Body own, Body other)
    {
        var a = Vertices(own); var b = Vertices(other);
        if (a.Count == 0 || a.Count != before.Count || a.Count != b.Count) { fails.Add($"{what}: vertex counts {before.Count}, {a.Count}, {b.Count}"); return; }
        float moved = 0, off = 0;
        for (int i = 0; i < a.Count; i++) { moved = MathF.Max(moved, a[i].DistanceTo(before[i])); off = MathF.Max(off, a[i].DistanceTo(b[i])); }
        GD.Print($"item drag {what}: moved up to {moved:0.##}, the other body is off by {off:0.####}");
        if (moved < 0.5f) fails.Add($"{what}: the drawn hat did not move ({moved})");
        if (off > 0.01f) fails.Add($"{what}: the other body draws it {off} away");
        other.Visual.Free();
    }

    static List<Vector3> Vertices(Body b)
    {
        var meshes = new List<MeshInstance3D>();
        b.Equip.CollectMeshes(b.Visual, EquipSlot.CP, null, meshes);
        var at = new List<Vector3>();
        foreach (var mi in meshes) at.AddRange(b.Equip.DrawnPositions(b.Visual, EquipSlot.CP, mi));
        return at;
    }

    async System.Threading.Tasks.Task Settle()
    {
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
