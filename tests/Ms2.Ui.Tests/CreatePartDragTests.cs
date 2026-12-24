using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Look;
using Ms2Godot.Ui.Create;
using NUnit.Framework;

namespace Ms2Godot.Ui
{
    /// <summary>The server line of the create page (the game's own record reads the mark's picture with the engine).</summary>
    public sealed record LobbyServerInfo(string Name, string IconPath);
}

namespace Ms2.Ui.Tests
{
/// <summary>
/// The edit item's part dragged on the character at character creation (UICharacterCreateDialog, uicameraeditdialog.cpp: vfunc_15
/// @0x1418e2e90, vfunc_1 @0x1418e33e0, vfunc_2 @0x1418e34c0, vfunc_3 @0x1418e36b0) with the retail movie and the default items of
/// both data sets; the character is <see cref="ItemPartDragTests"/>' fake body.
/// </summary>
[DataFixture]
public class CreatePartDragTests
{
    static readonly PerDataSet<PackSet> packsBySet = new();
    static readonly PerDataSet<MovieSource> srcBySet = new();
    const int Hair = 0, Face = 1, Makeup = 2, Skin = 3;

    sealed class Page
    {
        public readonly CharacterCreateController C = new();
        public readonly ItemPartDragTests.Screen S = new() { Surfaces = new() { "FA_Skin", "HR" } };
        public readonly List<(string Method, object[] Args)> Calls = new();
        public readonly List<int> Poses = new();
        public readonly List<CreateCharacter> Sent = new();
        public int Reshaped, Looks, Faced;
        public readonly List<(int Category, int Pose)> LoadPoses = new();
        public CreateLook Look => C.Look;

        public Page(int gender = 1)
        {
            packsBySet.Value ??= TestData.Packs(DataSets.Dir());
            var packs = packsBySet.Value;
            srcBySet.Value ??= TestData.Movies(packs);
            C.Look = CreateLookTests.Made(gender, out _);
            C.DragHost = S;
            C.Reshaped += () => Reshaped++;
            C.LookChanged += () => Looks++;
            C.PoseAsked += n => { if (C.State == 0) LoadPoses.Add((C.Category, n)); Poses.Add(n); };
            C.FaceAsked += () => Faced++;
            C.CreateRequested += Sent.Add;
            var (rt, p) = srcBySet.Value.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            var host = new UiHost(p, C, new UiModel(GameTables.Shared(packs, "en")));
            Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            Assert.That(C.State, Is.EqualTo(1), "the page takes input");
            S.Part = (_, _, _) => null;
            host.Invoked = (_, method, args) => Calls.Add((method, args));
            Poses.Clear();
        }

        public Page Open(int category, int tab = 0) { C.OnCallback("onChangeCategory", new object[] { (double)tab, (double)category }); return this; }
        public Page Wear(int id) { C.OnCallback("onChangeItem", new object[] { id.ToString() }); Calls.Clear(); return this; }
        public Page At(float x, float y) { S.Input.Move(x, y); C.Update(); return this; }
        public Page Down(bool left, float x, float y) { S.Input.Button(left, true, x, y); C.Update(); return this; }
        public Page Up(bool left) { S.Input.Button(left, false, S.Input.X, S.Input.Y); C.Update(); return this; }
        public Page Scroll(float by) { S.Input.Scroll(by); C.Update(); return this; }

        /// <summary>The makeup category with the first default makeup that has all three handles, the cursor over the face.</summary>
        public Page OnMakeup(out int id)
        {
            var all = Look.SlotRows(EquipSlot.FD).Select(r => r.Id).ToList();
            id = all.FirstOrDefault(i => Look.DragModel(i) is { Scale: true, Rotation: true, Translation: true, Positions.Count: > 0 });
            Assert.That(id, Is.Not.Zero, "a default makeup that is moved, turned and sized");
            S.Surface = (mesh, x, y) => mesh == "FA_Skin" && Math.Abs(x) <= 100 && Math.Abs(y) <= 100
                ? new ItemDragHit { Mesh = mesh, U = 0.5f + x / 200, V = 0.5f + y / 200 } : null;
            return Open(Makeup).Wear(id);
        }

