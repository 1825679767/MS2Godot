using System.Numerics;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public class LiveInteractObjectsTests
{
    internal class Host : IInteractHost
    {
        public bool HasPlayer { get; set; } = true;
        public bool Restricted;
        public bool IsRestricted(int kind) => Restricted && kind == 3;
        public int FieldId { get; set; } = 20000062;
        public ushort Channel { get; set; } = 2;
        public long NowMs { get; set; } = 1000;
        int state = 1;
        /// <summary>When set, the state id is read from it (the session's <see cref="InteractKey.StateId"/>).</summary>
        public Func<int> StateFn;
        public int PlayerStateId { get => StateFn != null ? StateFn() : state; set => state = value; }
        public readonly HashSet<(int, int)> Shutdown = new();
        public bool IsInteractObjectShutdown(int fieldId, int rowId) => Shutdown.Contains((fieldId, rowId));
        public int FlushCalls;
        public void FlushPlayerState() => FlushCalls++;
        public bool PlayerRiding { get; set; }
        public readonly List<(int rowId, string name)> RideOffInteracts = new();
        public bool RideOffForInteract(int rowId, string name) { RideOffInteracts.Add((rowId, name)); return true; }
        public int LocalObjectId { get; set; } = 1234;
        public readonly HashSet<int> MissingItems = new();
        public bool ItemExists(int itemId) => !MissingItems.Contains(itemId);
        public float MasteryInteractionDistance { get; set; } = 300f;

        public readonly Dictionary<int, QuestMaskTable.QuestStatus> Quests = new();
        public QuestMaskTable.QuestStatus QuestStatusOf(int questId) => Quests.GetValueOrDefault(questId);

        public readonly Dictionary<uint, uint> Items = new();
        public bool HasRequiredItem(uint code, int rank, uint consume) => Items.GetValueOrDefault(code) >= consume;

        public readonly HashSet<(uint, ushort)> Effects = new();
        public bool HasAdditionalEffect(uint effectId, ushort level) => Effects.Contains((effectId, level));
        public string AdditionalEffectName(uint effectId, ushort level) => $"effect:{effectId}:{level}";

        public bool IsPartyLeader { get; set; } = true;
        public readonly Dictionary<int, int> Mastery = new();
        public int MasteryGrade(int masteryType) => Mastery.GetValueOrDefault(masteryType);
        /// <summary>The row ids the own house's UGC group lists in privilegeInteract.</summary>
        public readonly HashSet<int> HomePrivilegeRows = new();
        public bool HasHomeInteractPrivilege(int rowId) => HomePrivilegeRows.Contains(rowId);
        public int OwnPvpPoint { get; set; }
        public bool GatherAllowed { get; set; } = true;
        public bool CanGatherRecipe(int recipeId) => GatherAllowed;
        /// <summary>The recipes whose FUN_140b6d470 is 0 (the gathering state effect shows).</summary>
        public readonly HashSet<int> GatherEffectRecipes = new();
        public bool CanShowGatheringEffect(int recipeId) => GatherEffectRecipes.Contains(recipeId);
        public bool AutoGatherBadge { get; set; }
        public bool HasAutoGatherBadge => AutoGatherBadge;
        public Func<int, IReadOnlyDictionary<int, int>, int> LimitStateFn;
        public int GatheringLimitState(int recipeId, IReadOnlyDictionary<int, int> gathered) =>
            LimitStateFn != null ? LimitStateFn(recipeId, gathered) : 0;

        public readonly List<IOutPacket> Sent = new();
        public void Send(IOutPacket packet) => Sent.Add(packet);

        public string Common(int id) => $"common:{id:x}";
        // the additional effect error takes the effect's name as {0}
        public string CommonByKey(string key) => key == "s_interact_err_additional_effect" ? $"key:{key}:{{0}}" : $"key:{key}";
        public string ItemName(uint itemCode) => $"item:{itemCode}";
        public string InteractActionName(int rowId) => $"action:{rowId}";
        public string InteractNoticeText(int nameId) => $"notice:{nameId}:{{0}}";
        public string MasteryTypeName(int type) => $"mtype:{type}";
        public string MasteryGradeName(int type, int value) => $"mgrade:{type}:{value}";

        public readonly List<(string text, int style)> Notices = new();
        public void SystemNotice(string text, int style = 1) => Notices.Add((text, style));
        public readonly List<string> Sounds = new();
        public void PlaySystemSound(string name) => Sounds.Add(name);
        public readonly List<string> ChatNotices = new();
        public void ChatNotice(string text) => ChatNotices.Add(text);

        public ICastingEventListener ActiveListener;
        public string CastCaption;
        public int CastDurationMs;
        public int CastCancels;
        public bool HasBar = true;
        public bool StartCasting(ICastingEventListener listener, string text, int durationMs)
        {
            if (!HasBar) return false;
            ActiveListener = listener;
            CastCaption = text;
            CastDurationMs = durationMs;
            return true;
        }
        public void CancelCasting()
        {
            CastCancels++;
            ActiveListener = null;
        }

        public readonly List<(string anim, bool loop)> Anims = new();
        public int StopAnimCalls;
        public void PlayPlayerAnim(string animName, bool loop) => Anims.Add((animName, loop));
        public void StopPlayerInteractAnim() => StopAnimCalls++;

        public readonly List<(string name, byte state)> StateChanges = new();
        public void OnObjectStateChanged(LiveInteractObject obj) => StateChanges.Add((obj.Name, obj.State));
        public readonly List<(string name, string effect)> StateEffects = new();
        public void OnStateEffectChanged(LiveInteractObject obj, string effect) => StateEffects.Add((obj.Name, effect));
        public readonly List<(string at, string effect, bool on)> ReactionEffects = new();
        public void OnReactionEffect(LiveInteractObject at, string effect, bool on) => ReactionEffects.Add((at?.Name, effect, on));
        public readonly List<(string name, string ani)> ReactObjectAnis = new();
        public void OnReactObjectAni(LiveInteractObject obj, string ani) => ReactObjectAnis.Add((obj.Name, ani));
        public readonly List<(string name, bool on)> Highlights = new();
        public void OnHighlightChanged(LiveInteractObject obj, bool on) => Highlights.Add((obj.Name, on));
        public List<string> FlagTooltip;   // set to record the flag tooltip calls (unset: the zero-allocation polls)
        public Action FlagHidden;           // runs on each hide / show ask (a test wires the real tooltip controller here)
        public Action<string> FlagShown;
        public void HideFlagTooltip() { FlagTooltip?.Add("hide"); FlagHidden?.Invoke(); }
        public void ShowFlagTooltip(string name) { FlagTooltip?.Add("show " + name); FlagShown?.Invoke(name); }
        public readonly List<(string name, string effect)> RemoveEffects = new();
        public void OnObjectRemoveEffect(LiveInteractObject obj, string effect) => RemoveEffects.Add((obj.Name, effect));
        public readonly List<string> Removed = new();
        public void OnObjectRemoved(LiveInteractObject obj) => Removed.Add(obj.Name);
        public readonly List<(string name, string fx)> SuccessEffects = new();
        public void OnObjectSuccessEffect(LiveInteractObject obj, string effectAsset) => SuccessEffects.Add((obj.Name, effectAsset));
        public readonly List<(string swf, string value)> OpenedUis = new();
        /// <summary>The ui class id the swf name finds (0: none); an opened one is open until closed.</summary>
        public int DialogFound = 0x4e8d;
        public readonly HashSet<int> OpenDialogs = new();
        public readonly List<int> ClosedDialogs = new();
        public int OnOpenUiDialog(string swf, string value)
        {
            OpenedUis.Add((swf, value));
            if (DialogFound != 0) OpenDialogs.Add(DialogFound);
            return DialogFound;
        }
        public bool IsDialogClosed(int dialogId) => !OpenDialogs.Contains(dialogId);
        public void CloseDialog(int dialogId) { ClosedDialogs.Add(dialogId); OpenDialogs.Remove(dialogId); }
        public readonly List<(int type, int rowId)> GuideTriggers = new();
        public void OnGuideTrigger(int triggerType, int rowId) => GuideTriggers.Add((triggerType, rowId));
        public readonly List<string> Open = new();
        public void StillOpen(string what) => Open.Add(what);
        public readonly List<(string Name, int Index)> PosterUploads = new();
        public void OpenGuildPosterUpload(string name, int housePosterId) => PosterUploads.Add((name, housePosterId));
        public readonly List<(int PcId, int WeaponId)> OtherHolds = new();
        public bool HoldOtherPcWeapon(int pcId, int weaponId) { OtherHolds.Add((pcId, weaponId)); return true; }
    }

    internal static FieldEntity XblockEntity(string id, int rowId, Vec3 pos)
    {
        var raw = new XEntity { Id = id, ModelName = "MS2InteractObject", Name = "obj_" + id };
        raw.Props["interactID"] = rowId.ToString();
        raw.Props["Position"] = $"{pos.X}, {pos.Y}, {pos.Z}";
        raw.Props["Rotation"] = "0, 0, 0";
        // the map's interact entities are MS2InteractMesh or MS2InteractActor (a mesh kind of any other model does not register)
        var flat = new FlatModel { Name = "MS2InteractMesh" };
        flat.Mixins.Add("MS2InteractObject");
        return new FieldEntity { Raw = raw, Flat = flat };
    }

    internal static InteractObjectTable MakeTable(params InteractObjectRow[] rows) =>
        new(rows.ToDictionary(r => r.Id));

    [Test]
    [GameData]
    public void TableLoadsBothInteractXmlFilesFromRealData()
    {
        var d = DataSets.Dir();
        var packs = PackSet.Shared(d);
        var tbl = InteractObjectTable.Shared(packs);
        Assert.That(tbl.Count, Is.GreaterThan(4000));
        // interactobject.xml (mesh type 1) and interactobject_mastery.xml (gathering type 6)
        var mesh = tbl.Get(10000001);
        Assert.That(mesh, Is.Not.Null);
        Assert.That(mesh.Type, Is.EqualTo(InteractObjectMessage.KindMesh));
        Assert.That(mesh.InteractionDistance, Is.GreaterThan(0));
        var gather = tbl.Get(60001001);
        Assert.That(gather, Is.Not.Null);
        Assert.That(gather.Type, Is.EqualTo(InteractObjectMessage.KindGathering));
        Assert.That(gather.GatheringRecipeId, Is.GreaterThan(0));
        Assert.That(gather.ReactTimeMs, Is.GreaterThan(0));
    }

    [Test]
    public void AFieldLoadGatheringObjectTakesAMasteryMarkAndTheListCountsItsChanges()
    {
        // CInteractGatheringObject::vfunc_1 (interactobject.cpp:1443) registers the field load's gathering objects with the mark too;
        // those are never added by the server (SSG_INTERACT_ADD makes only mesh and billboard objects), so a mark that waited for
        // an added object never showed one
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 600, Type = InteractObjectMessage.KindGathering, InteractionDistance = 200 },
            new InteractObjectRow { Id = 100, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200 });
        var live = new LiveInteractObjects(host, tbl);
        int v0 = live.Version;
        live.Attach(new[] { XblockEntity("gather-1", 600, new Vec3(0, 0, 0)), XblockEntity("mesh-1", 100, new Vec3(500, 0, 0)) });
        var gather = live.ByName("gather-1");
        Assert.That(gather, Is.Not.Null);
        Assert.That(gather.Spawned, Is.False, "a field load object");
        Assert.That(gather.HasMasteryMark, Is.True);
        Assert.That(live.ByName("mesh-1").HasMasteryMark, Is.False);
        Assert.That(live.Version, Is.Not.EqualTo(v0), "the load's adds change the list");
        int v1 = live.Version;
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "gather-1", State = 1, Kind = InteractObjectMessage.KindGathering });
        Assert.That(live.Version, Is.EqualTo(v1), "a state change leaves the list as it is");
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = "gather-1" });
        Assert.That(live.ByName("gather-1"), Is.Null);
        Assert.That(live.Version, Is.Not.EqualTo(v1), "a removal changes the list");
    }

    [Test]
    public void MessagesBeforeAttachAreHeldAndAppliedToLowercaseUuids()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 100, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200 });
        var live = new LiveInteractObjects(host, tbl);

        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeState,
            Name = "AA-BB-CC",
            State = 1,
            Kind = InteractObjectMessage.KindMesh,
        });
        Assert.That(live.All, Is.Empty);

        live.Attach(new[] { XblockEntity("AA-BB-CC", 100, new Vec3(0, 0, 0)) });
        var obj = live.ByName("aa-bb-cc");
        Assert.That(obj, Is.Not.Null);
        Assert.That(obj.Name, Is.EqualTo("aa-bb-cc"));
        Assert.That(obj.State, Is.EqualTo(1));
        Assert.That(live.Poll(new Vec3(50, 0, 0)), Is.True);
        Assert.That(live.Current, Is.SameAs(obj));
    }

    [Test]
    public void AUiObjectsDialogClosesWhenThePlayerWalksAwayOrLeaves()
    {
        // CInteractUIObject::vfunc_2 keeps the opened dialog's id; vfunc_11 closes it past the row's interactionDistance (3D)
        // or with no player, and lets it go once it shows closed
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 400, Type = InteractObjectMessage.KindUi, InteractionDistance = 300, UiSwf = "ItemBreakDialog" });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("ui-1", 400, new Vec3(0, 0, 0)) });
        var msg = new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ui-1", Kind = InteractObjectMessage.KindUi };
        live.Apply(msg);
        var obj = live.All.Single();
        Assert.That(host.OpenedUis, Is.EqualTo(new[] { ("ItemBreakDialog", "") }));
        Assert.That(obj.DialogId, Is.EqualTo(0x4e8d));

        live.Tick(new Vec3(0, 200, 200), false);      // 283 away: within 300
        Assert.That(host.ClosedDialogs, Is.Empty);
        live.Tick(new Vec3(0, 250, 200), false);      // 320 away: the 3D length, not the 2D (250)
        Assert.That(host.ClosedDialogs, Is.EqualTo(new[] { 0x4e8d }));
        Assert.That(obj.DialogId, Is.EqualTo(0x4e8d), "the id goes on the next frame, when the dialog shows closed");
        live.Tick(new Vec3(0, 250, 200), false);
        Assert.That(obj.DialogId, Is.Zero);
        Assert.That(host.ClosedDialogs, Has.Count.EqualTo(1));

        live.Apply(msg);
        host.HasPlayer = false;
        live.Tick(new Vec3(0, 0, 0), false);
        Assert.That(host.ClosedDialogs, Has.Count.EqualTo(2), "no player: closed");

        host.HasPlayer = true;
        host.OpenDialogs.Clear();
        live.Apply(msg);
        host.OpenDialogs.Clear();                     // closed by its own button
        live.Tick(new Vec3(0, 0, 0), false);
        Assert.That(obj.DialogId, Is.Zero);
        Assert.That(host.ClosedDialogs, Has.Count.EqualTo(2));

        host.DialogFound = 0;                         // no dialog for the name: nothing kept
        live.Apply(msg);
        Assert.That(obj.DialogId, Is.Zero);
    }

    [Test]
    public void InstantInteractSendsMode12AndRespectsClientGates()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow
        {
            Id = 200,
            Type = InteractObjectMessage.KindMesh,
            InteractionDistance = 250,
            ReactTimeMs = 0,
            ItemCode = 30000001,
            ItemConsume = 2,
        });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("chest-1", 200, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "chest-1", State = 1, Kind = 1 });

        Assert.That(live.Poll(new Vec3(100, 0, 0)), Is.True);
        Assert.That(live.NearestUsable(new Vec3(100, 0, 0)), Is.False);
        Assert.That(live.Use(new Vec3(100, 0, 0)), Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Notices, Has.Count.EqualTo(1));

        host.Items[30000001] = 2;
        host.Restricted = true;
        Assert.That(live.Poll(new Vec3(100, 0, 0)), Is.False);
        host.Restricted = false;
        Assert.That(live.Poll(new Vec3(100, 0, 0)), Is.True);
        Assert.That(live.NearestUsable(new Vec3(100, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(100, 0, 0)), Is.True);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        var req = host.Sent[0] as InteractObjectCompleteRequest;
        Assert.That(req, Is.Not.Null);
        Assert.That(req.Names, Is.EqualTo(new[] { "chest-1" }));
    }

    static InteractObjectMessage State1(string name, byte kind = 1) =>
        new() { Mode = InteractObjectMessage.ModeState, Name = name, State = 1, Kind = kind };

    [Test]
    public void UseByNameSendsTheSamePacketAsThePollAndUseForTheObjectTheKeyPicks()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 200, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250, ReactTimeMs = 0 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("chest-1", 200, new Vec3(0, 0, 0)) });
        var near = new Vec3(100, 0, 0);

        Assert.That(live.UseByName("chest-1", near, out var why), Is.False, "state 0: not reactable, nothing is sent");
        Assert.That(why, Does.Contain("not reactable"));
        Assert.That(live.UseByName("nobody", near, out why), Is.False);
        Assert.That(why, Does.Contain("no such"));
        Assert.That(host.Sent, Is.Empty);

        live.Apply(State1("chest-1"));
        Assert.That(live.UseByName("CHEST-1", near, out why), Is.True, "any case");
        Assert.That(why, Is.Null);
        var req = (InteractObjectCompleteRequest)host.Sent.Single();
        Assert.That(req.Names, Is.EqualTo(new[] { "chest-1" }));

        // the same wire bytes as the action key's own press
        host.Sent.Clear();
        Assert.That(live.Poll(near), Is.True);
        Assert.That(live.Use(near), Is.True);
        Assert.That(((InteractObjectCompleteRequest)host.Sent.Single()).Names, Is.EqualTo(req.Names));
    }

    [Test]
    public void UseByNameRefusesAnInstantObjectOutOfReachAndSendsNothing()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 200, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250, ReactTimeMs = 0 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("chest-1", 200, new Vec3(0, 0, 0)) });
        live.Apply(State1("chest-1"));
        var far = new Vec3(5000, 0, 0);

        Assert.That(live.UseByName("chest-1", far, out var why), Is.False);
        Assert.That(why, Does.StartWith("out of reach").And.Contain("5000").And.Contain("250"));
        Assert.That(host.Sent, Is.Empty);

        // the one way past the pick is an explicit force, which sends what the client never could from here
        Assert.That(live.UseByName("chest-1", far, out why, force: true), Is.True);
        Assert.That(why, Is.Null);
        Assert.That(host.Sent.Single(), Is.InstanceOf<InteractObjectCompleteRequest>());
    }

    [Test]
    public void UseByNameRefusesATimedObjectOutOfReachWithoutStartingTheCast()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 300, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200, ReactTimeMs = 1500 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("lever-1", 300, new Vec3(0, 0, 0)) });
        live.Apply(State1("lever-1"));

        Assert.That(live.UseByName("lever-1", new Vec3(1600, 0, 0), out var why), Is.False);
        Assert.That(why, Does.StartWith("out of reach"));
        Assert.That(host.Sent, Is.Empty);
        Assert.That(live.IsCasting, Is.False);

        Assert.That(live.UseByName("lever-1", new Vec3(10, 0, 0), out why), Is.True);
        Assert.That(host.Sent.Single(), Is.InstanceOf<InteractObjectStartRequest>());
        Assert.That(live.IsCasting, Is.True);
    }

    [TestCase(0u)]
    [TestCase(1500u)]
    public void NamingTheFartherOfTwoObjectsInReachIsRefusedAndTheNearerOneIsNotSentInItsPlace(uint reactTimeMs)
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 200, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250, ReactTimeMs = reactTimeMs });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("near-1", 200, new Vec3(50, 0, 0)), XblockEntity("far-1", 200, new Vec3(200, 0, 0)) });
        live.Apply(State1("near-1"));
        live.Apply(State1("far-1"));
        var me = new Vec3(0, 0, 0);

        Assert.That(live.UseByName("far-1", me, out var why), Is.False);
        Assert.That(why, Is.EqualTo("another object takes the key: near-1"));
        Assert.That(host.Sent, Is.Empty, "no packet for either object");
        Assert.That(live.IsCasting, Is.False);

        Assert.That(live.UseByName("near-1", me, out why), Is.True);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        if (reactTimeMs == 0) Assert.That(((InteractObjectCompleteRequest)host.Sent[0]).Names, Is.EqualTo(new[] { "near-1" }));
        else Assert.That(host.Sent[0], Is.InstanceOf<InteractObjectStartRequest>());
    }

    [Test]
    public void UseByNameRefusesWhileInteractionIsRestricted()
    {
        var host = new Host { Restricted = true };
        var tbl = MakeTable(new InteractObjectRow { Id = 200, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250, ReactTimeMs = 0 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("chest-1", 200, new Vec3(0, 0, 0)) });
        live.Apply(State1("chest-1"));
        Assert.That(live.UseByName("chest-1", new Vec3(10, 0, 0), out var why), Is.False);
        Assert.That(why, Does.Contain("restricted"));
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void UseByNameOnAGatheringObjectFollowsTheGatheringPick()
    {
        var host = new Host();   // the mastery distance is 300
        var tbl = MakeTable(
            new InteractObjectRow { Id = 600, Type = InteractObjectMessage.KindGathering, InteractionDistance = 150, ReactTimeMs = 500, GatheringRecipeId = 30000001 },
            new InteractObjectRow { Id = 100, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250, ReactTimeMs = 0 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("ore-1", 600, new Vec3(0, 0, 0)), XblockEntity("chest-1", 100, new Vec3(100, 0, 0)) });
        live.Apply(State1("ore-1", InteractObjectMessage.KindGathering));
        live.Apply(State1("chest-1"));

        // the gathering action takes the key before the interact action: the chest is not the pick while the ore is in range
        Assert.That(live.UseByName("chest-1", new Vec3(50, 0, 0), out var why), Is.False);
        Assert.That(why, Is.EqualTo("another object takes the key: ore-1"));
        Assert.That(host.Sent, Is.Empty);

        // beyond the mastery distance the ore is out of reach
        Assert.That(live.UseByName("ore-1", new Vec3(900, 0, 0), out why), Is.False);
        Assert.That(why, Does.StartWith("out of reach").And.Contain("300"));
        Assert.That(host.Sent, Is.Empty);

        Assert.That(live.UseByName("ore-1", new Vec3(50, 0, 0), out why), Is.True);
        Assert.That(host.Sent.OfType<InteractObjectStartRequest>().Count(), Is.EqualTo(1));
        Assert.That(live.IsCasting, Is.True);
    }

    [Test]
    public void ASpawnedObjectIsSentBackUnderTheNameTheServerGaveIt()
    {
        // The spawn (mode 9) keeps the packet's name as sent (SetName(strName), scenestategame.cpp:6394); only a map
        // entity's UUID is lowered (interactobject.cpp:365-366). A server that names a chest "EventCreate_..." finds
        // it again only under that exact name.
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 11000004, Type = InteractObjectMessage.KindMesh, InteractionDistance = 250 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(System.Array.Empty<FieldEntity>());
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd, Name = "EventCreate_1907448", State = 1, Kind = 1, RowId = 11000004,
            Model = "MS2InteractActor", Anim = "interaction_chestA_01", AssetA = "Opened_A", AssetB = "Idle_A",
        });

        Assert.That(live.ByName("eventcreate_1907448"), Is.SameAs(live.ByName("EventCreate_1907448")), "found under either case");
        Assert.That(live.Poll(new Vec3(100, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(100, 0, 0)), Is.True);
        Assert.That(((InteractObjectCompleteRequest)host.Sent.Single()).Names, Is.EqualTo(new[] { "EventCreate_1907448" }));
    }

    [Test]
    public void MountedTimedInteractRidesOffFirstAndEntersTheCastWhenTheServerAnswers()
    {
        // actionkeyobject.cpp:1572-1590 + mypc.cpp:3402-3412: the mounted player gets off, then the ResponseRide starts the interaction
        var host = new Host { PlayerRiding = true };
        var tbl = MakeTable(new InteractObjectRow
        {
            Id = 300, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200, ReactTimeMs = 1500,
            ReactAnis = new[] { "Object_React_B" },
        });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("lever-1", 300, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "lever-1", State = 1, Kind = 1 });
        Assert.That(live.Poll(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(host.RideOffInteracts, Is.EqualTo(new[] { (300, "lever-1") }));
        Assert.That(live.IsCasting, Is.False, "nothing starts before the ride-off answer");
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Anims, Is.Empty);

        host.PlayerRiding = false;
        Assert.That(live.EnterAfterRideOff(300, "lever-1", new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.IsCasting, Is.True);
        Assert.That(host.Anims, Is.EqualTo(new[] { ("Object_React_B", true) }));
        Assert.That(host.Sent.Single(), Is.InstanceOf<InteractObjectStartRequest>());
        Assert.That(live.EnterAfterRideOff(0, "lever-1", new Vec3(10, 0, 0)), Is.False, "row id 0 starts nothing");
        Assert.That(live.EnterAfterRideOff(300, "gone", new Vec3(10, 0, 0)), Is.False, "an unknown name starts nothing");
    }

    [Test]
    public void TimedInteractSendsMode11PlaysAnimCastsAndCompletesWithMode12()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow
        {
            Id = 300,
            Type = InteractObjectMessage.KindMesh,
            InteractionDistance = 200,
            ReactTimeMs = 1500,
            ReactAnis = new[] { "Object_React_B" },
        });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("lever-1", 300, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "lever-1", State = 1, Kind = 1 });

        Assert.That(live.Poll(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.IsCasting, Is.True);
        Assert.That(host.CastCaption, Is.EqualTo("action:300"));
        Assert.That(host.CastDurationMs, Is.EqualTo(1500));
        // StateInteraction 0x8a plays the react animation on the KF's own cycle and holds it until the bar ends (GitHub issue #76)
        Assert.That(host.Anims, Is.EqualTo(new[] { ("Object_React_B", true) }));
        Assert.That(host.Sent.Single(), Is.InstanceOf<InteractObjectStartRequest>());
        Assert.That(((InteractObjectStartRequest)host.Sent[0]).Names, Is.EqualTo(new[] { "lever-1" }));

        // casting finishes -> Tick sends mode 0x0c and adds guide trigger 9
        live.OnCastingFinished();
        live.Tick(new Vec3(10, 0, 0), playerMoved: false);
        Assert.That(live.IsCasting, Is.False);
        Assert.That(host.StopAnimCalls, Is.EqualTo(1));
        Assert.That(host.Sent, Has.Count.EqualTo(2));
        Assert.That(((InteractObjectCompleteRequest)host.Sent[1]).Names, Is.EqualTo(new[] { "lever-1" }));
        Assert.That(host.GuideTriggers, Is.EqualTo(new[] { (9, 300) }));
    }

    /// <summary>CInteractGuildPosterObject::vfunc_10 (@0x141402dd0, interactobject.cpp:1600): a usable poster opens the
    /// guild poster upload with its object name and house poster id (OpenGuildPosterUpload) and sends no complete packet; the
    /// instant one flushes the player state first (actionkeyobject.cpp:1591-1600), the timed one opens it at the cast's end
    /// before guide trigger 9 (stateinteractdata.cpp:471-485).</summary>
    [Test]
    public void AGuildPosterOpensTheUploadWithItsNameAndPosterIdAndSendsNoComplete()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 700, Type = InteractObjectMessage.KindGuildPoster, InteractionDistance = 250, HousePosterId = 4 },
            new InteractObjectRow { Id = 701, Type = InteractObjectMessage.KindGuildPoster, InteractionDistance = 250, HousePosterId = 9,
                ReactTimeMs = 1000 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("poster-1", 700, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "poster-1", State = 1, Kind = 7 });

        Assert.That(live.Poll(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.False);
        Assert.That(host.PosterUploads, Is.EqualTo(new[] { ("poster-1", 4) }));
        Assert.That(host.Sent, Is.Empty, "the poster's vfunc_10 sends no InteractObject packet");
        Assert.That(host.FlushCalls, Is.EqualTo(1));
        Assert.That(host.Open, Is.Empty);

        host.Shutdown.Add((host.FieldId, 700));
        live.Poll(new Vec3(10, 0, 0));
        live.Use(new Vec3(10, 0, 0));
        Assert.That(host.PosterUploads, Has.Count.EqualTo(1), "vfunc_4 refuses: no upload");

        live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("poster-2", 701, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "poster-2", State = 1, Kind = 7 });
        Assert.That(live.Poll(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(host.Sent.Single(), Is.InstanceOf<InteractObjectStartRequest>());
        live.OnCastingFinished();
        live.Tick(new Vec3(10, 0, 0), playerMoved: false);
        Assert.That(host.PosterUploads, Is.EqualTo(new[] { ("poster-1", 4), ("poster-2", 9) }));
        Assert.That(host.Sent, Has.Count.EqualTo(1), "no complete packet after the cast");
        Assert.That(host.GuideTriggers, Is.EqualTo(new[] { (9, 701) }));
    }

    static QuestMaskTable.Mask Taken(int q) { var m = new QuestMaskTable.Mask(); m.Ranges.Add(new QuestMaskTable.Range(q, 1, q, 1)); return m; }

    /// <summary>StateInteraction::CreateReactionEffect (@0x1417d22f0, stateinteractdata.cpp:488-515): entering the state 0x8a spawns
    /// the picked row's interaction effect at the nearest reactable object (the closer one, not the picked), when the row's interaction
    /// mask holds; the state's end (cast finished, cancelled, or the player moved) stops it. A row with no effect, or a failed
    /// interaction mask, spawns none.</summary>
    [Test]
    public void TheInteractionEffectPlaysAtTheNearestObjectUntilTheStateEnds()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 400, Type = 1, InteractionDistance = 300, ReactTimeMs = 1500, EffectInteraction = "fx_use.xml" },
            new InteractObjectRow { Id = 401, Type = 1, InteractionDistance = 300, ReactTimeMs = 1500 },
            new InteractObjectRow { Id = 402, Type = 1, InteractionDistance = 300, ReactTimeMs = 1500, EffectInteraction = "fx_masked.xml", MaskInteraction = Taken(77) });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("far", 400, new Vec3(0, 0, 0)), XblockEntity("near", 401, new Vec3(40, 0, 0)),
            XblockEntity("masked", 402, new Vec3(500, 0, 0)),
        });
        foreach (var n in new[] { "far", "near", "masked" })
            live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = n, State = 1, Kind = 1 });

        // the picked "far" row has the effect; the player stands beside "near", the nearest reactable one
        var at = new Vec3(30, 0, 0);
        Assert.That(live.Poll(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.Use(at), Is.True);
        Assert.That(host.ReactionEffects, Is.EqualTo(new[] { ("near", "fx_use.xml", true) }));
        live.OnCastingFinished();
        live.Tick(at, playerMoved: false);
        Assert.That(host.ReactionEffects.Last(), Is.EqualTo(((string)null, "", false)), "the cast ended: the state stops its effect");
        Assert.That(host.ReactionEffects, Has.Count.EqualTo(2));

        // cancelled by moving: stopped once
        host.ReactionEffects.Clear();
        Assert.That(live.Poll(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.Use(at), Is.True);
        live.Tick(at, playerMoved: true);
        Assert.That(host.ReactionEffects, Is.EqualTo(new (string, string, bool)[] { ("near", "fx_use.xml", true), (null, "", false) }));
        live.CancelCast();
        Assert.That(host.ReactionEffects, Has.Count.EqualTo(2), "nothing is up to stop twice");

        // the interaction mask: its quest not taken, no effect; taken, the effect
        host.ReactionEffects.Clear();
        var far = new Vec3(480, 0, 0);
        Assert.That(live.Poll(far), Is.True);
        Assert.That(live.Use(far), Is.True);
        Assert.That(host.ReactionEffects, Is.Empty, "the interaction mask fails");
        live.CancelCast();
        host.Quests[77] = QuestMaskTable.QuestStatus.Active;
        Assert.That(live.Poll(far), Is.True);
        Assert.That(live.Use(far), Is.True);
        Assert.That(host.ReactionEffects, Is.EqualTo(new[] { ("masked", "fx_masked.xml", true) }));

        // a row with no effect starts none
        live.CancelCast();
        host.ReactionEffects.Clear();
        Assert.That(live.Poll(new Vec3(40, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(40, 0, 0)), Is.True);
        Assert.That(host.ReactionEffects, Is.Empty);
    }

    /// <summary>CInteractMeshObject::PlayReactAni (@0x1413ff840, interactobject.cpp:936-937), called by CInteractMeshObject::vfunc_8 and
    /// by SendInteractObjectMode11 for each gathering object it sent: the row's reactObjectAni, also for an object vfunc_4 refuses.</summary>
    [Test]
    public void TheObjectsReactAniPlaysWhenTheStateStarts()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 410, Type = 1, InteractionDistance = 300, ReactTimeMs = 1500, ReactObjectAni = "Bore_A" },
            new InteractObjectRow { Id = 411, Type = 1, InteractionDistance = 300, ReactTimeMs = 1500, ReactObjectAni = "on", MaskUse = Taken(88) });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("a", 410, new Vec3(0, 0, 0)), XblockEntity("b", 411, new Vec3(1000, 0, 0)) });
        foreach (var n in new[] { "a", "b" })
            live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = n, State = 1, Kind = 1 });

        Assert.That(live.Poll(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(host.ReactObjectAnis, Is.EqualTo(new[] { ("a", "Bore_A") }));

        // an object its use mask refuses is not picked at all
        live.CancelCast();
        host.ReactObjectAnis.Clear();
        Assert.That(live.Poll(new Vec3(1000, 0, 0)), Is.False, "nothing is in range of the player there");
        host.Quests[88] = QuestMaskTable.QuestStatus.Active;
        Assert.That(live.Poll(new Vec3(1000, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(1000, 0, 0)), Is.True);
        Assert.That(host.ReactObjectAnis, Is.EqualTo(new[] { ("b", "on") }));

        // CInteractMeshObject::vfunc_8 (interactobject.cpp:828-832) plays the react ani after CInteractObject::vfunc_8 even
        // when vfunc_4 refuses the object (here: shut down) and no 0x0b is sent
        live.CancelCast();
        host.ReactObjectAnis.Clear();
        host.Shutdown.Add((host.FieldId, 410));
        int sent = host.Sent.Count;
        Assert.That(live.Poll(new Vec3(10, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(host.Sent, Has.Count.EqualTo(sent), "a refused object sends no start");
        Assert.That(host.ReactObjectAnis, Is.EqualTo(new[] { ("a", "Bore_A") }));
    }

    [Test]
    public void TimedInteractCancelsWhenPlayerMovesOrLeavesRange()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 301, Type = 1, InteractionDistance = 150, ReactTimeMs = 2000 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("box-1", 301, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "box-1", State = 1, Kind = 1 });

        live.Poll(new Vec3(0, 0, 0));
        Assert.That(live.Use(new Vec3(0, 0, 0)), Is.True);
        live.Tick(new Vec3(0, 0, 0), playerMoved: true);
        Assert.That(live.IsCasting, Is.False);
        Assert.That(host.CastCancels, Is.EqualTo(1));
        Assert.That(host.StopAnimCalls, Is.EqualTo(1));
        Assert.That(host.Sent, Has.Count.EqualTo(1)); // only mode 0x0b, never mode 0x0c
    }

    /// <summary>CInteractGatheringObject::vfunc_6 (interactobject.cpp:1495-1501): with a MasteryReduce event the gathering cast
    /// is the row's reactTime through Apply, and the caption is s_action_gathering with the event's text after it.</summary>
    [Test]
    public void AMasteryReduceEventShortensTheGatheringCastAndAddsItsText()
    {
        var host = new Host { NowMs = 10_000, MasteryInteractionDistance = 300 };
        var tbl = MakeTable(new InteractObjectRow { Id = 600, Type = InteractObjectMessage.KindGathering, InteractionDistance = 300, ReactTimeMs = 3000 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("ore-1", 600, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeStates, Entries = new List<InteractObjectMessage.StateEntry> { new("ore-1", 1, 6, 0) } });
        live.MasteryReduce.Apply(new GameEventMessage(1, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false)
            { MasteryReduceEvents = new[] { new MasteryReduceEvent(9, 15000) } });
        Assert.That(live.Poll(new Vec3(20, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(20, 0, 0)), Is.True);
        Assert.That(host.CastDurationMs, Is.EqualTo(2000), "3000 / 1.5");
        Assert.That(host.CastCaption, Is.EqualTo("key:s_action_gathering" + "key:s_mastery_reduce_event"));

        host.HasBar = false;
        live.CancelCast();
        Assert.That(live.Use(new Vec3(20, 0, 0)), Is.True);
        live.Tick(new Vec3(20, 0, 0), false);
        host.NowMs += 1999;
        live.Tick(new Vec3(20, 0, 0), false);
        Assert.That(host.Sent.OfType<InteractObjectCompleteRequest>(), Is.Empty, "no bar: the shortened time still runs");
        host.NowMs += 1;
        live.Tick(new Vec3(20, 0, 0), false);
        Assert.That(host.Sent.OfType<InteractObjectCompleteRequest>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void TheOwnInteractionStateCarriesItsSubRowAndAnimationForTheSyncRecords()
    {
        // StateInteractData::vfunc_1 (@0x1417d0cb0) writes m_nObjectId and m_strAnim into the own record; the cast is sub 0x8a
        // with the reaction's random ReactAnis name, the gather message's state (interactobject.cpp:1450-1469) 0x8b / 0x8c with
        // no name, held until the result's animation ends (EndOfSequence, stateinteractdata.cpp:412-425)
        var host = new Host { NowMs = 10_000, MasteryInteractionDistance = 300 };
        var tbl = MakeTable(new InteractObjectRow
        {
            Id = 600, Type = InteractObjectMessage.KindGathering, InteractionDistance = 300, ReactTimeMs = 1000, ResetTimeMs = 5000,
            ReactAnis = new[] { "Mining_A" }, SuccessAni = "Mining_Success", FailAni = "Mining_Fail",
        });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("ore-1", 600, new Vec3(0, 0, 0)), XblockEntity("ore-2", 600, new Vec3(100, 0, 0)) });
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeStates,
            Entries = new List<InteractObjectMessage.StateEntry> { new("ore-1", 1, 6, 0), new("ore-2", 1, 6, 0) },
        });
        Assert.That(live.OwnSub, Is.EqualTo(0));
        Assert.That(live.Poll(new Vec3(20, 0, 0)), Is.True);
        Assert.That(live.Use(new Vec3(20, 0, 0)), Is.True);
        Assert.That((live.OwnSub, live.OwnRow, live.OwnAnim), Is.EqualTo((0x8a, 600, "Mining_A")));

        live.OnCastingFinished();
        live.Tick(new Vec3(20, 0, 0), playerMoved: false);
        Assert.That(live.OwnSub, Is.EqualTo(0), "the cast's end returns to the idle");

        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore-1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That((live.OwnSub, live.OwnRow, live.OwnAnim), Is.EqualTo((0x8b, 600, "")));
        live.EndOwnResult();
        Assert.That(live.OwnSub, Is.EqualTo(0));

        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore-2", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        Assert.That(live.OwnSub, Is.EqualTo(0x8c));
        live.EndOwnResult();
        Assert.That(live.OwnSub, Is.EqualTo(0));
    }

    /// <summary>GMS2 multi-node gathering: StateInteraction::Enter (@0x140c6e910) sends 0x0b for the targeted node only, and
    /// StateInteraction::Complete (@0x140c6f370, loop @0x140c6f400..0x140c6f4e7) sends one 0x0c per usable gathering node in reach.</summary>
    [Test]
    public void Gms2MultiNodeGatheringSendsTargetOnStartAndOneCompletePerNode()
    {
        var host = new Host { NowMs = 10_000, MasteryInteractionDistance = 300 };
        var tbl = MakeTable(new InteractObjectRow { Id = 600, Type = InteractObjectMessage.KindGathering, InteractionDistance = 300, ReactTimeMs = 1000 });
        var live = new LiveInteractObjects(host, tbl) { SingleNameInteract = true };
        // ore-1 is first in list (distance 100), ore-2 is closer to player (distance 10) so ore-2 is the polled target
        live.Attach(new[] { XblockEntity("ore-1", 600, new Vec3(100, 0, 0)), XblockEntity("ore-2", 600, new Vec3(10, 0, 0)) });
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeStates,
            Entries = new List<InteractObjectMessage.StateEntry> { new("ore-1", 1, 6, 0), new("ore-2", 1, 6, 0) },
        });
        Assert.That(live.Poll(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.Current.Name, Is.EqualTo("ore-2"));
        Assert.That(live.Use(new Vec3(0, 0, 0)), Is.True);

        var starts = host.Sent.OfType<InteractObjectStartRequest>().ToList();
        Assert.That(starts, Has.Count.EqualTo(1));
        Assert.That(starts[0].Names, Is.EqualTo(new[] { "ore-2" }), "GMS2 start sends only the targeted node");

        live.OnCastingFinished();
        live.Tick(new Vec3(0, 0, 0), playerMoved: false);
        var completes = host.Sent.OfType<InteractObjectCompleteRequest>().ToList();
        Assert.That(completes, Has.Count.EqualTo(2), "GMS2 complete sends one packet per usable gathering node in reach");
        Assert.That(completes.SelectMany(c => c.Names), Is.EqualTo(new[] { "ore-1", "ore-2" }));
        Assert.That(completes.All(c => c.Names.Count == 1), Is.True);
    }

    [Test]
    public void GatheringMultiTargetSendRespawnAndSuccessFailAnims()
    {
        var host = new Host { NowMs = 10_000, MasteryInteractionDistance = 300 };
        var tbl = MakeTable(new InteractObjectRow
        {
            Id = 600,
            Type = InteractObjectMessage.KindGathering,
            InteractionDistance = 300,
            ReactTimeMs = 1000,
            ResetTimeMs = 5000,
            GatheringRecipeId = 777,
            ReactAnis = new[] { "Mining_A" },
            SuccessAni = "Mining_Success",
            FailAni = "Mining_Fail",
        });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("ore-1", 600, new Vec3(0, 0, 0)),
            XblockEntity("ore-2", 600, new Vec3(100, 0, 0)),
            XblockEntity("ore-far", 600, new Vec3(900, 0, 0)),
        });
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeStates,
            Entries = new List<InteractObjectMessage.StateEntry>
            {
                new("ore-1", 1, 6, 0),
                new("ore-2", 1, 6, 0),
                new("ore-far", 1, 6, 0),
            }
        });

        Assert.That(live.Poll(new Vec3(20, 0, 0)), Is.True);
        Assert.That(live.IsGatheringCurrent, Is.True);
        Assert.That(live.Use(new Vec3(20, 0, 0)), Is.True);
        Assert.That(host.CastCaption, Is.EqualTo("key:s_action_gathering"));
        Assert.That(((InteractObjectStartRequest)host.Sent[0]).Names, Is.EqualTo(new[] { "ore-1", "ore-2" }));
        Assert.That(host.CastDurationMs, Is.EqualTo(1000));

        live.OnCastingFinished();
        live.Tick(new Vec3(20, 0, 0), playerMoved: false);
        Assert.That(((InteractObjectCompleteRequest)host.Sent[1]).Names, Is.EqualTo(new[] { "ore-1", "ore-2" }));

        // mode 5 success increments recipe count, plays successAni, enters respawn cooldown
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeMessage,
            Name = "ore-1",
            Kind = InteractObjectMessage.KindGathering,
            GatherType = 0,
            GatherCount = 2,
        });
        Assert.That(live.ByName("ore-1").State, Is.EqualTo(0));
        Assert.That(live.ByName("ore-1").RespawnTickMs, Is.EqualTo(15_000));
        Assert.That(live.GatherCounts[777], Is.EqualTo(2));
        Assert.That(host.Anims[^1], Is.EqualTo(("Mining_Success", false)));

        // mode 5 failure plays failAni without incrementing count
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeMessage,
            Name = "ore-2",
            Kind = InteractObjectMessage.KindGathering,
            GatherType = 1,
            GatherCount = 0,
        });
        Assert.That(live.GatherCounts[777], Is.EqualTo(2));
        Assert.That(host.Anims[^1], Is.EqualTo(("Mining_Fail", false)));

        // Tick restores state 1 once NowMs >= RespawnTickMs
        host.NowMs = 15_000;
        live.Tick(new Vec3(20, 0, 0), playerMoved: false);
        Assert.That(live.ByName("ore-1").State, Is.EqualTo(1));
        Assert.That(live.ByName("ore-1").RespawnTickMs, Is.EqualTo(0));
    }

    [Test]
    public void ModesAddRemoveResultAndNoticeMatchClient()
    {
        var host = new Host { Channel = 2, FieldId = 20000062 };
        var tbl = MakeTable(
            new InteractObjectRow { Id = 10, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200, EffectSuccess = "fx_ok.nif", ItemCode = 999 },
            new InteractObjectRow { Id = 20, Type = InteractObjectMessage.KindTelescope, InteractionDistance = 200, Collection = 1 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("tel-1", 20, new Vec3(0, 0, 0)) });

        // mode 9 adds dynamic mesh
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd,
            Name = "dyn-1",
            State = 1,
            Kind = InteractObjectMessage.KindMesh,
            RowId = 10,
            Position = new Vector3(10, 20, 30),
            Model = "MS2InteractMesh",
        });
        Assert.That(live.ByName("dyn-1"), Is.Not.Null);
        // an entity model other than MS2InteractMesh / MS2InteractActor makes no object (scenestategame.cpp:6332-6368)
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeAdd,
            Name = "dyn-2",
            State = 1,
            Kind = InteractObjectMessage.KindMesh,
            RowId = 10,
            Model = "MS2InteractObject",
        });
        Assert.That(live.ByName("dyn-2"), Is.Null);

        // mode 13 result 0 -> success effect; telescope collection notice fires once
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 0, Name = "dyn-1", Kind = 1 });
        Assert.That(host.SuccessEffects, Is.EqualTo(new[] { ("dyn-1", "fx_ok.nif") }));
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 0, Name = "tel-1", Kind = 2 });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 0, Name = "tel-1", Kind = 2 });
        Assert.That(host.Notices, Is.EqualTo(new[] { ("common:897", 3) }));
        Assert.That(host.Sounds, Is.EqualTo(new[] { "Telescope_Find" }), "with the notice (scenestategame.cpp:6261)");

        // mode 13 result 4 -> missing item notice; 6 & 12 silent
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 4, Name = "dyn-1", Kind = 1 });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 6, Name = "dyn-1", Kind = 1 });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeResult, Result = 12, Name = "dyn-1", Kind = 1 });
        Assert.That(host.Notices, Has.Count.EqualTo(2));

        // mode 14 notice: same channel & map -> system notice style 10; other -> chat notice
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeNotice, Channel = 2, MapId = 20000062, NameId = 5, NoticeArg = "Alice" });
        Assert.That(host.Notices[^1], Is.EqualTo(("notice:5:Alice", 10)));
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeNotice, Channel = 9, MapId = 20000062, NameId = 5, NoticeArg = "Bob" });
        Assert.That(host.ChatNotices, Is.EqualTo(new[] { "notice:5:Bob" }));

        // mode 10 remove
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = "dyn-1", Effect = "fx_gone.nif" });
        Assert.That(live.ByName("dyn-1"), Is.Null);
        Assert.That(host.RemoveEffects, Is.EqualTo(new[] { ("dyn-1", "fx_gone.nif") }), "the remove's own one-shot, not the success effect");
        Assert.That(host.Removed, Is.EqualTo(new[] { "dyn-1" }));
    }

    // Unk_ActionKeyManager::Update polls its CRBMap by ascending key: GatheringAction (4) before InteractAction (0x12);
    // the billboard action (0x18) takes a kind 8 pick that InteractAction's vfunc_13 refuses (actionkeyobject.cpp:549, 1523, 2591)
    [Test]
    public void GatheringPollsBeforeInteractAndBillBoardOnlyThroughItsAction()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 1, Type = 1, InteractionDistance = 200 },
            new InteractObjectRow { Id = 2, Type = 6, InteractionDistance = 300 },
            new InteractObjectRow { Id = 8, Type = 8, InteractionDistance = 200 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("mesh", 1, new Vec3(10, 0, 0)),
            XblockEntity("ore", 2, new Vec3(150, 0, 0)),
            XblockEntity("board", 8, new Vec3(1000, 0, 0)),
        });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });

        // the mesh is nearer, but the gathering action comes first
        Assert.That(live.Poll(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.Current, Is.SameAs(live.ByName("ore")));
        Assert.That(live.IsGatheringCurrent, Is.True);

        // at the billboard: the interact poll refuses kind 8, the billboard poll takes it
        Assert.That(live.Poll(new Vec3(990, 0, 0)), Is.False);
        Assert.That(live.PollBillBoard(new Vec3(990, 0, 0)), Is.True);
        Assert.That(live.Current, Is.SameAs(live.ByName("board")));
    }

    // InteractAction::vfunc_1 (actionkeyobject.cpp:1456-1478) and GatheringAction (:2485) call CInteractObject::SetVisible
    // (interactobject.cpp:485-494) on every poll: the pick in range gets the entity's highlight, the one it replaced and one
    // out of range lose it (SetEntityHighlight, util.cpp:1426-1435); the drawn side hears each change once
    // InteractAction::vfunc_1 (@0x140958120, actionkeyobject.cpp:1456-1478): a changed pick first hides the guild flag tooltip
    // (UIGuildFlagTooltip::HideTooltip), every poll that keeps or takes a pick asks it to show that pick's name (ShowTooltip,
    // which ignores the ask while one shows); a rejected kind and nothing in range ask no show
    [Test]
    public void TheActionKeysPickHidesAndShowsTheGuildFlagTooltip()
    {
        var host = new Host { FlagTooltip = new() };
        var tbl = MakeTable(
            new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, InteractionDistance = 200 },
            new InteractObjectRow { Id = 2, Type = 1, InteractionDistance = 200 },
            new InteractObjectRow { Id = 3, Type = 6, InteractionDistance = 300 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("flag", 1, new Vec3(10, 0, 0)),
            XblockEntity("lever", 2, new Vec3(400, 0, 0)),
            XblockEntity("ore", 3, new Vec3(1000, 0, 0)),
        });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });

        Assert.That(live.PollInteractAction(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.PollInteractAction(new Vec3(0, 0, 0)), Is.True);
        Assert.That(host.FlagTooltip, Is.EqualTo(new[] { "show flag", "show flag" }), "each poll asks for its pick");
        Assert.That(live.ByName("flag").Display, Is.Not.Null, "a display image has its ranking fields");
        Assert.That(live.ByName("lever").Display, Is.Null);

        host.FlagTooltip.Clear();
        Assert.That(live.PollInteractAction(new Vec3(390, 0, 0)), Is.True);
        Assert.That(host.FlagTooltip, Is.EqualTo(new[] { "hide", "show lever" }), "the changed pick hides first");

        host.FlagTooltip.Clear();
        Assert.That(live.PollInteractAction(new Vec3(5000, 0, 0)), Is.False);
        Assert.That(host.FlagTooltip, Is.EqualTo(new[] { "hide" }), "nothing in range");
        live.LeaveAction(billBoard: false);   // the action key manager's vfunc_3 once the current action changed (actionkeyobject.cpp:577)

        host.FlagTooltip.Clear();
        Assert.That(live.PollInteractAction(new Vec3(1000, 0, 0)), Is.False);
        Assert.That(host.FlagTooltip, Is.Empty, "a gathering object is not the interact action's: no show; vfunc_3 emptied the object name, so no hide either");
    }

    /// <summary>InteractAction::vfunc_3 (@0x140958cb0, actionkeyobject.cpp:1501-1509): the pick's name is emptied only while
    /// FindProp still finds the object, so the polls after it find no previous pick to hide (vfunc_1, :1456-1478). The
    /// billboard action keeps its own pick.</summary>
    [Test]
    public void LeavingTheActionForgetsThePickOnlyWhileItsObjectIsInTheField()
    {
        var host = new Host { FlagTooltip = new() };
        var tbl = MakeTable(
            new InteractObjectRow { Id = 1, Type = InteractObjectMessage.KindDisplayImage, InteractionDistance = 200 },
            new InteractObjectRow { Id = 2, Type = InteractObjectMessage.KindBillBoard, InteractionDistance = 200 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("flag", 1, new Vec3(10, 0, 0)), XblockEntity("board", 2, new Vec3(1000, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });

        Assert.That(live.PollInteractAction(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.PollBillBoard(new Vec3(1000, 0, 0)), Is.True);
        Assert.That(live.ActionPick(false), Is.SameAs(live.ByName("flag")));
        Assert.That(live.ActionPick(true), Is.SameAs(live.ByName("board")));

        live.LeaveAction(billBoard: false);
        Assert.That(live.ActionPick(false), Is.Null, "the interact action forgot its pick");
        Assert.That(live.ActionPick(true), Is.SameAs(live.ByName("board")), "the billboard action keeps its own");

        // without a pick, walking off hides nothing: the hide ran in the poll that lost the pick, once
        host.FlagTooltip.Clear();
        for (int i = 0; i < 5; i++) Assert.That(live.PollInteractAction(new Vec3(5000, 0, 0)), Is.False);
        Assert.That(host.FlagTooltip, Is.Empty);
    }

    [Test]
    public void TheActionKeysPickGainsAndLosesItsHighlightOnceAChange()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 1, Type = 1, InteractionDistance = 200 },
            new InteractObjectRow { Id = 2, Type = 6, InteractionDistance = 300 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("near", 1, new Vec3(10, 0, 0)),
            XblockEntity("next", 1, new Vec3(400, 0, 0)),
            XblockEntity("ore", 2, new Vec3(1000, 0, 0)),
        });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });

        Assert.That(live.Poll(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.Poll(new Vec3(0, 0, 0)), Is.True);
        Assert.That(host.Highlights, Is.EqualTo(new[] { ("near", true) }), "the pick in range, once");
        Assert.That(live.ByName("near").Highlighted, Is.True);

        host.Highlights.Clear();
        Assert.That(live.Poll(new Vec3(390, 0, 0)), Is.True);
        Assert.That(host.Highlights, Is.EqualTo(new[] { ("near", false), ("next", true) }), "the replaced pick loses it first");

        host.Highlights.Clear();
        Assert.That(live.Poll(new Vec3(5000, 0, 0)), Is.False);
        Assert.That(host.Highlights, Is.EqualTo(new[] { ("next", false) }), "nothing in range");

        host.Highlights.Clear();
        Assert.That(live.Poll(new Vec3(1000, 0, 0)), Is.True);
        Assert.That(live.Poll(new Vec3(5000, 0, 0)), Is.False);
        Assert.That(host.Highlights, Is.EqualTo(new[] { ("ore", true), ("ore", false) }), "a gathering object in and out of range");
        Assert.That(live.All.Count(o => o.Highlighted), Is.Zero);
    }

    // FUN_1417d25e0 (stateinteractdata.cpp:518-541): a row without reactAni plays nothing; "Object_React_A" is for no row
    [Test]
    public void TimedInteractWithoutReactAniPlaysNoMotion()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow { Id = 302, Type = 1, InteractionDistance = 150, ReactTimeMs = 1000 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("door-1", 302, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "door-1", State = 1, Kind = 1 });

        live.Poll(new Vec3(0, 0, 0));
        Assert.That(live.Use(new Vec3(0, 0, 0)), Is.True);
        Assert.That(live.IsCasting, Is.True);
        Assert.That(host.Anims, Is.Empty);
    }

    // InteractAction::vfunc_2 (actionkeyobject.cpp:1549-1556): one missing additional effect is named by
    // FUN_141812290(id, level, "name"), not by its id
    [Test]
    public void MissingAdditionalEffectNoticeNamesTheEffect()
    {
        var host = new Host();
        var tbl = MakeTable(new InteractObjectRow
        {
            Id = 303, Type = 1, InteractionDistance = 150, ReactTimeMs = 0,
            ConditionEffects = new (uint, ushort)[] { (90000123, 2) },
        });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("altar-1", 303, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "altar-1", State = 1, Kind = 1 });

        live.Poll(new Vec3(0, 0, 0));
        Assert.That(live.Use(new Vec3(0, 0, 0)), Is.False);
        Assert.That(host.Notices, Is.EqualTo(new[] { ("key:s_interact_err_additional_effect:effect:90000123:2", 1) }));
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void PollAndTickAreZeroAllocationPerFrame()
    {
        var host = new Host();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 1, Type = 1, InteractionDistance = 200 },
            new InteractObjectRow { Id = 2, Type = 6, InteractionDistance = 300 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("m1", 1, new Vec3(50, 0, 0)),
            XblockEntity("g1", 2, new Vec3(80, 0, 0)),
        });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });

        var pos = new Vec3(0, 0, 0);
        var far = new Vec3(5000, 0, 0);
        AssertNoAlloc(live, pos, "both in reach");
        AssertNoAlloc(live, far, "nothing in reach");

        // a cast running: a timed object in reach, used, then ticked without finishing
        var host2 = new Host();
        var live2 = new LiveInteractObjects(host2, MakeTable(new InteractObjectRow { Id = 3, Type = 1, InteractionDistance = 200, ReactTimeMs = 100000 }));
        live2.Attach(new[] { XblockEntity("t1", 3, new Vec3(20, 0, 0)) });
        live2.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeAllState, State = 1 });
        live2.Poll(pos);
        Assert.That(live2.Use(pos), Is.True);
        AssertNoAlloc(live2, pos, "cast running");
        Assert.That(live2.IsCasting, Is.True);
    }

    static void AssertNoAlloc(LiveInteractObjects live, Vec3 pos, string what)
    {
        for (int i = 0; i < 20; i++) { live.Poll(pos); live.PollBillBoard(pos); live.Tick(pos, false); }
        long allocated = Alloc.Least(() =>
        {
            for (int i = 0; i < 600; i++)
            {
                live.Poll(pos);
                live.PollBillBoard(pos);
                live.Tick(pos, false);
            }
        });
        Assert.That(allocated, Is.EqualTo(0), $"{what}: Poll+PollBillBoard+Tick allocated {allocated} B over 600 frames");
    }

    internal static LiveInteractObjects LeverOn(Host host, uint reactMs)
    {
        var live = new LiveInteractObjects(host, MakeTable(new InteractObjectRow { Id = 700, Type = 1, InteractionDistance = 200, ReactTimeMs = reactMs }));
        live.Attach(new[] { XblockEntity("lv-1", 700, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "lv-1", State = 1, Kind = 1 });
        live.Poll(new Vec3(10, 0, 0));
        return live;
    }

    static (Host host, LiveInteractObjects live) Lever(int reactMs)
    {
        var host = new Host();
        var live = new LiveInteractObjects(host, MakeTable(new InteractObjectRow { Id = 700, Type = 1, InteractionDistance = 200, ReactTimeMs = (uint)reactMs }));
        live.Attach(new[] { XblockEntity("lv-1", 700, new Vec3(0, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "lv-1", State = 1, Kind = 1 });
        live.Poll(new Vec3(10, 0, 0));
        return (host, live);
    }

    [Test]
    public void TimedInteractRunsOnlyFromTheStatesTheClientAllows()
    {
        // InteractAction::vfunc_2 (actionkeyobject.cpp:1585): FUN_141527160(0x19) == 0 returns; the state change to 0x19
        // is allowed only from states 1, 0xb, 0xf, 0x21 and 0x3a
        foreach (int st in new[] { 1, 0xb, 0xf, 0x21, 0x3a })
            Assert.That(LiveInteractObjects.StateAllowsInteraction(st), Is.True, $"state {st:x}");
        foreach (int st in new[] { -1, 0, 2, 0x10, 0x19 })
            Assert.That(LiveInteractObjects.StateAllowsInteraction(st), Is.False, $"state {st:x}");

        foreach (int st in new[] { 2, -1 })
        {
            var (host, live) = Lever(1500);
            host.PlayerStateId = st;
            Assert.That(live.Use(new Vec3(10, 0, 0)), Is.False, $"state {st}");
            Assert.That(host.Sent, Is.Empty);
            Assert.That(live.IsCasting, Is.False);
        }
        var (h1, l1) = Lever(1500);
        Assert.That(l1.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(h1.Sent.Single(), Is.InstanceOf<InteractObjectStartRequest>());
    }

    [Test]
    public void InstantInteractStopsInState10AndFlushesTheStateFirst()
    {
        // reactTime 0 (:1594-1600): state 0x10 returns; else MyPC::FUN_14152e0c0 runs before the object's use
        var (host, live) = Lever(0);
        host.PlayerStateId = 0x10;
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.FlushCalls, Is.EqualTo(0));
        host.PlayerStateId = 2;
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        Assert.That(host.FlushCalls, Is.EqualTo(1));
        Assert.That(host.Sent.Single(), Is.InstanceOf<InteractObjectCompleteRequest>());
    }

    [Test]
    public void ShutDownObjectShowsNoticeAndSendsNothing()
    {
        // CInteractObject::vfunc_4 (interactobject.cpp:399-403): a shut-down (field, row) shows common 0x2f7 and refuses
        var (host, live) = Lever(0);
        host.Shutdown.Add((host.FieldId, 700));
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.False);
        Assert.That(host.Sent, Is.Empty);
        Assert.That(host.Notices, Is.EqualTo(new[] { ("common:2f7", 1) }));
        host.Shutdown.Clear();
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
    }

    [Test]
    public void WithoutCastingBarTheCastStillRunsItsTime()
    {
        var (host, live) = Lever(1500);
        host.HasBar = false;
        Assert.That(live.Use(new Vec3(10, 0, 0)), Is.True);
        live.Tick(new Vec3(10, 0, 0), false);
        Assert.That(live.IsCasting, Is.True);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        host.NowMs += 1499;
        live.Tick(new Vec3(10, 0, 0), false);
        Assert.That(host.Sent, Has.Count.EqualTo(1));
        host.NowMs += 1;
        live.Tick(new Vec3(10, 0, 0), false);
        Assert.That(live.IsCasting, Is.False);
        Assert.That(host.Sent[1], Is.InstanceOf<InteractObjectCompleteRequest>());
    }

    /// <summary>InteractAction::vfunc_6 for the polled object: GetActionCaption(0x634, its action name); an object whose action
    /// name is empty gives "", and one no longer in the field gives "" too. BillBoardInteractAction::vfunc_6: "{name} - {text}",
    /// the text cut at 10 characters with "...".</summary>
    [Test]
    public void InteractAndBillBoardCaptionsFollowTheirVfunc6()
    {
        var host = new CaptionHost();
        var tbl = MakeTable(
            new InteractObjectRow { Id = 100, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200 },
            new InteractObjectRow { Id = 101, Type = InteractObjectMessage.KindMesh, InteractionDistance = 200 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[] { XblockEntity("lever", 100, new Vec3(0, 0, 0)), XblockEntity("box", 101, new Vec3(1000, 0, 0)) });
        live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeStates,
            Entries = new List<InteractObjectMessage.StateEntry> { new("lever", 1, 1, 0), new("box", 1, 1, 0) } });
        Assert.That(live.Poll(new Vec3(50, 0, 0)), Is.True);
        Assert.That(live.ActionPick(billBoard: false)?.Name, Is.EqualTo("lever"));
        Assert.That(live.ActionPickCaption(billBoard: false), Is.EqualTo("Gather action:100"));
        Assert.That(live.ActionPickCaption(billBoard: false), Is.SameAs(live.ActionPickCaption(billBoard: false)), "kept");
        Assert.That(live.Poll(new Vec3(1050, 0, 0)), Is.True);
        Assert.That(live.ActionPickCaption(billBoard: false), Is.EqualTo("Gather action:101"));
        Assert.That(live.ActionPickCaption(billBoard: true), Is.EqualTo(""), "no billboard picked");

        Assert.That(ActionCaption.Interact("Use - {0}", ""), Is.EqualTo(""));
        Assert.That(ActionCaption.BillBoard("Read", "short"), Is.EqualTo("Read - short"));
        Assert.That(ActionCaption.BillBoard("Read", "0123456789ABC"), Is.EqualTo("Read - 0123456789..."));
        Assert.That(ActionCaption.BillBoard("", "text"), Is.EqualTo(""));
    }

    sealed class CaptionHost : Host, IInteractHost
    {
        string IInteractHost.Common(int id) => id == 0x634 ? "Gather {0}" : Common(id);
        string IInteractHost.InteractActionName(int rowId) => rowId == 600 ? "Ore" : rowId == 601 ? "Herb" : InteractActionName(rowId);
    }

    /// <summary>GatheringAction::vfunc_6 (@0x14095d4a0): the in-range objects' names counted in a CAtlMap&lt;CStringW, int&gt;
    /// and listed in its order ("Herb" hashes to bin 13, "Ore" to 15), not in the order they were found.</summary>
    [Test]
    public void GatheringCaptionCountsTheNamesInTheMapOrder()
    {
        var host = new CaptionHost { MasteryInteractionDistance = 300 };
        var tbl = MakeTable(
            new InteractObjectRow { Id = 600, Type = InteractObjectMessage.KindGathering, InteractionDistance = 300 },
            new InteractObjectRow { Id = 601, Type = InteractObjectMessage.KindGathering, InteractionDistance = 300 });
        var live = new LiveInteractObjects(host, tbl);
        live.Attach(new[]
        {
            XblockEntity("ore-1", 600, new Vec3(0, 0, 0)),
            XblockEntity("herb-1", 601, new Vec3(50, 0, 0)),
            XblockEntity("ore-2", 600, new Vec3(100, 0, 0)),
            XblockEntity("ore-far", 600, new Vec3(900, 0, 0)),
        });
        live.Apply(new InteractObjectMessage
        {
            Mode = InteractObjectMessage.ModeStates,
            Entries = new List<InteractObjectMessage.StateEntry>
            {
                new("ore-1", 1, 6, 0), new("herb-1", 1, 6, 0), new("ore-2", 1, 6, 0), new("ore-far", 1, 6, 0),
            }
        });
        Assert.That(live.Poll(new Vec3(20, 0, 0)), Is.True);
        Assert.That(live.IsGatheringCurrent, Is.True);
        string caption = live.GatheringCaption();
        Assert.That(caption, Is.EqualTo("Gather Herb x1, Ore x2"));
        Assert.That(live.GatheringCaption(), Is.SameAs(caption), "kept while the in-range objects stay");
        Assert.That(live.Poll(new Vec3(-250, 0, 0)), Is.True);
        Assert.That(live.GatheringCaption(), Is.EqualTo("Gather Ore x1"));
    }

    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public void AutoGatherBadgeFieldNodeLoopRestartsOnRespawnAndStopsOnEveryCondition(bool isGms2)
    {
        // StateInteraction::CanUseObject (@0x1417d2880, stateinteractdata.cpp:544-562; GMS2 @0x140c6fb00),
        // EndOfSequence (@0x1417d1e00, :412-426), and vfunc_8 (@0x1417d18c0, :359-402).
        var table = MakeTable(
            new InteractObjectRow
            {
                Id = 1001, Type = InteractObjectMessage.KindGathering, ReactTimeMs = 500, ResetTimeMs = 2000,
                InteractionDistance = 150, GatheringRecipeId = 30000001,
                ReactAnis = new[] { "Mining_A" }, SuccessAni = "Mining_End_A", FailAni = "Mining_End_B",
            },
            new InteractObjectRow
            {
                Id = 1002, Type = InteractObjectMessage.KindMesh, ReactTimeMs = 500,
                InteractionDistance = 150, ReactAnis = new[] { "Object_React_A" },
            });
        var recipes = new Ms2.Ui.Items.MasteryRecipeTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><receipe id='30000001' masteryType='3' requireMastery='0' highPropLimitCount='1' normalPropLimitCount='2'/></ms2>"));
        var host = new Host { NowMs = 1000, AutoGatherBadge = false };
        host.GatherEffectRecipes.Add(30000001);
        host.LimitStateFn = (rid, g) => recipes.LimitState(rid, g);

        var sharedCounts = new Dictionary<int, int>();
        var io = new LiveInteractObjects(host, table, sharedGatherCounts: sharedCounts) { SingleNameInteract = isGms2 };
        var pos = new Vec3(0, 0, 0);
        io.Attach(new[]
        {
            XblockEntity("ore1", 1001, pos),
            XblockEntity("chest1", 1002, new Vec3(20, 0, 0)),
        });
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore1", Kind = InteractObjectMessage.KindGathering, State = 1 });
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "chest1", Kind = InteractObjectMessage.KindMesh, State = 1 });

        // 1. Without badge: gather finishes -> 0x8b -> EndOwnResult -> Idle (OwnSub == 0), does NOT enter 0x8d
        Assert.That(io.PollGatheringAction(pos), Is.True);
        Assert.That(io.Use(pos), Is.True);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractReact));
        io.OnCastingFinished();
        io.Tick(pos, playerMoved: false);
        Assert.That(host.Sent.OfType<InteractObjectStartRequest>().Count(), Is.EqualTo(1));
        Assert.That(host.Sent.OfType<InteractObjectCompleteRequest>().Count(), Is.EqualTo(1));

        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractSuccess));
        Assert.That(sharedCounts[30000001], Is.EqualTo(1), "shared daily gather count incremented");
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.Zero, "without badge: stops after one harvest");

        // 2. With badge worn: 0x8b -> EndOwnResult -> SubInteractWait (0x8d) -> waits until respawn -> restarts 0x8a!
        sharedCounts.Clear();
        host.AutoGatherBadge = true;
        host.NowMs = 5000;
        io.Tick(pos, playerMoved: false); // respawn ore1 -> State = 1
        Assert.That(io.ByName("ore1").State, Is.EqualTo(1));

        host.Sent.Clear();
        Assert.That(io.PollGatheringAction(pos), Is.True);
        Assert.That(io.Use(pos), Is.True);
        io.OnCastingFinished();
        io.Tick(pos, playerMoved: false);
        Assert.That(host.Sent.OfType<InteractObjectStartRequest>().Count(), Is.EqualTo(1));
        Assert.That(host.Sent.OfType<InteractObjectCompleteRequest>().Count(), Is.EqualTo(1));

        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractSuccess));
        Assert.That(InteractKey.StateId(io, null, 1), Is.EqualTo(InteractKey.StateInteraction));
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait), "with badge: enters 0x8d respawn wait");
        Assert.That(InteractKey.StateId(io, null, 1), Is.EqualTo(InteractKey.StateInteraction), "0x8d reports StateInteraction");

        // Before respawn (resetTime = 2000 -> respawn at 7000): stays in 0x8d, sends nothing
        host.NowMs = 6500;
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));
        Assert.That(host.Sent.OfType<InteractObjectStartRequest>().Count(), Is.EqualTo(1));

        // At respawn (7000): auto-restarts 0x8a with the exact same 0x0b packet (no extra packets)
        host.NowMs = 7000;
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractReact));
        Assert.That(io.IsCasting, Is.True);
        Assert.That(host.Sent.OfType<InteractObjectStartRequest>().Count(), Is.EqualTo(2));
        Assert.That(host.Sent.Count, Is.EqualTo(3), "only 0x0b, 0x0c, 0x0b — no extra packets");

        // Fail result (0x8c) also transitions to 0x8d when CanUseAutoGatherObject holds
        io.OnCastingFinished();
        io.Tick(pos, playerMoved: false);
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractFail));
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));

        // 3. Stop path: move / jump input during 0x8d exits immediately and does not restart on respawn
        io.Tick(pos, playerMoved: true);
        Assert.That(io.OwnSub, Is.Zero);
        host.NowMs = 10000;
        int sendsBefore = host.Sent.Count;
        io.Tick(pos, playerMoved: false);
        Assert.That(host.Sent.Count, Is.EqualTo(sendsBefore));

        // 4. Stop path: out of interaction range during 0x8d exits immediately
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));
        io.Tick(new Vec3(300, 0, 0), playerMoved: false);
        Assert.That(io.OwnSub, Is.Zero);

        // 5. Stop path: hit (LeaveForHit), death (0xc), and revive (0x18) server states during 0x8d
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        Assert.That(InteractKey.LeaveForHit(io, null, null, null, null), Is.True);
        Assert.That(io.OwnSub, Is.Zero);

        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        InteractKey.LeaveForServerState(0xc, io, null, null, null); // Dead
        Assert.That(io.OwnSub, Is.Zero);

        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        InteractKey.LeaveForServerState(0x18, io, null, null, null); // Revival
        Assert.That(io.OwnSub, Is.Zero);

        // 5b. Node taken by another player during 0x8d (State = 0 / State = 2): stays waiting without sending 0x0b, restarts when State = 1
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));
        int sendsBeforeContested = host.Sent.Count;
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore1", Kind = InteractObjectMessage.KindGathering, State = 0 });
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));
        Assert.That(host.Sent.Count, Is.EqualTo(sendsBeforeContested), "State 0 does not send 0x0b");
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore1", Kind = InteractObjectMessage.KindGathering, State = 2 });
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));
        Assert.That(host.Sent.Count, Is.EqualTo(sendsBeforeContested), "State 2 (disabled/busy) does not send 0x0b");
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore1", Kind = InteractObjectMessage.KindGathering, State = 1 });
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractReact), "restarts 0x8a once State returns to 1");
        Assert.That(host.Sent.Count, Is.EqualTo(sendsBeforeContested + 1));

        // 5c. Badge unequipped mid-0x8d (stateinteractdata.cpp:359-426): vfunc_8 does not recheck badge in 0x8d,
        // so one harvest runs on respawn and then EndOwnResult exits to 0 when CanUseAutoGatherObject sees no badge
        io.CancelCast();
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));
        host.AutoGatherBadge = false;
        host.NowMs = 15000;
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractReact), "vfunc_8 in 0x8d re-enters 0x8a on respawn");
        io.OnCastingFinished();
        io.Tick(pos, playerMoved: false);
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.Zero, "EndOwnResult after badge unequip exits to 0");
        host.AutoGatherBadge = true;

        // 6. Stop path: node removed during 0x8d
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io.EndOwnResult();
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeRemove, Name = "ore1" });
        io.Tick(pos, playerMoved: false);
        Assert.That(io.OwnSub, Is.Zero);

        // Fresh field instance sharing daily gather counts (simulates field change: clears 0x8d, preserves sharedCounts)
        var io2 = new LiveInteractObjects(host, table, sharedGatherCounts: sharedCounts) { SingleNameInteract = isGms2 };
        io2.Attach(new[] { XblockEntity("ore2", 1001, pos) });
        io2.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore2", Kind = InteractObjectMessage.KindGathering, State = 1 });

        // 7. Stop path: badge removed before EndOwnResult
        io2.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore2", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        host.AutoGatherBadge = false;
        io2.EndOwnResult();
        Assert.That(io2.OwnSub, Is.Zero);
        host.AutoGatherBadge = true;

        // 8. Stop path: FUN_141402c90 (CanShowGatheringEffect) false
        io2.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore2", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        host.GatherEffectRecipes.Clear();
        io2.EndOwnResult();
        Assert.That(io2.OwnSub, Is.Zero);
        host.GatherEffectRecipes.Add(30000001);

        // 9. Stop path: daily gather limit reached (LimitState == 3)
        int max = recipes.MaxGatherCount(30000001);
        sharedCounts[30000001] = max;
        io2.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore2", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        io2.EndOwnResult();
        Assert.That(io2.OwnSub, Is.Zero, "LimitState == 3 stops badge loop");

        // 10. Non-gathering object never enters 0x8d (CInteractObject::vfunc_16 returns 0)
        sharedCounts.Clear();
        Assert.That(io2.CanUseAutoGatherObject(), Is.False);
    }

    [Test]
    public void AutoGatherBadgeFieldNodeWaitTickAllocatesZeroBytes()
    {
        var table = MakeTable(new InteractObjectRow
        {
            Id = 1001, Type = InteractObjectMessage.KindGathering, ReactTimeMs = 500, ResetTimeMs = 999999,
            InteractionDistance = 150, GatheringRecipeId = 30000001,
            ReactAnis = new[] { "Mining_A" }, SuccessAni = "Mining_End_A", FailAni = "Mining_End_B",
        });
        var host = new Host { NowMs = 1000, AutoGatherBadge = true };
        host.GatherEffectRecipes.Add(30000001);
        var io = new LiveInteractObjects(host, table);
        var pos = new Vec3(0, 0, 0);
        io.Attach(new[] { XblockEntity("ore1", 1001, pos) });
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore1", Kind = InteractObjectMessage.KindGathering, State = 1 });
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        io.EndOwnResult();
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait));

        // Warm up
        io.Tick(pos, playerMoved: false);
        _ = io.CanUseAutoGatherObject();

        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                io.Tick(pos, playerMoved: false);
                if (io.OwnSub != LiveInteractObjects.SubInteractWait || !io.CanUseAutoGatherObject()) Assert.Fail();
            }
        });
        Assert.That(bytes, Is.Zero, "per-frame StateInteraction 0x8d wait tick must allocate 0 bytes");
    }

    [Test]
    public void EmptySuccessOrFailAnimDoesNotStallSubStateAndChecksUpdatedLimit()
    {
        var recipes = new Ms2.Ui.Items.MasteryRecipeTable(System.Xml.Linq.XDocument.Parse(
            "<ms2><receipe id='30000001' masteryType='3' requireMastery='0' highPropLimitCount='2' normalPropLimitCount='3'/></ms2>"));
        var table = MakeTable(new InteractObjectRow
        {
            Id = 1002, Type = InteractObjectMessage.KindGathering, ReactTimeMs = 500, ResetTimeMs = 2000,
            InteractionDistance = 150, GatheringRecipeId = 30000001,
            ReactAnis = new[] { "Mining_A" }, SuccessAni = "", FailAni = "",
        });
        var sharedCounts = new Dictionary<int, int>();
        var host = new Host
        {
            NowMs = 1000,
            AutoGatherBadge = false,
            LimitStateFn = (rid, g) => recipes.LimitState(rid, g),
        };
        host.GatherEffectRecipes.Add(30000001);
        var io = new LiveInteractObjects(host, table, sharedGatherCounts: sharedCounts);
        var pos = new Vec3(0, 0, 0);
        io.Attach(new[] { XblockEntity("ore1", 1002, pos) });
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "ore1", Kind = InteractObjectMessage.KindGathering, State = 1 });

        // Without badge: empty SuccessAni must not stall in 0x8b; transitions immediately to 0
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That(io.OwnSub, Is.Zero, "empty SuccessAni without badge exits immediately instead of stalling in 0x8b");
        Assert.That(sharedCounts[30000001], Is.EqualTo(1));

        // With badge under daily limit: empty SuccessAni and FailAni transition straight to 0x8d (no stall in 0x8b/0x8c)
        host.AutoGatherBadge = true;
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait), "empty SuccessAni with badge enters 0x8d immediately");
        Assert.That(sharedCounts[30000001], Is.EqualTo(2));

        io.CancelCast();
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
        Assert.That(io.OwnSub, Is.EqualTo(LiveInteractObjects.SubInteractWait), "empty FailAni with badge enters 0x8d immediately");

        // Harvest that reaches exact daily max (LimitState == 3): gather count must increment BEFORE EndOwnResult checks limit
        io.CancelCast();
        int max = recipes.MaxGatherCount(30000001);
        sharedCounts[30000001] = max - 1;
        io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "ore1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 1 });
        Assert.That(sharedCounts[30000001], Is.EqualTo(max));
        Assert.That(io.OwnSub, Is.Zero, "reaching daily limit on empty-SuccessAni harvest exits to 0 instead of entering 0x8d");
    }

    [Test]
    [GameData]
    public void EveryGatheringInteractObjectMatchesAutoGatherBadgeLoop()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var table = InteractObjectTable.Shared(packs);
        var recipes = GameTables.Shared(packs, "en").MasteryRecipes;
        int total = 0, mining = 0, foraging = 0, otherRecipe = 0, noRecipe = 0;
        var failures = new List<string>();
        var pos = new Vec3(0, 0, 0);

        foreach (var row in table.Rows)
        {
            if (row.Type != InteractObjectMessage.KindGathering) continue;
            total++;
            var rec = recipes.Find(row.GatheringRecipeId);
            var gathered = new Dictionary<int, int>();
            var host = new Host
            {
                NowMs = 1000,
                AutoGatherBadge = true,
                LimitStateFn = (rid, g) => recipes.LimitState(rid, g),
            };
            if (rec == null)
            {
                noRecipe++;
                var ioNoRec = new LiveInteractObjects(host, table, sharedGatherCounts: gathered);
                ioNoRec.Attach(new[] { XblockEntity("node1", row.Id, pos) });
                ioNoRec.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "node1", Kind = InteractObjectMessage.KindGathering, State = 1 });
                ioNoRec.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "node1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 0 });
                if (ioNoRec.CanUseAutoGatherObject())
                    failures.Add($"row {row.Id} (no recipe {row.GatheringRecipeId}): CanUseAutoGatherObject unexpectedly true");
                ioNoRec.EndOwnResult();
                if (ioNoRec.OwnSub != 0)
                    failures.Add($"row {row.Id} (no recipe {row.GatheringRecipeId}): EndOwnResult did not clear OwnSub to 0");
                continue;
            }
            if (rec.Type == 3) mining++;
            else if (rec.Type == 4) foraging++;
            else otherRecipe++;

            host.GatherEffectRecipes.Add(rec.Id);
            var io = new LiveInteractObjects(host, table, sharedGatherCounts: gathered);
            io.Attach(new[] { XblockEntity("node1", row.Id, pos) });
            io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = "node1", Kind = InteractObjectMessage.KindGathering, State = 1 });

            io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "node1", Kind = InteractObjectMessage.KindGathering, GatherType = 0, GatherCount = 0 });
            io.EndOwnResult();
            if (io.OwnSub != LiveInteractObjects.SubInteractWait)
                failures.Add($"row {row.Id} (recipe {rec.Id}, type {rec.Type}): failed to enter 0x8d");

            // Advance past resetTime -> restarts 0x8a
            host.NowMs = 1000L + row.ResetTimeMs + 1;
            io.Tick(pos, playerMoved: false);
            if (io.OwnSub != LiveInteractObjects.SubInteractReact)
                failures.Add($"row {row.Id} (recipe {rec.Id}): failed to restart 0x8a after resetTime {row.ResetTimeMs}");

            // At max gather count (LimitState == 3), loop stops
            int max = recipes.MaxGatherCount(rec.Id);
            if (max > 0)
            {
                io.CancelCast();
                gathered[rec.Id] = max;
                io.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeMessage, Name = "node1", Kind = InteractObjectMessage.KindGathering, GatherType = 1, GatherCount = 0 });
                io.EndOwnResult();
                if (io.OwnSub != 0)
                    failures.Add($"row {row.Id} (recipe {rec.Id}): did not stop at LimitState == 3 (max {max})");
            }
        }

        TestContext.Out.WriteLine($"{DataSets.Var}: gathering interact objects total={total}, with recipe: mining={mining}, foraging={foraging}, otherRecipe={otherRecipe}, noRecipe={noRecipe}");
        Assert.Multiple(() =>
        {
            Assert.That(mining, Is.GreaterThan(0), "mining nodes present");
            Assert.That(foraging, Is.GreaterThan(0), "foraging nodes present");
            Assert.That(mining + foraging + otherRecipe + noRecipe, Is.EqualTo(total), "every gathering interact row accounted for");
            Assert.That(failures, Is.Empty, string.Join("\n", failures.Take(20)));
        });
    }
}

