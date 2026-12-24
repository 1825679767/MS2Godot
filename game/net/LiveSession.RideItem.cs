using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Movement;

namespace Ms2Godot.Net;

// A ride item used from a quickslot: MyPC::UseRideeItem, and StateSummon (0x26) for a ride or a pet item.
public partial class LiveSession
{
    SummonCast summonCast;
    /// <summary>The own pc's StateSummon, for a ride item and a pet item alike.</summary>
    public SummonCast SummonState => summonCast ??= new SummonCast(new SummonHost(this));

    int? summonRideeDuration;
    /// <summary>ClientConstants SummonRideeDuration (5000 when the tables do not set it).</summary>
    int SummonRideeDuration => summonRideeDuration ??=
        Constants()?.Int("SummonRideeDuration", RideItemUse.DefaultSummonDuration) ?? RideItemUse.DefaultSummonDuration;

    int? petSummonCastTime;
    /// <summary>ClientConstants PetSummonCastTime (Value&lt;unsigned int&gt; +0x7d30, 700u by default:
    /// unit_1402ab440_constantsblocks.cpp:1089).</summary>
    int PetSummonCastTime => petSummonCastTime ??= Constants()?.Int("PetSummonCastTime", 700) ?? 700;

    /// <summary>StateSummon vfunc_4's effect for m_n10 0x83 (the pet summon) on the owner.</summary>
    const string PetOnEffect = "CH/Common/Eff_PetOn.xml";

    /// <summary>CPetDataTable::Find(petId) finds a row.</summary>
    static bool PetRowKnown(int petId)
    {
        try { return CaptionTables().Pets.TypeOf((uint)petId) != null; } catch { return false; }
    }

    int? rideeFieldId;
    bool rideeFieldUse = true, epFieldUse = true;
    /// <summary>WorldService::FUN_141bcb210's field part: the current field's &lt;ui useRidee&gt; (no field: false, as m_298 null);
    /// unreadable field data passes.</summary>
    bool FieldUsesRidee()
    {
        if (FieldId is not int id) return false;
        ReadFieldUse(id);
        return rideeFieldUse;
    }

    /// <summary>WorldService::FUN_141bcb210 (worldservice_1.cpp:5476-5484): no mount where the house's permission 5 applies to the
    /// own pc (CubeMapInformationService::FUN_1410c3cd0(5), <see cref="Ms2.Net.CubeMapInfo.PermissionApplies"/>), else the
    /// field's useRidee.</summary>
    bool RideeMapAllows() => FieldUsesRidee() && !HouseForbidsRidee();

    /// <summary>FUN_141bcb210's house part: the cube map's permission 5 holds for the own pc.</summary>
    bool HouseForbidsRidee() =>
        CubeMap.PermissionApplies(RideeHousePermission, OwnAccountId, player != null && IsInstanceValid(player), Party.IsMemberByAccountId);

    /// <summary>The house permission kind FUN_141bcb210 tests (FUN_1410c3cd0(5)).</summary>
    public const int RideeHousePermission = 5;

    /// <summary>The current field's &lt;ui useEPSkill&gt; (CFieldData m_nA4, default 1), which Ridee::UpdateRunEffects reads
    /// (ridee.cpp:752); no field or unreadable field data reads the default.</summary>
    bool FieldUsesEp()
    {
        if (FieldId is not int id) return true;
        ReadFieldUse(id);
        return epFieldUse;
    }