        /// <summary>The hair category with the first default hair of a tail, the cursor's tail within 50 pixels of the middle.</summary>
        public Page OnTail(out int id)
        {
            id = Look.SlotRows(EquipSlot.HR).Select(r => r.Id).FirstOrDefault(i => Look.DragModel(i) is { Translation: true, Ponies.Count: > 0 });
            Assert.That(id, Is.Not.Zero, "a default hair with a tail that is moved");
            S.Part = (names, x, y) => names.Contains("HR_Pony") && Math.Abs(x) < 50 && Math.Abs(y) < 50
                ? new ItemDragHit { Mesh = "HR_Pony", Part = 1, Pony = 0 } : null;
            return Open(Hair).Wear(id);
        }

        public List<string> Of(string method) => Calls.Where(c => c.Method == method)
            .Select(c => string.Join(" ", c.Args.Select(a => Rt.ToNumber(a).ToString("0.###")))).ToList();

        /// <summary>The floats the request carries for the item.</summary>
        public float[] SentFloats(int id)
        {
            Assert.That(C.SubmitName("Someone"), Is.True);
            return CreateCharacter.DecodeItems(Sent[^1].Items).First(i => i.Id == id).Appearance;
        }
    }

    [Test, GameData]
    public void AMakeupIsMovedOnTheFaceAndTheRequestCarriesIt()
    {
        var p = new Page().OnMakeup(out int id);
        int looks = p.Looks;
        p.At(20, 0);
        Assert.That(p.C.PartDragging, Is.True, "the face under the cursor keeps the character from turning");
        p.Down(true, 20, 0).At(-40, 60);
        var v = p.Look.ValuesOf(id);
        Assert.That((v.X, v.Y), Is.EqualTo((-0.2f, 0.3f)).Using<(float X, float Y)>((a, b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 1e-5));
        Assert.That(p.Of("startChangeCutomPosition"), Has.Count.EqualTo(1), "the page clears its place once a drag");
        Assert.That(v.Pick, Is.EqualTo(-1), "no place of the list is chosen any more");
        Assert.That((p.Looks, p.Reshaped), Is.EqualTo((looks, 2)), "the makeup is drawn again, not the whole character");
        p.Up(true);
        var sent = p.SentFloats(id);
        Assert.That(sent, Is.EqualTo(new[] { v.X, v.Y, v.DecalScale, v.Angle }));
    }

    [Test, GameData]
    public void ATurnShowsTheAngleOfOneTurn()
    {
        var p = new Page().OnMakeup(out int id);
        p.Look.ValuesOf(id).Angle = 0;
        int looks = p.Looks;
        p.At(0, 0).Down(false, 0, 0).At(30, 0);
        Assert.That(p.Of("changeCustomDegree")[^1], Is.EqualTo("30").Or.EqualTo("29"), "whole degrees, cut");
        p.At(-30, 0);
        Assert.That(p.Of("changeCustomDegree")[^1], Is.EqualTo("330").Or.EqualTo("331"), "a negative angle from the other end");
        p.At(400, 0);
        Assert.That(p.Of("changeCustomDegree")[^1], Is.EqualTo("40").Or.EqualTo("39"), "a full turn starts again");
        double shown = Rt.ToNumber(p.Calls.Last(c => c.Method == "changeCustomDegree").Args[0]);
        Assert.That(p.Look.ValuesOf(id).Angle, Is.EqualTo((float)(shown * Math.PI / 180)).Within(1e-5), "the page sends the angle it shows back");
        Assert.That((p.Looks, p.Reshaped > 0), Is.EqualTo((looks, true)), "the makeup is drawn again, not the whole character");
        Assert.That(p.Of("startChangeCutomPosition"), Is.Empty);
    }

    [Test, GameData]
    public void TheWheelMovesTheSizeSlider()
    {
        var p = new Page().OnMakeup(out int id);
        var r = p.Look.Customize(id).RangeAt(0);
        var v = p.Look.ValuesOf(id);
        v.DecalScale = r.Min;
        int looks = p.Looks;
        p.At(0, 0).Scroll(1);
        Assert.That(v.DecalScale, Is.GreaterThan(r.Min).And.LessThanOrEqualTo(r.Max));
        Assert.That(p.Of("changeCustomSize")[^1], Is.EqualTo($"{r.Display(v.DecalScale):0.###} 0"));
        p.Scroll(1000);
        Assert.That(v.DecalScale, Is.EqualTo(r.Max), "to the range's end");
        Assert.That(p.Looks, Is.EqualTo(looks), "the page's answer draws no whole character");
        p.C.OnCallback("onChangeSize", new object[] { 0.0, (double)r.Display(r.Min) });
        Assert.That((v.DecalScale, p.Looks), Is.EqualTo((r.Min, looks)), "nor does the slider moved by hand");
    }

    [Test, GameData]
    public void AHairsSliderIsCountedFromTheEndAndAReversedOneShowsTheOtherEnd()
    {
        var p = new Page();
        int seen = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            if (p.Look.Gender != gender) p = new Page(gender);
            p.Open(Hair);
            foreach (int id in p.Look.SlotRows(EquipSlot.HR).Select(r => r.Id).Distinct().Where(i => p.Look.DragModel(i) is { Morph: true }))
            {
                p.Wear(id);
                var c = p.Look.Customize(id);
                for (int i = 0; i < c.SliderCount; i++)
                {
                    var r = c.RangeAt(i);
                    var v = p.Look.ValuesOf(id);
                    v.SetSize(c, i, r.Min);
                    float other = v.GetSize(c, 1 - i);
                    ((IItemDragListener)p.C).OnPartSized(id, r.Min, i);
                    Assert.That((v.GetSize(c, i), v.GetSize(c, 1 - i)), Is.EqualTo((r.Min, other)), $"hair {id} slider {i}: the page's answer is the same size");
                    float shown = r.Reverse ? r.Max : r.Min;
                    Assert.That(p.Of("changeCustomSize")[^1], Is.EqualTo($"{shown:0.###} {c.SliderCount - 1 - i}"), $"hair {id} slider {i}");
                    seen++;
                }
            }
        }
        Assert.That(seen, Is.GreaterThan(0));
    }

