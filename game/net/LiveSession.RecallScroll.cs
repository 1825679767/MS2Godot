using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// The recall scrolls: RecallGuild, the party window's recall button and StateRecall (0x2c).
public partial class LiveSession
{
    RecallCast recallCast;
    /// <summary>StateRecall (0x2c) of the own pc.</summary>
    public RecallCast RecallCast => recallCast ??= new RecallCast(new RecallHost(this));

    int? fieldFactsId;
    Ms2.Formats.World.FieldData fieldFacts;
    /// <summary>The current field's data (CFieldData of WorldService's field), null when it is not known.</summary>
    Ms2.Formats.World.FieldData CurrentFieldData()
    {
        if (FieldId is not int id) return null;
        if (fieldFactsId == id) return fieldFacts;
        fieldFactsId = id;
        try { fieldFacts = Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id); }
        catch { fieldFacts = null; }
        return fieldFacts;
    }

    /// <summary>The current field's <see cref="Ms2.Ui.Skills.SurvivalFieldRules.Kind"/>: a global session's Mushking Royale field, else 0.</summary>
    public int GlobalSurvivalKind => Ms2.Ui.Skills.SurvivalFieldRules.Kind(GameProfile.IsGms2, CurrentFieldData()?.MapType);

    uint survivalScanId;
    /// <summary>The own player has the scan effect (constant SurvivalScanAdditionalID): the minimap shows every player of a survival field.</summary>
    public bool SurvivalScan
    {
        get
        {
            if (OwnBuffList is not { } buffs) return false;
            if (survivalScanId == 0) survivalScanId = Constants()?.UInt("SurvivalScanAdditionalID", 71000052) ?? 71000052;
            return buffs.HasEnabledWithId(survivalScanId);
        }
    }

    /// <summary>CFieldDataCli::IsIndoor (fielddata.cpp:757) of the current field; false when the field is not known.</summary>
    public bool CurrentFieldIsIndoor => CurrentFieldData()?.IsIndoor ?? false;

    /// <summary>The current field data's massiveEventField == 1 (fielddata.cpp:676); false when the field is not known.</summary>
    public bool CurrentFieldIsMassiveEvent => CurrentFieldData()?.MassiveEventField == 1;

    /// <summary>The field enter's field type and instance type (DAT_143ab2878 / DAT_143ab287c, RequestFieldEnter, scenestategame.cpp:2341-2342),
    /// read by FUN_140930b10 / FUN_140930b70 (unit_14092f420_accountsessionstate.cpp:778-801); 0 before the first field enter.</summary>
    public byte CurrentFieldType => entry?.Field?.FieldType ?? 0;
    public byte CurrentInstanceType => entry?.Field?.InstanceType ?? 0;

    /// <summary>CFieldDataCli::HasLimitContent(mask) @0x140375660 (fielddata.cpp:836) of the current field; false when the field
    /// is not known, as the client's callers do on a null field data.</summary>
    public bool FieldHasLimitContent(uint mask) => CurrentFieldData()?.HasLimitContent(mask) ?? false;

    /// <summary>The current field's &lt;ui fallDamage&gt; (CFieldDataCli::m_nFallDamage): PCBase::SendFallDamage sends nothing where
    /// it is 0 (pcbase.cpp:4357); true when the field data is not known, as the client's null check.</summary>
    public bool FieldFallDamage => CurrentFieldData()?.FallDamage ?? true;

    /// <summary>The game menu's home button state for the current field (UIGameMenuDialog::UpdateContractAndHomeMenu): the home map of
    /// another account's home enables it, else the field's homeReturnable (true while the field data is not known).</summary>
    public bool HomeReturnShown(Func<int, bool> fieldIsHome)
        => Ms2.Ui.HomeOptionRows.HomeReturnShown(FieldId is int id && fieldIsHome(id), CubeMap.PlotMode == 1, CubeMap.Owner, OwnAccountId,
            CurrentFieldData()?.HomeReturnable ?? true);

    /// <summary>What the game menu's home entry (UIGameMenuDialog @0x14193b750) reads of the own pc, the cube map service and the
    /// field; the HUD adds which of its dialogs are up.</summary>
    public Ms2.Ui.HomeReturn.Facts HomeReturnFacts(Func<int, bool> fieldIsHome, bool homeInfoUp, bool homeMenuUp, bool modelHouseClosed)
        => new(
            HasPlayer: player != null && IsInstanceValid(player),
            CraftHoldsLift: CubeCraft.Current is { HoldsLift: true },
            Dead: Me.Dead,
            StateAllowsReturn: Ms2.Ui.OwnPcState.CanEnterCall(Ms2.Ui.HomeReturn.ReturnState, OwnCurStateIdNow, OwnCurSubStateNow),
            FieldIsHome: FieldId is int id && fieldIsHome(id),
            PlotMode: CubeMap.PlotMode,
            OwnerIsSelf: CubeMap.Owner == OwnAccountId,
            FieldHomeReturnable: CurrentFieldData()?.HomeReturnable ?? true,
            HasHomeInfo: Home.HasInfo,
            HasNoHome: Home.HasNoHome,
            PlotId: Home.PlotId,
            HomeInfoUp: homeInfoUp,
            HomeMenuUp: homeMenuUp,
            ModelHouseClosed: modelHouseClosed);

    /// <summary>WorldService::GetFieldData is set: the current field's data is known.</summary>
    public bool FieldDataKnown => CurrentFieldData() != null;

    /// <summary>CFieldData::FindField(id) then HasTutorialType: null when the field is not found.</summary>
    static bool? TutorialField(int id)
    {
        try { return Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id)?.HasTutorialType; }
        catch { return null; }
    }

    /// <summary>
    /// The recall checks' facts: CContentShutdown 0x1a from <see cref="ContentShutdown"/>, and the own pc's current state id
    /// (<see cref="OwnCurStateId"/>), 0x2c while <see cref="RecallCast"/> runs.
    /// </summary>
    RecallFacts RecallFactsNow()
    {
        bool has = player != null && IsInstanceValid(player) && selfObject > 0;
        var field = CurrentFieldData();
        int state = recallCast is { IsCasting: true } ? RecallChecks.StateRecall : OwnCurStateId(OwnSkillStateRunsOf?.Invoke() ?? false);
        int portalUsers = 0;
        if (Portals != null) foreach (var p in Portals.All) portalUsers += p.Extra;
        return new RecallFacts
        {
            Shutdown = ContentShutdown.IsShutdown(0x1a),
            HasPlayer = has,
            Dead = Me.Dead,
            StateId = state,
            OnWater = has && player.OnWater,
            Channel = serverChannel,
            ServiceType = (entry?.Field?.FieldType ?? 0) != 0,
            FieldAllowsRecall = field != null && !field.RecallOtherUserProhibit,
            Capacity = field?.Capacity ?? 0,
            Players = (has ? 1 : 0) + (remote?.UserCount ?? 0),
            PortalUsers = portalUsers,
            StateAllows = LiveInteractObjects.StateAllowsInteraction(state),
            Riding = has && player.Mount != null,
        };
    }

    /// <summary>RecallGuild (@0x140d226b0) for the scroll <paramref name="uid"/>: <see cref="RecallChecks.Guild"/>, then the cast or
    /// the ride off. Returns the item function's result (1 when the cast or the ride off started).</summary>
    public bool RecallGuild(long uid)
    {
        var f = RecallFactsNow();
        int members = RecallChecks.GuildMembersOutsideTutorial(Guilds.Members, TutorialField);
        return StartRecall(RecallChecks.Guild(f, Guilds.InGuild, members, out int notice), uid, notice);
    }

    /// <summary>RecallWedding (@0x140d228e0, itemfunctiondispatch.cpp:1371) for the scroll <paramref name="uid"/>:
    /// <see cref="RecallChecks.Wedding"/> over WeddingManager's IsInProgress and ApplyPartner (partner online), then the
    /// cast or ride off (or the not-married box).</summary>
    public bool RecallWedding(long uid)
    {
        var f = RecallFactsNow();
        bool partnerOnline = Wedding.Proxy != null && Ms2.Ui.Hud.WeddingManagerState.Self(Wedding.Proxy, CharacterId).Online;
        var outcome = RecallChecks.Wedding(f, Wedding.IsInProgress, partnerOnline, out int notice, out string boxKey);
        if (boxKey != null)
        {
            MessageBoxQueue.ShowMessageBox(MessageBoxData.CommonByKey(boxKey) ?? "", 0, null, "");
            return false;
        }
        return StartRecall(outcome, uid, notice);
    }

    /// <summary>
    /// onPartyRecall (uipartydialog.cpp:664-688): <see cref="RecallChecks.PartyButton"/>, then the first usable "party_call" item
    /// (FindItemByTag(0x14)) starts StateRecall with its uid (StartRecallState, :964). Without such an item,
    /// <see cref="RecallChecks.PartyMeratRecall"/> with ClientConstants PartyRecallMerat and GetMeratBalance (as the cash call reads
    /// it): the box BlockFormat(0xc64, price) tagged buy_scroll, whose yes starts StateRecall(-1). A short balance shows
    /// CUIService::FUN_141add1f0 (uipartydialog.cpp:673-677), the wrapper of ShowLackMeratAsk (uiservice.cpp:1101-1115).
    /// </summary>
    public void RecallFromPartyWindow()
    {
        var f = RecallFactsNow();
        int online = RecallChecks.PartyMembersOutsideTutorial(Party.Members, TutorialField);
        if (!RecallChecks.PartyButton(f, Party.IsInParty, online, out int notice))
        {
            if (notice != 0) CommonBoxSink?.Invoke(notice);
            return;
        }
        long now = ServerTime;
        long uid = RecallChecks.FirstByTag(PartyCallItems(now), RecallChecks.PartyCallTag);
        if (uid == 0)
        {
            int price = Constants()?.Int("PartyRecallMerat", RecallChecks.DefaultPartyRecallMerat) ?? RecallChecks.DefaultPartyRecallMerat;
            string text = Ms2.Quest.ClientFormat.Format(MessageBoxData.Common(RecallChecks.BuyScrollTextId), price);
            var box = RecallChecks.PartyMeratRecall(CashCallMerats?.Invoke() ?? Me.MeratBalance, price, text,
                () => LackMeratAskSink?.Invoke(),
                StartRecallCast);
            if (box != null) MessageBoxQueue.Show(box);   // FUN_140d73c60
            return;
        }
        StartRecallCast(uid);
    }

    /// <summary>The bag's items for FindItemByTag: uid, expiry, PC::CanUseItem as far as the port decides it
    /// (<see cref="Ms2.Ui.Items.InventoryCount.CanUse"/>), and the data's string tag.</summary>
    IEnumerable<(long, long, bool, int)> PartyCallItems(long now)
    {
        if (ItemDataOf(0) == null && itemData == null) yield break;
        foreach (var e in Items.All)
        {
            var data = itemData.Get(e.Id);
            if (data == null) continue;
            yield return (e.Uid, e.ExpiryTime, Ms2.Ui.Items.InventoryCount.CanUse(e, itemData, CharacterId, now, OwnItemUsePc()),
                Ms2.Ui.Items.ItemTags.ByName(data.StringTag));
        }
    }

    bool StartRecall(RecallChecks.Outcome outcome, long target, int notice)
    {
        switch (outcome)
        {
            case RecallChecks.Outcome.Cast:
                StartRecallCast(target);
                return true;
            case RecallChecks.Outcome.RideOff:
                // SendRequestRideMode1(RideOffActionRecall(0) with m_n28 = the target); its answer starts the cast
                var ride = player?.Mount?.Data;
                if (RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 0,
                        false, new RideOffRecallRequest(target), Send) == RideOff.Outcome.CantRide)
                    SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
                return true;
            default:
                if (notice != 0) CommonBoxSink?.Invoke(notice);
                return false;
        }
    }

    /// <summary>vfunc_59(0x2c, StateRecallData(target)) after SetRotationAndTargetYaw of the own facing: the cast for
    /// ClientConstants RecallCastingTime.</summary>
    void StartRecallCast(long target) =>
        RecallCast.Start(target, Constants()?.Int("RecallCastingTime", RecallCast.DefaultCastingTime) ?? RecallCast.DefaultCastingTime,
            MessageBoxData.Common(RecallCast.LabelId));

    /// <summary>MyPC::vfunc_121's case 8 (mypc.cpp:3467-3472): a ride off answered with a RideOffActionRecall starts
    /// StateRecall with its target.</summary>
    void RecallAfterRideOff(RideOffAction action)
    {
        if (action is RideOffRecall r) StartRecallCast(r.Value28);
    }

    /// <summary>A server state change leaves StateRecall (its vfunc_5 cancels the bar, nothing is sent); StateRecall keeps
    /// State::vfunc_25 (true), so a server 0x2c keeps it (statemanager.cpp:297).</summary>
    void LeaveRecallForServerState(int state)
    {
        if (state != RecallChecks.StateRecall) recallCast?.Cancel();
    }

    sealed class RecallHost : IRecallHost
    {
        readonly LiveSession s;
        public RecallHost(LiveSession s) { this.s = s; }

        public bool HasPlayer => s.player != null && IsInstanceValid(s.player) && s.selfObject > 0;
        public void Send(IOutPacket packet) => s.Send(packet);
        public void ReleaseHeldItem() => s.HeldItem.EnterState(HeldItemState.Recall, s.Send);

        public bool StartCasting(ICastingEventListener listener, string text, int durationMs)
        {
            if (s.CastingBar == null) return false;
            s.CastingBar.StartCastingText(listener, text ?? "", durationMs, showTime: false, activeBar: true, endText: "");
            return true;
        }

        public void CancelCasting() => s.CastingBar?.Cancel();
        public long NowMs => (long)Time.GetTicksMsec();

        public void PlayPlayerAnim(string animName, bool loop)
        {
            if (HasPlayer) s.player.StartInteractAnim(animName, loop);
        }

        public void StopPlayerInteractAnim()
        {
            if (s.player != null && IsInstanceValid(s.player)) s.player.StopInteractAnim();
        }

        /// <summary>FindItemByUid then FUN_140a63880(item, ""): Unk_Inventory::RequestUseItem (inventory.cpp:1201) with no
        /// argument; a dead pc or an expired item without a maid id sends nothing (its boxes come from the inventory window's
        /// path, <see cref="InventoryController.RequestUseItem"/>).</summary>
        public bool UseItem(long uid)
        {
            var item = s.Items.Get(uid);
            if (item == null || s.Me.Dead) return false;
            var data = ItemDataOf(item.Id);
            if (item.ExpiryTime > 0 && item.ExpiryTime <= s.ServerTime && data?.HasMaidId != true) return false;
            s.Send(new Ms2.Net.ItemUseRequest(uid, ""));
            return true;
        }
    }
}