public class InteractKeyTests
{
    // The session's two interactions with InteractKey.StateId as the state both read (MyPC::GetCurStateId): 0x19 while the
    // StateInteraction cast runs, 0x1a while the StateInteractionNpc cast runs.
    static (LiveInteractObjects objs, LiveInteractNpc npcs, LiveInteractObjectsTests.Host oh, LiveInteractNpcTests.Host nh) Session(uint reactMs)
    {
        LiveInteractObjects objs = null;
        LiveInteractNpc npcs = null;
        var oh = new LiveInteractObjectsTests.Host();
        var nh = new LiveInteractNpcTests.Host();
        oh.StateFn = () => InteractKey.StateId(objs, npcs, 1);
        nh.StateFn = () => InteractKey.StateId(objs, npcs, 1);
        objs = LiveInteractObjectsTests.LeverOn(oh, reactMs);
        npcs = new LiveInteractNpc(nh);
        npcs.Add(7, LiveInteractNpcTests.Row(), talkable: true, new Vec3(100, 0, 0));
        return (objs, npcs, oh, nh);
    }

    static readonly Vec3 At = new(10, 0, 0);

    [Test]
    public void StateIdIsTheCastingInteractionsState()
    {
        var (objs, npcs, _, _) = Session(1500);
        Assert.That(InteractKey.StateId(objs, npcs, 2), Is.EqualTo(2));
        Assert.That(InteractKey.StateId(null, null, 1), Is.EqualTo(1));
        Assert.That(InteractKey.Use(objs, npcs, false, At), Is.True);
        Assert.That(InteractKey.StateId(objs, npcs, 1), Is.EqualTo(InteractKey.StateInteraction));
        objs.CancelCast();
        npcs.Poll(new Vec3(0, 0, 0));
        Assert.That(InteractKey.Use(objs, npcs, true, At), Is.True);
        Assert.That(InteractKey.StateId(objs, npcs, 1), Is.EqualTo(InteractKey.StateInteractionNpc));
    }