    [Test, GameData]
    public void ATailMovesOverTheHairInTheFittingPoseOnly()
    {
        var p = new Page().OnTail(out int id);
        var v = p.Look.ValuesOf(id);
        var before = v.Position[0];
        p.S.InFittingPose = false;
        p.At(0, 0).Down(true, 0, 0).At(40, -30).Up(true);
        Assert.That(v.Position[0], Is.EqualTo(before), "not in another pose");
        p.S.InFittingPose = true;
        p.At(0, 0).Down(true, 0, 0).At(40, -30);
        Assert.That(p.S.Held, Is.True, "the character stands still under the drag");
        Assert.That(v.Position[0], Is.Not.EqualTo(before));
        p.Up(true);
        var at = v.Position[0];
        var sent = p.SentFloats(id);
        Assert.That(sent.Skip(1).Take(3), Is.EqualTo(new[] { at.X, at.Y, at.Z }));
        Assert.That(p.S.Held, Is.False);
    }

    [Test, GameData]
    public void AMovedPartStaysWhenAnotherItemIsTriedOn()
    {
        var p = new Page().OnMakeup(out int id);
        int other = p.Look.SlotRows(EquipSlot.FD).Select(r => r.Id).First(i => i != id);
        p.At(20, 0).Down(true, 20, 0).At(-40, 60).Up(true);
        var moved = p.Look.ValuesOf(id).Clone();
        p.At(300, 300).Wear(other).Wear(id);
        var v = p.Look.ValuesOf(id);
        Assert.That((v.X, v.Y, v.DecalScale, v.Angle), Is.EqualTo((moved.X, moved.Y, moved.DecalScale, moved.Angle)));
    }

    [Test, GameData]
    public void OnlyTheEditItemIsDragged()
    {
        var p = new Page().OnMakeup(out int id);
        var drag = p.C.Drag;
        Assert.That(drag, Is.Not.Null);
        var listener = (IItemDragListener)p.C;
        listener.OnPartDragStarted(id + 1); listener.OnPartSized(id + 1, 1, 0); listener.OnPartTurned(id + 1, 5);
        Assert.That(p.Calls, Is.Empty, "another item's drag tells the page nothing");
        p.Open(Skin);
        Assert.That((p.C.Drag, p.C.PartDragging), Is.EqualTo(((ItemPartDrag)null, false)), "the skin colour has no part");
        p.Open(Makeup);
        Assert.That(p.C.Drag, Is.Not.Null.And.Not.SameAs(drag));
        p.Open(Face);
        Assert.That(p.C.Drag, Is.Null, "a face is only picked");
    }