    void ReadFieldUse(int id)
    {
        if (rideeFieldId == id) return;
        rideeFieldId = id;
        try
        {
            var f = Ms2.Formats.World.FieldData.FindById(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), id);
            rideeFieldUse = f?.UseRidee ?? true;
            epFieldUse = f?.UseEPSkill ?? true;
            petFieldUse = f?.UsePet ?? true;
        }
        catch { rideeFieldUse = epFieldUse = petFieldUse = true; }
    }

    /// <summary>
    /// MyPC::UseRideeItem (@0x14152ba80, mypc.cpp:4627) for the item <paramref name="uid"/>: CanUseItem
    /// (unit_140d1ae30_itemfunctiondispatch.cpp:430-490: cooldown, usable/expired, PC bang, VIP, wedding, level, job, gender,
    /// owner bind), FUN_1415271e0 (mypc.cpp:4946-4959: water check against enableSwim, battle/object type, and event buff type 3),
    /// then <see cref="RideItemUse.Decide"/>. The kept ride-on action (m_spB00, <see cref="OwnRideAction"/>) of a type other than
    /// 1 (UseItem) refuses first (mypc.cpp:4629-4633), and FUN_141bcb210 (worldservice_1.cpp:5476-5484) is
    /// <see cref="RideeMapAllows"/>.
    /// </summary>
    public void UseRideeItem(long uid)
    {
        if (player == null || !IsInstanceValid(player) || selfObject <= 0) return;
        // m_spB00 of another type refuses before GetRideeData and CanUseItem, so no CanUseItem notice or box comes first
        int refusal = RideItemUse.MountActionRefusal(OwnRideAction != null, OwnRideAction?.Type ?? 0);
        if (refusal != 0)
        {
            var refused = MessageBoxData.Common(refusal);
            if (!string.IsNullOrEmpty(refused)) SystemNoticeSink?.Invoke(refused);
            return;
        }
        var item = Items.Get(uid);
        var data = item != null ? ItemDataOf(item.Id) : null;
        int rideeId = data?.RideeId ?? 0;
        var row = rideeId != 0 ? RideeRow(rideeId) : null;
        var mount = player.Mount;
        var canUseFacts = RideCanUseFacts(item, data);
        int canUseId = 0; string canUseKey = null; bool canUseBox = false;
        bool canUse = item != null && data != null && RideItemUse.CanUseItem(canUseFacts, out canUseId, out canUseKey, out canUseBox);
        if (row != null && mount?.Data.Id != rideeId && !canUse && (canUseKey != null || canUseId != 0))
        {
            string msg = canUseKey != null ? MessageBoxData.CommonByKey(canUseKey) : MessageBoxData.Common(canUseId);
            if (!string.IsNullOrEmpty(msg))
            {
                if (canUseBox) MessageBoxQueue.ShowMessageBox(msg, 0, null, "");
                else SystemNoticeSink?.Invoke(msg);
            }
        }
        var f = new RideItemFacts
        {
            RideeKnown = row != null,
            ItemRideeId = rideeId,
            CurrentRideeId = mount?.Data.Id ?? 0,
            Riding = mount != null,
            MountState = mount != null ? Player.StateId(player.State) : 0,
            CanUseItem = canUse,
            SkillUsable = RideItemUse.SkillUsable(player.OnWater, row?.EnableSwim ?? false, row?.Type ?? 0, OwnEventBuff(3), GlobalSurvivalKind != 0),
            StateAllows = LiveInteractObjects.StateAllowsInteraction(InteractPlayerStateId()),
            MapAllows = RideeMapAllows(),
            HasMountAction = OwnRideAction != null,
            MountActionType = OwnRideAction?.Type ?? 0,
            Expired = canUseFacts.Expired,
            PcBangRefused = canUseFacts.PcBangRefused, VipRefused = canUseFacts.VipRefused, WeddingRefused = canUseFacts.WeddingRefused,
            BindRefused = canUseFacts.BindRefused,
        };
        switch (RideItemUse.Decide(f, out int noticeId, out string noticeKey))
        {
            case RideItemUse.Outcome.RideOff:
                // SendRequestRideMode1(null): a RideOffAction(0), type 0 and m_n20 0
                var ride = mount?.Data;
                if (RideOff.Request(true, ride != null, ride?.Type ?? 0, ride?.EnableRideOffUI ?? false, 0,
                        false, new RideOffRequest(), Send) == RideOff.Outcome.CantRide)
                    SystemNoticeSink?.Invoke(MessageBoxData.Common(RideOff.CantRideNoticeId));
                break;
            case RideItemUse.Outcome.Summon:
                StartRideSummon(uid, rideeId);
                break;
            case RideItemUse.Outcome.RideAlong:
                Send(new RideAlongRequest(rideeId, uid));
                break;
            case RideItemUse.Outcome.Notice:
                var text = noticeKey != null ? MessageBoxData.CommonByKey(noticeKey) : MessageBoxData.Common(noticeId);
                if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
                break;
        }
    }

    /// <summary>What CanUseItem (unit_140d1ae30_itemfunctiondispatch.cpp:430-490) reads of a ride item and the own pc.</summary>
    RideItemUse.CanUseFacts RideCanUseFacts(Ms2.Net.Packets.EquipItem item, Ms2.Ui.Items.ItemData data)
    {
        var pc = new PcItemUse.Pc
        {
            ServerTime = () => ServerTime, PcBangGrade = Me.User?.PcBangGrade ?? 0, PremiumTime = Me.PremiumTime,
            Manager = Wedding, CharacterId = CharacterId,
        };
        var user = Me.User;
        return new RideItemUse.CanUseFacts
        {
            Cooling = data != null && data.SkillId != 0 && Cooltimes.Remain((uint)data.SkillId, false, (uint)CastTick()) > 0f,
            ItemUsable = item != null && data != null && PcItemUse.ItemUsable(item, data, pc),
            Expired = item != null && item.ExpiryTime > 0 && item.ExpiryTime <= ServerTime,
            PcBangRefused = data != null && !PcItemUse.PcBangOk(data, pc),
            VipRefused = data != null && !PcItemUse.VipOk(data, pc),
            WeddingRefused = data != null && !PcItemUse.WeddingOk(data, pc),
            LevelAllowed = data == null || user == null || data.IsLevelAllowed(user.Level),
            JobAllowed = data == null || user == null || data.IsJobAllowed(user.JobCode),
            GenderAllowed = data == null || user == null || data.IsGenderAllowed(user.Gender),
            BindRefused = item != null && !PcItemUse.OwnerBindOk(item, pc),
        };
    }

    /// <summary>The quick slot item's CanUseAtLevel for CSkillSystem::FUN_141764e30 (skillslot.cpp:2093-2103): null when the
    /// bag has no item <paramref name="uid"/> (FindItemByUid), else its levelLimit against the own level.</summary>
    public bool? ItemAtOwnLevel(long uid)
    {
        var item = Items.Get(uid);
        if (item == null) return null;
        var data = ItemDataOf(item.Id);
        return data == null || data.IsLevelAllowed(Me.User?.Level ?? 0);
    }

    /// <summary>vfunc_59(0x26, StateSummonData(uid, 0)) for a ride item: StateSummon reads the row's rideSummonCastTime or
    /// SummonRideeDuration itself.</summary>
    void StartRideSummon(long uid, int rideeId) => SummonState.Start(uid, false, HeldItem);

    /// <summary>The riding row (GetRideeData), null for an unknown id.</summary>
    static RideData RideeRow(int rideeId)
    {
        try { return RideData.Load(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), rideeId); }
        catch { return null; }
    }

    /// <summary>OnResponseRide mode 2 for the own pc (scenestategame.cpp:12052-12062): after the ride off, the summon state
    /// for the answered ridee and item.</summary>
    void SummonAfterRideOff(ResponseRide r)
    {
        if (RideeRow(r.RideeId) == null) return;
        StartRideSummon(r.ItemUid, r.RideeId);
    }

    sealed class SummonHost : ISummonHost
    {
        readonly LiveSession s;
        public SummonHost(LiveSession s) { this.s = s; }

        public bool HasPlayer => s.player != null && IsInstanceValid(s.player) && s.selfObject > 0;
        public void Send(IOutPacket packet)
        {
            if (packet is RideOnItemRequest) s.rideReturn.Chosen();   // the player's own mount, not the one that waits to come back
            s.Send(packet);
        }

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

        public SummonItemKind SummonItem(long itemUid, out bool rowFound, out int rideeId)
        {
            rowFound = false;
            rideeId = 0;
            var item = s.Items.Get(itemUid);
            var data = item != null ? ItemDataOf(item.Id) : null;
            if (data == null) return SummonItemKind.None;
            if (data.IsPetItem)
            {
                rowFound = PetRowKnown(data.PetId);
                return SummonItemKind.Pet;
            }
            if (!data.IsRideItem) return SummonItemKind.None;
            rideeId = data.RideeId;
            rowFound = RideeRow(rideeId) != null;
            return SummonItemKind.Ride;
        }

        public int SummonRideeDuration => s.SummonRideeDuration;
        public int PetSummonCastTime => s.PetSummonCastTime;
        public int RideCastMs(int rideeId) => RideItemUse.CastMs(RideeRow(rideeId)?.SummonCastTime, s.SummonRideeDuration);
        public string CommonString(int id) => MessageBoxData.Common(id);
        public void PlayPetOnEffect() => s.PlayOwnEffect(PetOnEffect);
        public bool RideOption => GameOptions.Current.CommunityOption.DisableSingleRiding;
    }
}