    [Test]
    public void ObjectCastRunningRefusesASecondTimedPress()
    {
        // InteractAction::vfunc_2 (actionkeyobject.cpp:1574): FUN_141527160(0x19) refuses from state 0x19; the cast goes on
        var (objs, npcs, oh, _) = Session(1500);
        Assert.That(InteractKey.Use(objs, npcs, false, At), Is.True);
        Assert.That(oh.Sent, Has.Count.EqualTo(1));
        Assert.That(InteractKey.Use(objs, npcs, false, At), Is.False);
        Assert.That(oh.Sent, Has.Count.EqualTo(1));
        Assert.That(oh.CastCancels, Is.EqualTo(0));
        Assert.That(objs.IsCasting, Is.True);
    }

    [Test]
    public void NpcCastRunningRefusesATimedObjectWithoutCancelling()
    {
        // the object's gate (:1574) refuses from state 0x1a: no cancel of the npc cast and no 0x0b
        var (objs, npcs, oh, nh) = Session(1500);
        npcs.Poll(new Vec3(0, 0, 0));
        Assert.That(InteractKey.Use(objs, npcs, true, At), Is.True);
        objs.Poll(At);
        Assert.That(InteractKey.Use(objs, npcs, false, At), Is.False);
        Assert.That(oh.Sent, Is.Empty);
        Assert.That(nh.Cancels, Is.EqualTo(0));
        Assert.That(npcs.IsCasting, Is.True);
    }