    [Test, GameData]
    public void NothingIsLeftBehindOnANewCharacterOrOnLeaving([Values("random", "gender", "back", "created")] string way)
    {
        var p = new Page().OnMakeup(out _);
        p.At(20, 0).Down(true, 20, 0).At(-40, 60);
        Assert.That(p.C.Drag.Moving, Is.True);
        var body = p.Look.Snapshot();
        switch (way)
        {
            case "random": p.C.OnCallback("onRandom", new object[] { 1.0 }); break;
            case "gender": p.C.OnCallback("onChangeGender", new object[] { 0.0 }); break;
            case "back": p.C.OnCallback("onSceneLobbySelect", Array.Empty<object>()); break;
            case "created": p.C.Created(); break;
        }
        Assert.That(p.C.Drag?.Moving, Is.Not.True, "the drag ended");
        Assert.That((p.S.Held, p.S.Marked), Is.EqualTo((false, ItemDragMark.None)));
        int reshaped = p.Reshaped;
        p.At(10, 10);
        Assert.That(p.Reshaped, Is.EqualTo(reshaped), "the held button moves nothing of the next character");
        if (way != "gender") return;
        // back to the first gender: its makeup is where it was dragged to
        p.S.Input.Button(true, false, 10, 10);
        p.C.OnCallback("onChangeGender", new object[] { 1.0 });
        foreach (var (slot, id) in body.Items)
            Assert.That(p.Look.ValuesOf(id).Appearance(slot), Is.EqualTo(body.ValuesOf(id).Appearance(slot)), slot.ToString());
    }

    [Test, GameData]
    public void TheRequestEndsARunningDrag()
    {
        var p = new Page().OnMakeup(out int id);
        p.At(20, 0).Down(true, 20, 0).At(-40, 60);
        var sent = p.SentFloats(id);
        Assert.That((p.C.Drag.Moving, p.S.Marked), Is.EqualTo((false, ItemDragMark.None)));
        p.At(50, 50);
        var v = p.Look.ValuesOf(id);
        Assert.That(new[] { v.X, v.Y }, Is.EqualTo(sent.Take(2)), "the character stays as it was sent");
    }

    [Test, GameData]
    public void ABoxOverThePageStartsNoDrag()
    {
        var p = new Page().OnMakeup(out _);
        p.S.BoxUp = true;
        p.At(20, 0).Down(true, 20, 0).At(-40, 60);
        Assert.That((p.C.Drag.Moving, p.Reshaped), Is.EqualTo((false, 0)));
    }

    /// <summary>OnChangeTab @0x1418e6b20, OnChangeCategory @0x1418e6bf0, vfunc_26 @0x1418e3280.</summary>
    [Test, GameData]
    public void ThePageAsksForThePoseOfEachStep()
    {
        var p = new Page().Open(Makeup);
        p.Poses.Clear();
        p.C.OnCallback("onChangeTab", new object[] { 0.0 });
        Assert.That(p.Poses, Is.EqualTo(new[] { WaitingSelectState.SubMantle }), "a tab shows the character off");
        p.Poses.Clear();
        p.Open(Hair);
        Assert.That(p.Poses, Is.EqualTo(new[] { 0 }), "the tab's own category keeps that pose");
        int hair = p.Look.SlotRows(EquipSlot.HR)[0].Id;
        p.Poses.Clear();
        p.Wear(hair);
        Assert.That(p.Poses, Is.Empty, "the first item after a tab keeps it too");
        p.Wear(hair);
        Assert.That(p.Poses, Is.EqualTo(new[] { WaitingSelectState.SubIdle }), "a later item stands still");
        p.Poses.Clear();
        p.Open(Face);
        Assert.That(p.Poses, Is.EqualTo(new[] { WaitingSelectState.SubIdle, WaitingSelectState.SubIdle }), "the category, then the item its list picks");
    }

