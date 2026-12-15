using System;
using System.Collections.Generic;
using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Space action-key function cube pick (FunctionCubeAction key 1, actionkeyobject.cpp:515, :2020-2120;
/// CFunctionCubeObject::vfunc_6 / vfunc_8 / vfunc_9, functioncubeobject.cpp:587-629, :2697-2722) and web-link cube
/// resolution (functioncubeobject.cpp:2480-2492).
/// </summary>
public sealed class FunctionCubeActionTests
{
    static ObjectData MakeCubeObject(int controlType = 3, int stateChangeAction = 1, int uiFunction = 0,
        string firstAnim = "", string webUrl = "", int webOpenType = 0)
    {
        var d = new ObjectData();
        d.Cube.Enabled = true;
        d.Cube.ControlType = controlType;
        d.Cube.StateChangeAction = stateChangeAction;
        d.Cube.UiFunction = uiFunction;
        if (!string.IsNullOrEmpty(firstAnim)) d.Cube.FirstAnimation = new ObjectData.FirstPcAnimation { Animation = firstAnim };
        d.Cube.WebUrl = webUrl;
        d.Cube.WebOpenType = webOpenType;
        return d;
    }

    [Test]
    public void ActionKeyPickPrioritizesFunctionCubeOverInteractPortalAndTalk()
    {
        // Unk_ActionKeyManager::m_actions CRBMap key 1 < 4 (interact) < 0x13 (portal) < 0x14 (talk)
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: true, talk: true, lift: true, billBoard: true, functionCube: true),
            Is.EqualTo(ActionKeyTarget.FunctionCube));
        Assert.That(ActionKeyPoll.Pick(interact: true, portal: false, talk: false, lift: false, billBoard: false, functionCube: false),
            Is.EqualTo(ActionKeyTarget.Interact));

        var poll = new ActionKeyPoll { Current = ActionKeyTarget.FunctionCube };
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: false), Is.True);
        Assert.That(poll.InActiveMap(cubeMode: true, fishingMap: false), Is.False, "not in cube mode map");
        Assert.That(poll.InActiveMap(cubeMode: false, fishingMap: true), Is.False, "not in fishing map");
    }

    [Test]
    public void FunctionCubePollFiltersRangeStateExclusionsAndTracksChangeFlag()
    {
        var cubes = new FunctionCubes();
        var near = cubes.Place(10, 3, MakeCubeObject(controlType: 3, stateChangeAction: 1), itemId: 50400001, owner: 1, new Vector3(100, 0, 0));
        var closer = cubes.Place(20, 3, MakeCubeObject(controlType: 9, stateChangeAction: 1), itemId: 50400002, owner: 1, new Vector3(50, 0, 0));
        cubes.Place(30, 3, MakeCubeObject(controlType: 3, stateChangeAction: 2), itemId: 50400003, owner: 1, new Vector3(10, 0, 0)); // attack-only, not Usable

        var state = default(FunctionCubeActionState);

        // State 0x29 (furniture) returns false (actionkeyobject.cpp:2036)
        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: true), Is.False);

        // Picks nearest usable cube (closer at dist 50, ignoring attack-only at dist 10)
        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.True);
        Assert.That(state.CurrentId, Is.EqualTo(closer.Id));
        Assert.That(state.Changed, Is.True, "m_n20 set on first pick");

        // Second poll on same cube clears Changed
        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.True);
        Assert.That(state.Changed, Is.False);

        // Move near the other cube -> switches target and sets Changed
        Assert.That(state.Poll(cubes, new Vector3(120, 0, 0), FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.True);
        Assert.That(state.CurrentId, Is.EqualTo(near.Id));
        Assert.That(state.Changed, Is.True);

        // Out of range returns false
        Assert.That(state.Poll(cubes, new Vector3(500, 0, 0), FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.False);

        // Sub-kind 2 and 3 are excluded by FunctionCubeAction::vfunc_1 (actionkeyobject.cpp:2045)
        var excludedCubes = new FunctionCubes();
        excludedCubes.Place(40, 3, MakeCubeObject(controlType: 3, stateChangeAction: 1, uiFunction: 2), itemId: 50400004, owner: 1, Vector3.Zero);
        Assert.That(state.Poll(excludedCubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.False);
    }

    [Test]
    public void FunctionCubeUseSendsMode5ChecksFreeBuildAndRidesOffFurniture()
    {
        var cubes = new FunctionCubes();
        var triggerCube = cubes.Place(1, 3, MakeCubeObject(controlType: 3, stateChangeAction: 1, uiFunction: 1), itemId: 50400010, owner: 1, Vector3.Zero);
        var chairCube = cubes.Place(2, 3, MakeCubeObject(controlType: 3, stateChangeAction: 1, firstAnim: "Sit_A"), itemId: 50400011, owner: 1, new Vector3(100, 0, 0));

        var sent = new List<IOutPacket>();
        var notices = new List<int>();
        var state = default(FunctionCubeActionState);

        // Caption format: Common(0x63e) + " - " + ItemName (functioncubeobject.cpp:597)
        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, false), Is.True);
        Assert.That(state.Caption(cubes, id => id == 0x63e ? "Use" : "", id => $"Item{id}"), Is.EqualTo("Use - Item50400010"));

        // Free-build own home refuses trigger editor (subKind 1) with notice 99 (actionkeyobject.cpp:2072-2081)
        Assert.That(state.TryUse(cubes, isFreeBuildOwnHome: true, riding: false, hasRideeData: false, rideeType: 0, enableRideOffUi: false, sent.Add, notices.Add), Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Is.EqualTo(new[] { 99 }));

        // Normal press sends FunctionCube mode 5 (functioncubeobject.cpp:608-621)
        notices.Clear();
        Assert.That(state.TryUse(cubes, isFreeBuildOwnHome: false, riding: false, hasRideeData: false, rideeType: 0, enableRideOffUi: false, sent.Add, notices.Add), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0], Is.InstanceOf<FunctionCubeUseRequest>());
        var w = new ByteWriter();
        sent[0].Write(w);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(5));
        Assert.That(r.ReadInt(), Is.EqualTo(1));
        Assert.That(r.ReadUnicodeString(), Is.EqualTo(triggerCube.Id));
        Assert.That(r.ReadByte(), Is.EqualTo(1));

        // Riding on battle mount with furniture cube (HasModel): refuses ride-off with 0x655 and sends nothing (:2083-2087)
        sent.Clear();
        Assert.That(state.Poll(cubes, new Vector3(100, 0, 0), FunctionCubes.DefaultActionRange, false), Is.True);
        Assert.That(state.CurrentId, Is.EqualTo(chairCube.Id));
        Assert.That(state.TryUse(cubes, isFreeBuildOwnHome: false, riding: true, hasRideeData: true, rideeType: RideOff.TypeBattle, enableRideOffUi: false, sent.Add, notices.Add), Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(notices, Is.EqualTo(new[] { RideOff.CantRideNoticeId }));

        // Riding on normal mount with furniture cube: sends RideOffRequest then FunctionCubeUseRequest
        notices.Clear();
        Assert.That(state.TryUse(cubes, isFreeBuildOwnHome: false, riding: true, hasRideeData: true, rideeType: RideOff.TypeDefault, enableRideOffUi: false, sent.Add, notices.Add), Is.True);
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(sent[0], Is.InstanceOf<RideOffRequest>());
        Assert.That(sent[1], Is.InstanceOf<FunctionCubeUseRequest>());
    }

    [Test]
    public void WebLinkCubeResolvesUrlWithFeatureGates()
    {
        var cubes = new FunctionCubes();
        var sysWeb = cubes.Place(1, 3, MakeCubeObject(webUrl: "https://example.invalid/0", webOpenType: 0), 1, 1, Vector3.Zero);
        var feat3b = cubes.Place(2, 3, MakeCubeObject(webUrl: "https://example.invalid/1", webOpenType: 1), 2, 1, Vector3.Zero);
        var feat5c = cubes.Place(3, 3, MakeCubeObject(webUrl: "https://example.invalid/2", webOpenType: 2), 3, 1, Vector3.Zero);

        Assert.That(FunctionCubes.ResolveWebUrl(sysWeb, _ => false, out int t0), Is.EqualTo("https://example.invalid/0"));
        Assert.That(t0, Is.EqualTo(0));
        Assert.That(FunctionCubes.ResolveWebUrl(feat3b, _ => false, out _), Is.Null);
        Assert.That(FunctionCubes.ResolveWebUrl(feat3b, f => f == 0x3b, out int t1), Is.EqualTo("https://example.invalid/1"));
        Assert.That(t1, Is.EqualTo(1));
        Assert.That(FunctionCubes.ResolveWebUrl(feat5c, _ => false, out _), Is.Null);
        Assert.That(FunctionCubes.ResolveWebUrl(feat5c, f => f == 0x5c, out int t2), Is.EqualTo("https://example.invalid/2"));
        Assert.That(t2, Is.EqualTo(2));
    }

    /// <summary>
    /// FunctionCubeAction::vfunc_1 (@0x14095ae90, actionkeyobject.cpp:2054-2059) highlights the polled cube's entity
    /// (SetEntityHighlight(m_id, 1, 1, 0)), switching the old one off first; a refused poll leaves it; vfunc_3
    /// (@0x14095b6b0, :2112-2116) switches it off. GitHub issue #174: a speaker or disco ball in reach had no outline.
    /// </summary>
    [Test]
    public void FunctionCubePollHighlightsThePolledCubeAndClearSwitchesItOff()
    {
        var cubes = new FunctionCubes();
        var near = cubes.Place(10, 3, MakeCubeObject(), itemId: 50400320, owner: 1, new Vector3(100, 0, 0));
        var closer = cubes.Place(20, 3, MakeCubeObject(), itemId: 50400090, owner: 1, new Vector3(50, 0, 0));
        var calls = new List<(int Key, bool On)>();
        var state = new FunctionCubeActionState { Highlight = (key, on) => calls.Add((key, on)) };

        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { (closer.CellKey, true) }), "the polled cube is highlighted");
        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.True);
        Assert.That(calls, Has.Count.EqualTo(1), "the same cube polled again: no new highlight");

        Assert.That(state.Poll(cubes, new Vector3(120, 0, 0), FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { (closer.CellKey, true), (closer.CellKey, false), (near.CellKey, true) }),
            "another cube: the old one's highlight off, then the new one's on");

        Assert.That(state.Poll(cubes, new Vector3(500, 0, 0), FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.False);
        Assert.That(state.Poll(cubes, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: true), Is.False);
        Assert.That(calls, Has.Count.EqualTo(3), "a refused poll leaves the highlight (only vfunc_3 takes it away)");

        state.Clear();
        Assert.That(calls[^1], Is.EqualTo((near.CellKey, false)), "vfunc_3: the highlight off");
        Assert.That(state.Highlighted, Is.False);
        state.Clear();
        Assert.That(calls, Has.Count.EqualTo(4), "nothing highlighted: Clear switches nothing");

        // a refused kind (subKind 2: the fitting doll's UI function) is never highlighted (:2045 returns before :2054)
        var excluded = new FunctionCubes();
        excluded.Place(40, 3, MakeCubeObject(uiFunction: 2), itemId: 50400004, owner: 1, Vector3.Zero);
        Assert.That(state.Poll(excluded, Vector3.Zero, FunctionCubes.DefaultActionRange, inFurnitureState: false), Is.False);
        Assert.That(calls, Has.Count.EqualTo(4));
    }

    [Test]
    public void FunctionCubePollAllocatesZeroBytes()
    {
        var cubes = new FunctionCubes();
        for (int i = 0; i < 8; i++)
            cubes.Place(i + 1, 3, MakeCubeObject(), 50400001 + i, 1, new Vector3(i * 40f, 0, 0));

        var state = default(FunctionCubeActionState);
        // Warm-up JIT, then take the least of up to 5 windows (handles Release OSR 24 B compile alloc)
        state.Poll(cubes, new Vector3(50, 0, 0), FunctionCubes.DefaultActionRange, false);
        ActionKeyPoll.Pick(false, false, false, false, false, functionCube: true);

        long allocated = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                bool hit = state.Poll(cubes, new Vector3(50, 0, 0), FunctionCubes.DefaultActionRange, false);
                var target = ActionKeyPoll.Pick(false, false, false, false, false, functionCube: hit);
                if (target != ActionKeyTarget.FunctionCube) Assert.Fail();
            }
        });
        Assert.That(allocated, Is.EqualTo(0L), "FunctionCubeActionState.Poll + ActionKeyPoll.Pick must allocate 0 bytes");
    }

    [Test]
    public void FieldContentsFunctionCubePollUsesRideeAwarePosition()
    {
        // actionkeyobject.cpp:2040 uses PCBase::FUN_1416767d0 (pcbase.cpp:3235, ridee-aware position) just like LiveLiftPoll/LiveReactorPoll.
        string dir = AppContext.BaseDirectory;
        string path = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, "game", "scripts", "world", "FieldContents.cs");
            if (File.Exists(candidate)) { path = candidate; break; }
            dir = Path.GetDirectoryName(dir);
        }
        Assert.That(path, Is.Not.Null, "game/scripts/world/FieldContents.cs found from test root");
        string src = File.ReadAllText(path);
        Assert.That(src, Does.Contain("bool onFunctionCube = LiveFunctionCubePoll(playerMs2);"), "action-key poll must call LiveFunctionCubePoll");
        int idx = src.IndexOf("public bool LiveFunctionCubePoll(", StringComparison.Ordinal);
        Assert.That(idx, Is.GreaterThan(0), "LiveFunctionCubePoll helper exists");
        int end = src.IndexOf('\n', idx + 260);
        string body = end > idx ? src[idx..end] : src[idx..];
        Assert.That(body, Does.Contain("player.Mount?.Visual"), "LiveFunctionCubePoll must use ridee visual when mounted");
        Assert.That(body, Does.Contain("ls.PollFunctionCube("), "LiveFunctionCubePoll must forward ridee-aware position to PollFunctionCube");
    }
}