    [Test]
    public void ObjectCastRunningRefusesTheNpc()
    {
        // InteractNpcAction::vfunc_2 (:1644) refuses from state 0x19: no npc cast, the object cast goes on
        var (objs, npcs, oh, nh) = Session(1500);
        Assert.That(InteractKey.Use(objs, npcs, false, At), Is.True);
        npcs.Poll(new Vec3(0, 0, 0));
        Assert.That(InteractKey.Use(objs, npcs, true, At), Is.False);
        Assert.That(nh.Casts, Is.EqualTo(0));
        Assert.That(oh.CastCancels, Is.EqualTo(0));
        Assert.That(objs.IsCasting, Is.True);
        Assert.That(nh.Sent, Is.Empty);
    }
}

public class HeldItemTests
{
    static readonly Vec3 At = new(10, 0, 0);
    static InteractObjectMessage Weapon(int pcId, int itemId) =>
        new() { Mode = InteractObjectMessage.ModeWeapon, PcId = pcId, WeaponId = itemId };

    [Test]
    public void Mode15HoldsTheItemOnlyForTheLocalPcAndAKnownItem()
    {
        // SSG_INTERACT_WEAPON (scenestategame.cpp:6482-6490): FindPCById(pcId) -> PC::FUN_14165f1f0(itemId, 1); the hold
        // returns without one when the item cannot be made (pc.cpp:3439-3440)
        var host = new LiveInteractObjectsTests.Host();
        var held = new HeldItem();
        var live = LiveInteractObjectsTests.LeverOn(host, 0);
        live.Held = held;
        live.Apply(Weapon(999, 15000001));
        Assert.That(held.Held, Is.False);
        host.MissingItems.Add(15000002);
        live.Apply(Weapon(host.LocalObjectId, 15000002));
        Assert.That(held.Held, Is.False);
        live.Apply(Weapon(host.LocalObjectId, 15000001));
        Assert.That(held.Held, Is.True);
        Assert.That(held.ItemId, Is.EqualTo(15000001));
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void Mode15ForAnotherPcHoldsTheItemOnThatPc()
    {
        // SSG_INTERACT_WEAPON (scenestategame.cpp:6482-6490): FindPCById finds any pc the field shows, not only the local one
        var host = new LiveInteractObjectsTests.Host();
        var held = new HeldItem();
        var live = LiveInteractObjectsTests.LeverOn(host, 0);
        live.Held = held;
        live.Apply(Weapon(999, 15000001));
        Assert.That(host.OtherHolds, Is.EqualTo(new[] { (999, 15000001) }));
        Assert.That(held.Held, Is.False, "the local pc holds nothing");
        Assert.That(host.Open, Is.Empty);
        live.Apply(Weapon(host.LocalObjectId, 15000001));
        Assert.That(host.OtherHolds.Count, Is.EqualTo(1), "the local pc's hold is not another pc's");
        Assert.That(host.Sent, Is.Empty);
    }

    [Test]
    public void ServerStatesThatStartWithSendRequestCubeLetTheItemGo()
    {
        // OnUserState (scenestategame.cpp:5759-5771) passes every state to vfunc_59; the PC ctor (pc.cpp:675-697)
        // registers ladder 8, rope 9, dead 0xc, climb 0x1d, ride 0x21; the casting-bar states summon 0x26, recall 0x2c,
        // auto interaction 0x39 and tree watering 0x3e start with it too
        foreach (var state in new[] { 8, 9, 0x1d, 0x21, 0x26, 0x2c, 0x39, 0x3e })
        {
            var held = new HeldItem();
            var sent = new List<IOutPacket>();
            held.Hold(15000001, true);
            Assert.That(held.UserState(state, sent.Add), Is.True, $"state {state}");
            Assert.That(held.Held, Is.False);
            Assert.That(sent.Count, Is.EqualTo(1));
        }
        var h = new HeldItem();
        var s = new List<IOutPacket>();
        h.Hold(15000001, true);
        // walk (2) and taxi call (0x25) do not let go; dead (0xc) does, on a live pc too (TheDeadStateLetsGoOnALivePcToo)
        Assert.That(h.UserState(2, s.Add), Is.False);
        Assert.That(h.UserState(0x25, s.Add), Is.False);
        Assert.That(h.Held, Is.True);
        Assert.That(s, Is.Empty);
        Assert.That(h.UserState(0xc, s.Add), Is.True);
        Assert.That(s.Count, Is.EqualTo(1));
    }

    [Test]
    public void SendRequestCubeNeedsAHeldItemAndLetsItGoFirst()
    {
        // PC::SendRequestCube (pc.cpp:1929-1937): nothing held returns; else FUN_14165f1f0(0, 0), then RequestCube 0x12
        var held = new HeldItem();
        var sent = new List<IOutPacket>();
        Assert.That(held.SendRequestCube(sent.Add), Is.False);
        Assert.That(sent, Is.Empty);
        held.Hold(15000001, true);
        bool heldWhenSent = true;
        Assert.That(held.SendRequestCube(p => { heldWhenSent = held.Held; sent.Add(p); }), Is.True);
        Assert.That(heldWhenSent, Is.False);
        Assert.That(sent.Single(), Is.InstanceOf<HeldItemReleaseRequest>());
        Assert.That(held.Held, Is.False);
    }

    [Test]
    public void TimedObjectLetsTheHeldItemGoBeforeItsStart()
    {
        // StateInteraction::vfunc_4 sub 0x8a (stateinteractdata.cpp:264-265): GetHeldItem -> SendRequestCube before the
        // nearest object's 0x0b
        var host = new LiveInteractObjectsTests.Host();
        var held = new HeldItem();
        var live = LiveInteractObjectsTests.LeverOn(host, 1500);
        live.Held = held;
        held.Hold(15000001, true);
        Assert.That(live.Use(At), Is.True);
        Assert.That(host.Sent, Has.Count.EqualTo(2));
        Assert.That(host.Sent[0], Is.InstanceOf<HeldItemReleaseRequest>());
        Assert.That(host.Sent[1], Is.InstanceOf<InteractObjectStartRequest>());
        Assert.That(held.Held, Is.False);
    }

    [Test]
    public void NpcCastLetsTheHeldItemGoBeforeTheCastingBar()
    {
        // StateInteractionNpc::vfunc_4 (stateinteractdata.cpp:604-605): after PlayAnimation, before StartCasting
        var nh = new LiveInteractNpcTests.Host();
        var held = new HeldItem();
        var npcs = new LiveInteractNpc(nh) { Held = held };
        npcs.Add(7, LiveInteractNpcTests.Row(), talkable: true, new Vec3(100, 0, 0));
        npcs.Poll(new Vec3(0, 0, 0));
        held.Hold(15000001, true);
        int castsWhenSent = -1;
        nh.OnSend = () => castsWhenSent = nh.Casts;
        Assert.That(npcs.Use(), Is.True);
        Assert.That(nh.Sent.Single(), Is.InstanceOf<HeldItemReleaseRequest>());
        Assert.That(castsWhenSent, Is.EqualTo(0));
        Assert.That(nh.Casts, Is.EqualTo(1));
        Assert.That(held.Held, Is.False);
    }

    [TestCase(HeldItemState.Ride)]
    [TestCase(HeldItemState.Rope)]
    [TestCase(HeldItemState.Climb)]
    [TestCase(HeldItemState.Ladder)]
    [TestCase(HeldItemState.Dead)]
    [TestCase(HeldItemState.Glide)]
    [TestCase(HeldItemState.Emotion)]
    [TestCase(HeldItemState.TriggerEmotion)]
    [TestCase(HeldItemState.Hold)]
    [TestCase(HeldItemState.SwimDash)]
    [TestCase(HeldItemState.Talk)]
    [TestCase(HeldItemState.Swim)]
    [TestCase(HeldItemState.TaxiCall)]
    [TestCase(HeldItemState.CashCall)]
    [TestCase(HeldItemState.HomeConvenient)]
    [TestCase(HeldItemState.CoupleEmotion)]
    [TestCase(HeldItemState.Homemade)]
    [TestCase(HeldItemState.Nurturing)]
    [TestCase(HeldItemState.InteractionNpc)]
    public void EnteringAStateThatSendsRequestCubeLetsTheHeldItemGo(HeldItemState state)
    {
        // each state's vfunc_4 calls PC::SendRequestCube (StateRide statemanager.cpp:1095, StateRope :1239, StateClimb
        // state.cpp:1041, StateLadder stateladder.cpp:164, StateDead statedead.cpp:152, StateGlide stateglide.cpp:140,
        // StateEmotion / StateTriggerEmotion stateemotionidle.cpp:215/391, StateSwimDash stateswimdash.cpp:96-98, StateTalk statetalk.cpp:121-123)
        var held = new HeldItem();
        var sent = new List<IOutPacket>();
        held.Hold(15000001, true);
        Assert.That(held.EnterState(state, sent.Add), Is.True);
        Assert.That(sent.Single(), Is.InstanceOf<HeldItemReleaseRequest>());
        Assert.That(held.Held, Is.False);
        Assert.That(held.EnterState(state, sent.Add), Is.False);
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    // Every PC state the PC ctor registers (pc.cpp:668-721) whose vfunc_4 starts with PC::SendRequestCube for the own pc and needs
    // no state data, by its id, as the server's UserState enters it: 8 ladder (stateladder.cpp:163), 9 rope (statemanager.cpp:1238),
    // 0xb emotion (stateemotionidle.cpp:214), 0xc dead (statedead.cpp:152), 0x16 talk (statetalk.cpp:122), 0x1a npc interaction
    // (stateinteractdata.cpp:604, its null-data branch too: exe 0x1417d2d77 -> SendRequestCube at 0x1417d2dce), 0x1b swim
    // (stateswim.cpp:96), 0x1c swim dash (stateswimdash.cpp:98), 0x1d climb (state.cpp:1040), 0x1e glide (stateglide.cpp:140),
    // 0x21 ride (statemanager.cpp:1095), 0x26 summon (statesummon.cpp:262), 0x2c recall (statesummon.cpp:499), 0x35 trigger emotion
    // (stateemotionidle.cpp:390), 0x37 homemade (statehomemade.cpp:158), 0x39 auto interaction (stateinteractdata.cpp:693),
    // 0x3a couple emotion (statecoupleemotion.cpp:419), 0x3e tree watering (statetreewateringcontext.cpp:117), 0x40 nurturing
    // (statenurturing.cpp:178), 0x46 trigger follow npc (stateemotionidle.cpp:504). The others release only with their data, which
    // UserState never carries (0x19 stateinteractdata.cpp:264, 0x20 stateholddata.cpp:177, 0x25 statetaxicalldata.cpp:182,
    // 0x2a statecashcalldata.cpp:177, 0x2b statedatagrabtarget.cpp:98, 0x36 statehomeconvenient.cpp:244-248, 0x47
    // stateweddingemotiondata.cpp:118-128), or not at all.
    static readonly int[] ReleasingIds = { 8, 9, 0xb, 0xc, 0x16, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x21, 0x26, 0x2c, 0x35, 0x37, 0x39, 0x3a, 0x3e, 0x40, 0x46 };
    static readonly int[] RegisteredIds =
    {
        1, 2, 3, 4, 5, 6, 7, 8, 9, 0xb, 0xc, 0xd, 0xe, 0xf, 0x10, 0x11, 0x12, 0x14, 0x15, 0x16, 0x18, 0x19, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e,
        0x1f, 0x20, 0x21, 0x22, 0x25, 0x26, 0x28, 0x29, 0x2a, 0x2b, 0x2c, 0x2d, 0x2f, 0x35, 0x36, 0x37, 0x39, 0x3a, 0x3b, 0x3c, 0x3d,
        0x3e, 0x3f, 0x40, 0x45, 0x46, 0x47,
    };

    [Test]
    public void EveryRegisteredStateIdThatLetsGoOfTheHeldItemDoesSoOnUserState()
    {
        foreach (int id in RegisteredIds)
        {
            var held = new HeldItem();
            var sent = new List<IOutPacket>();
            held.Hold(15000001, true);
            bool released = held.UserState(id, sent.Add);
            bool expected = System.Array.IndexOf(ReleasingIds, id) >= 0;
            Assert.That(released, Is.EqualTo(expected), $"state 0x{id:x}");
            Assert.That(held.Held, Is.EqualTo(!expected), $"state 0x{id:x}");
        }
    }

    [Test]
    public void TheDeadStateLetsGoOnALivePcToo()
    {
        // OnUserState (scenestategame.cpp:5759-5771) runs vfunc_59(12) before the vfunc_137 branch, and PC::vfunc_124
        // (pc.cpp:1197-1203) lets state 12 in on a live pc, so StateDead::vfunc_4 (statedead.cpp:147-152) lets go
        var held = new HeldItem();
        var sent = new List<IOutPacket>();
        held.Hold(15000001, true);
        Assert.That(held.UserState(0xc, sent.Add), Is.True);
        Assert.That(sent.Single(), Is.InstanceOf<HeldItemReleaseRequest>());
        Assert.That(held.Held, Is.False);
    }

    [Test]
    public void OtherStatesKeepTheHeldItem()
    {
        var held = new HeldItem();
        var sent = new List<IOutPacket>();
        held.Hold(15000001, true);
        Assert.That(held.EnterState(HeldItemState.Other, sent.Add), Is.False);
        Assert.That(sent, Is.Empty);
        Assert.That(held.Held, Is.True);
    }

    [Test]
    public void AddUserHoldsItsObjectWhenNothingIsHeld()
    {
        // PC::vfunc_12 (pc.cpp:853-855): the AddUser i32 (scenestategame.cpp:11218) is held when nonzero and nothing is held
        var held = new HeldItem();
        Assert.That(held.AddUser(0, true), Is.False);
        Assert.That(held.Held, Is.False);
        Assert.That(held.AddUser(15000002, false), Is.False);
        Assert.That(held.Held, Is.False);
        Assert.That(held.AddUser(15000001, true), Is.True);
        Assert.That(held.ItemId, Is.EqualTo(15000001));
        Assert.That(held.AddUser(15000003, true), Is.False);
        Assert.That(held.ItemId, Is.EqualTo(15000001));
    }

    [Test]
    public void ResponseCubeHoldNeedsTheLocalPcAndACubeWithAWeapon()
    {
        // OnResponseCube 0x11 error 0 (scenestategame.cpp:10149-10165): GetCubeByKey; a cube with a weapon -> hold;
        // 0x12 error 0 (:10179-10186): let go
        const int self = 77;
        var held = new HeldItem();
        var hold = new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeHold, 0, self, 5, 15000001, 3);
        Assert.That(held.ResponseCube(hold, self, null, true), Is.False);
        Assert.That(held.ResponseCube(hold, self, _ => false, true), Is.False);
        Assert.That(held.ResponseCube(hold with { Id = 78 }, self, _ => true, true), Is.False);
        Assert.That(held.ResponseCube(hold with { Error = 1 }, self, _ => true, true), Is.False);
        Assert.That(held.Held, Is.False);
        Assert.That(held.ResponseCube(hold, self, k => k == 5, true), Is.True);
        Assert.That(held.ItemId, Is.EqualTo(15000001));
        var release = new ResponseCubeHeldItem(ResponseCubeHeldItem.ModeRelease, 0, self);
        Assert.That(held.ResponseCube(release, self, null, true), Is.True);
        Assert.That(held.Held, Is.False);
    }
}

public class ActionKeyPollTests
{
    [Test]
    public void FirstMatchingKeyWinsInClientKeyOrder()
    {
        // Unk_ActionKeyManager::Update (actionkeyobject.cpp:549-603): ascending key, interact 0x12 < portal 0x13 <
        // talk 0x14 < lift 0x15 < billboard 0x18
        Assert.That(ActionKeyPoll.Pick(true, true, true, true, true), Is.EqualTo(ActionKeyTarget.Interact));
        Assert.That(ActionKeyPoll.Pick(false, true, true, true, true), Is.EqualTo(ActionKeyTarget.Portal));
        Assert.That(ActionKeyPoll.Pick(false, false, true, true, true), Is.EqualTo(ActionKeyTarget.Talk));
        Assert.That(ActionKeyPoll.Pick(false, false, false, true, true), Is.EqualTo(ActionKeyTarget.Lift));
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, true), Is.EqualTo(ActionKeyTarget.BillBoard));
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, false), Is.EqualTo(ActionKeyTarget.None));
    }

    [Test]
    public void PollRunsAtMostEvery100MsAcrossTheTickWrap()
    {
        var p = new ActionKeyPoll();
        Assert.That(p.Due(5), Is.True);
        Assert.That(p.Due(104), Is.False);
        Assert.That(p.Due(105), Is.True);
        var w = new ActionKeyPoll();
        Assert.That(w.Due(uint.MaxValue - 10), Is.True);
        Assert.That(w.Due(50), Is.False);
        Assert.That(w.Due(89), Is.True);
    }

    [Test]
    public void PressRunsOnlyTheCurrentActionAndNothingWithAHeldItem()
    {
        // ActivateCurrentAction (:608-624): a held item returns; else only m_nCur runs, a refused one does not fall through
        var p = new ActionKeyPoll { Current = ActionKeyTarget.Interact };
        Assert.That(p.OnPress(false), Is.EqualTo(ActionKeyTarget.Interact));
        Assert.That(p.OnPress(true), Is.EqualTo(ActionKeyTarget.None));
    }

    /// <summary>Update :575-588: a changed action becomes m_nCur only when its vfunc_4 accepts; only the portal's can refuse,
    /// and it is asked again at each poll while refused; an unchanged action is not asked.</summary>
    [Test]
    public void ARefusedPortalAcceptKeepsThePreviousCurrentAction()
    {
        var p = new ActionKeyPoll { Current = ActionKeyTarget.Talk };
        int asked = 0;
        bool accept = false;
        bool Accept() { asked++; return accept; }
        Assert.That(p.Offer(ActionKeyTarget.Portal, Accept), Is.False);
        Assert.That(p.Current, Is.EqualTo(ActionKeyTarget.Talk), "refused: m_nCur stays");
        Assert.That(p.Offer(ActionKeyTarget.Portal, Accept), Is.False);
        Assert.That(asked, Is.EqualTo(2), "asked again at the next poll");
        accept = true;
        Assert.That(p.Offer(ActionKeyTarget.Portal, Accept), Is.True);
        Assert.That(p.Current, Is.EqualTo(ActionKeyTarget.Portal));
        Assert.That(p.Offer(ActionKeyTarget.Portal, Accept), Is.False);
        Assert.That(asked, Is.EqualTo(3), "unchanged: not asked");
        Assert.That(p.Offer(ActionKeyTarget.None, Accept), Is.True, "the other actions always accept");
        Assert.That(asked, Is.EqualTo(3));
    }
}