    /// <summary>OnLoadComplete (uicameraeditdialog.cpp:1277): the character stands in the fitting state before the movie opens its
    /// first category.</summary>
    [Test, GameData]
    public void ThePageAsksForTheFittingStateAsItOpens() => Assert.That(new Page().LoadPoses, Is.Not.Empty.And.ItemAt(0).EqualTo((-1, 0)));

    /// <summary>The skin colour item is not put on (EquipItemId returns before Equip), so it has no equip event and no pose.</summary>
    [Test, GameData]
    public void ThePickedSkinColourKeepsThePose()
    {
        var p = new Page().Open(Skin);
        p.Poses.Clear();
        p.C.OnCallback("onChangeItem", new object[] { CreateLook.SkinItem.ToString() });
        p.C.OnCallback("onChangeItem", new object[] { CreateLook.SkinItem.ToString() });
        Assert.That((p.C.EditItem, p.Poses.Count), Is.EqualTo((CreateLook.SkinItem, 0)));
    }

    /// <summary>OnChangeCategory's UICameraEditDialog::FUN_1418de980.</summary>
    [Test, GameData]
    public void EachCategoryTurnsTheCharacterBack()
    {
        var p = new Page();
        int at = p.Faced;
        p.Open(Makeup).Open(Hair).Open(Hair);
        Assert.That(p.Faced - at, Is.EqualTo(3));
        p.Open(-1);
        p.Wear(p.Look.SlotRows(EquipSlot.HR)[0].Id);
        Assert.That(p.Faced - at, Is.EqualTo(3), "no category, and an item, leave it as it is");
    }

    /// <summary>CPonyTailController::vfunc_14 (ponytailphysxhelper.cpp:423): the one slider of a hair with tails sizes both.</summary>
    [Test, GameData]
    public void TheSliderSizesBothTails()
    {
        var p = new Page().Open(Hair);
        int seen = 0;
        foreach (int id in p.Look.SlotRows(EquipSlot.HR).Select(r => r.Id).Distinct().Where(i => p.Look.DragModel(i) is { Type: ItemCustomizeModel.Kind.Hair, Morph: false, Scale: true }))
        {
            p.Wear(id);
            var r = p.Look.Customize(id).RangeAt(0);
            foreach (float size in new[] { r.Min, r.Max })
            {
                p.C.OnCallback("onChangeSize", new object[] { 0.0, (double)r.Display(size) });
                var app = p.Look.ValuesOf(id).Appearance(EquipSlot.HR);
                Assert.That((app[0], app[7]), Is.EqualTo((size, size)).Using<(float, float)>((a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 1e-5), $"hair {id}");
            }
            seen++;
        }
        Assert.That(seen, Is.GreaterThan(0));
    }

    [Test, GameData]
    public void AnIdleFrameCostsNothing()
    {
        var p = new Page().OnMakeup(out _);
        p.At(20, 0);
        for (int i = 0; i < 100; i++) p.C.Update();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) p.C.Update();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    /// <summary>The values a drag may leave: every default item of a slot keeps its floats over a write back.</summary>
    [Test, GameData]
    public void TheFloatsGoBackIntoTheValuesOfEveryDefaultItem()
    {
        int seen = 0;
        foreach (int gender in new[] { 0, 1 })
        {
            var look = CreateLookTests.Made(gender, out _);
            foreach (var slot in new[] { EquipSlot.HR, EquipSlot.FD })
                foreach (int id in look.SlotRows(slot).Select(r => r.Id).Distinct())
                {
                    var v = look.ValuesOf(id);
                    var app = v.Appearance(slot);
                    int pick = v.Pick;
                    v.Take((float[])app.Clone(), slot, look.DragModel(id));
                    Assert.That(v.Pick, Is.EqualTo(pick), $"{slot} {id}: nothing moved");
                    for (int i = 0; i < app.Length; i++) app[i] += 0.5f + i;
                    v.Take(app, slot, look.DragModel(id));
                    Assert.That(v.Appearance(slot), Is.EqualTo(app), $"{slot} {id}");
                    seen++;
                }
        }
        Assert.That(seen, Is.GreaterThan(10));
    }
}
}
