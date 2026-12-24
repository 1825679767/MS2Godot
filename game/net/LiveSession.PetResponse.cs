using Ms2.Net.Wire;
using Godot;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

// ResponsePet (CPetManager::OnResponsePet) and OnFieldAddPet's owner part: the own pet's summon fields, the bag slot mark, the
// game menu's pet buttons, the notices and the summon sound.
public partial class LiveSession
{
    /// <summary>CPetManager: m_nSummonUid and m_nAuto.</summary>
    public readonly PetManager Pets = new();

    /// <summary>UIInventoryDialog::RefreshItemSlot(uid) of the open bag (the hud sets it).</summary>
    public Action<long> PetItemSlotRefresh;
    /// <summary>CUIService::ShowLackMeratAsk of pet error 0x1c (the hud sets it).</summary>
    public Action PetLackMeratAsk;
    /// <summary>UIGameMenuDialog::InitPetInfo of the open game menu (the hud sets it).</summary>
    public Action<bool, bool, int> PetInfoInit;

    /// <summary>s_strPetSummonSound / DAT_143ae7988 "02100199" (scenestategame.cpp:1202) in the system sound group.</summary>
    const string PetSummonSound = "ms2sound/sound/system/02100199";
    /// <summary>FUN_1411a5110's object kind for the summon sound (petmanager.cpp:860, scenestategame.cpp:9729).</summary>
    const int PetSummonSoundKind = 1;
    /// <summary>The own pc's hide reason a pet takes over when it is made (scenestategame.cpp:9716-9717).</summary>
    const int PetOwnerHideReason = 1;

    PetResponseHost petHost;
    /// <summary>UIGameMenuDialog::OnPetAttack's CPetManager::SendRequestPet (uigamemenudialog.cpp:2441-2447): the new m_nAuto.</summary>
    public int TogglePetAuto() => Pets.ToggleAuto(Send);

    /// <summary>Live run counters: RequestPet 6 sends, and the own pet's frames in the item pick state.</summary>
    internal long PetFlagsSent, PetItemPickFrames;

    /// <summary>UIItemGetOptionDialog::ApplyOptions mode 0 (uiitemgetoptiondialog.cpp:382-385): RequestPet 6 with the flags. The stored
    /// flags change when the server answers with its flags update (OnPetFlagsUpdate), not here.</summary>
    public void SendPetFlags(PetFlags flags)
    {
        PetFlagsSent++;
        if (LiveCheck) GD.Print($"live: pet flags sent {flags}");
        Send(new PetFlagsRequest(flags));
    }

    /// <summary>UIItemAutoUseOptionDialog::OnClickOk (uiitemautouseoptiondialog.cpp:555-562): RequestPet 5 with the rows. The stored options
    /// change when the server answers with its options update (ResponsePet 5), not here.</summary>
    public int PetOptionsSent;

    public void SendPetOptions(IOutPacket packet)
    {
        PetOptionsSent++;
        if (LiveCheck) GD.Print($"live: pet options sent {packet}");
        Send(packet);
    }

    /// <summary>StateSummonItemPick::vfunc_3 for a pet frame (<see cref="NpcLayer.PetItemPickFrame"/>): only the local player's pet asks
    /// (State::GetPetOwner casts the pet's owner to MyPC, state.cpp:803).</summary>
    internal void PetItemPickFrame(int petObjectId, int ownerObjectId)
    {
        if (ownerObjectId == 0 || ownerObjectId != selfObject) return;
        if (LiveCheck && PetItemPickFrames++ % 60 == 0) GD.Print($"live: pet {petObjectId} in the item pick state, frame {PetItemPickFrames}");
        drops?.PetStatePickup(petObjectId);
    }

    /// <summary>The own pc's last made pet: its object id and CPet m_nPetId (SetPetId, scenestategame.cpp:9697).</summary>
    (int ObjectId, int PetId) ownFieldPet;

    (int PetId, bool Row) ownPetRow = (-1, false);

    /// <summary>
    /// The own summoned pet as its item pick (CPet::FUN_140b10400) reads it: the m_unk_b70 object made here, its client-space position,
    /// its emotion (vfunc_65, the sync's emotion bit) and whether CPetDataTable has its row (m_spRow); null without the object.
    /// </summary>
    (int Id, System.Numerics.Vector3 Position, bool Battle, bool HasRow)? OwnPetForPick()
    {
        int id = Me.PetObjectId;
        if (id == 0 || ownFieldPet.ObjectId != id || remote?.NpcPositionOf(id) is not { } at) return null;
        if (ownPetRow.PetId != ownFieldPet.PetId)
        {
            bool row = false;
            try { row = CaptionTables().Pets.TypeOf((uint)ownFieldPet.PetId) != null; } catch { }
            ownPetRow = (ownFieldPet.PetId, row);
        }
        return (id, at, remote.NpcInBattle(id), ownPetRow.Row);
    }

    /// <summary>The own pet is in the field and in its idle state (StateIdlePet, state 1): the state whose vfunc_3
    /// (stateidle.cpp:812-822) runs CPet::FUN_140b11180, the auto potion (<see cref="Ms2.Ui.Items.PetAutoPotion"/>).</summary>
    public bool OwnPetIdles => Me.PetObjectId != 0 && (remote?.NpcState(Me.PetObjectId) ?? 0) == 1;

    /// <summary>
    /// UIGameMenuDialog::RefreshMenu's pet part (uigamemenudialog.cpp:1513-1518): the local pc's pet object (FUN_141676a10, the
    /// m_unk_b70 object) gives (its row's m_nType == 1, CPetManager::GetAuto); null without the object. A pet whose row is not in
    /// the table reads type 0 (the client reads a null row).
    /// </summary>
    public (bool AttackType, int Auto)? OwnPetMenuInfo()
    {
        int id = Me.PetObjectId;
        if (id == 0 || !(remote?.HasNpc(id) ?? false)) return null;
        int? type = null;
        if (ownFieldPet.ObjectId == id) try { type = CaptionTables().Pets.TypeOf((uint)ownFieldPet.PetId); } catch { }
        return (type == 1, Pets.Auto);
    }

    /// <summary>The packet read with the bag (g_143ab2a90.FindItemByUid): mode 0x11 rewrites the bag's item in place
    /// (OnPetItemDataUpdate, petmanager.cpp:954-975); the bag's slot is drawn again for it.</summary>
    internal PetResponse ReadPetResponse(Maple2.PacketLib.Tools.ByteReader reader, Ms2.Net.ProtocolProfile profile)
    {
        var r = PetResponse.Read(reader, profile, uid => uid == 0 ? null : Items.Get(uid));
        if (r.Kind == PetResponseKind.ItemDataUpdate && r.Item != null) Items.NotifyChanged(r.Uid);
        return r;
    }

    /// <summary>CPetManager::OnResponsePet @0x140c895e0 (petmanager.cpp:722-745).</summary>
    void OnResponsePet(Ms2.Net.Wire.RawPacket p)
    {
        var r = ReadPetResponse(p.Reader(), game.Profile);
        if (LiveCheck) GD.Print($"live: response pet mode {r.Mode} owner {r.OwnerId} value {r.Value} uid {r.Item?.Uid ?? r.Uid}");
        Pets.OnResponsePet(r, petHost ??= new PetResponseHost(this));
        if (r.Kind == PetResponseKind.TrainingComplete) PetTrainingCompleted?.Invoke();
        // OnPetLevelUp (:985-996): CommonResource +0x328 (EFFECT_LEVEL_UP) on the owner's summoned pet
        if (r.Kind == PetResponseKind.LevelUp)
        {
            bool played = remote?.PetLevelUpEffect(r.OwnerId, r.Uid, CommonEffectPath(LevelUpEffectKey)) ?? false;
            if (LiveCheck) GD.Print($"live: pet level up effect on owner {r.OwnerId}: {(played ? "played" : "no pet")}");
        }
    }

    /// <summary>CPetInventory::ResetSlots' count (petmanager.cpp:162-176): the local pc's pet object (FUN_141676a10) row's
    /// m_nSlotNum, 0 without the object or its row.</summary>
    int OwnPetSlotCount()
    {
        int id = Me.PetObjectId;
        if (id == 0 || ownFieldPet.ObjectId != id || !(remote?.HasNpc(id) ?? false)) return 0;
        try { return (int)(CaptionTables().Pets.Find((uint)ownFieldPet.PetId)?.SlotNum ?? 0); } catch { return 0; }
    }

    /// <summary>CSceneStateGame::OnPetInventory (scenestategame.cpp:2615-2727): only with the local player (MyPC); mode 0 and 1 set
    /// the summoned pet item's has-items flag from the bag's used count.</summary>
    void OnPetInventory(Ms2.Net.Wire.RawPacket p)
    {
        var m = PetInventoryMessage.Read(p.Reader(), game.Profile);
        if (LiveCheck) GD.Print($"live: pet inventory {m.GetType().Name}");
        if (selfObject == 0 || player == null || !IsInstanceValid(player)) return;
        Pets.Inventory.MaxStackOf ??= id => ItemDataOf(id)?.SlotMax ?? 1u;
        Pets.Inventory.Apply(m, OwnPetSlotCount, has =>
        {
            if (Items.Get(Pets.SummonUid) is { } pet) pet.PetHasItems = has;
        });
        if (LiveCheck) GD.Print($"live: pet inventory {Pets.Inventory.UsedSlotCount}/{Pets.Inventory.SlotCount} slots used");
    }

    /// <summary>ResponsePet 0xD: the pet training window's handler (FUN_140e57cb0) takes it as the training done.</summary>
    public event System.Action PetTrainingCompleted;

    /// <summary>
    /// OnFieldAddPet's owner part (scenestategame.cpp:9712-9731) once the pet is made: for the local pc's pet
    /// SendRequestPetInventoryMode7 and AddHideReason(1) while the own pc has reason 1; then with an owner and vfunc_127 the
    /// summon sound at the owner's position.
    /// </summary>
    void OnFieldPetAdded(FieldAddPet pet)
    {
        bool own = selfObject != 0 && pet.OwnerId == selfObject && player != null && IsInstanceValid(player);
        if (own)
        {
            ownFieldPet = (pet.ObjectId, pet.NpcId);
            Send(new PetInventoryLoadRequest());
            if (player.HasHideReason(Player.HideReasonField)) remote?.SetNpcHideReason(pet.ObjectId, PetOwnerHideReason, true);
        }
        if (PetOwnerAt(pet.OwnerId) is { } at && PetShown(pet.ObjectId, pet.OwnerId, own)) PlayPetSummonSound(at);
    }

    /// <summary>The field pets' owner parts, for a new field's layer.</summary>
    internal void BindPets(RemoteLayer layer)
    {
        layer.PetAdded = OnFieldPetAdded;
        layer.PetRemoving = OnFieldPetRemoving;
    }

    /// <summary>
    /// OnFieldRemovePet's sound (scenestategame.cpp:9625-9638): with the owner pc here and the pet shown (vfunc_127), the system
    /// sound <see cref="Ms2.Ui.Items.PetActor.RemoveSound"/> at the owner's position; the own pc's pet and another's alike.
    /// </summary>
    void OnFieldPetRemoving(int petObjectId)
    {
        int owner = remote?.PetOwnerOrNone(petObjectId) ?? -1;
        if (owner <= 0 || PetOwnerAt(owner) is not { } at || !PetShown(petObjectId, owner, owner == selfObject)) return;
        if (LiveCheck) GD.Print($"live: pet removal sound at {at}");
        PlayPetSound(Ms2.Ui.Items.PetActor.RemoveSound, at);
    }

    /// <summary>CPet::vfunc_127 for the field pet of this object id, for its balloon (<see cref="PetShown(int, int, bool)"/>, and
    /// not before its body is here); false when it is no pet here.</summary>
    internal bool PetShown(int petObjectId) =>
        remote?.PetOwnerOrNone(petObjectId) is >= 0 and var owner && !remote.NpcHidden(petObjectId)
        && PetShown(petObjectId, owner, owner != 0 && owner == selfObject);

    /// <summary>CPet::vfunc_127 (<see cref="Ms2.Ui.Items.PetActor.Shown"/>) for a pet with an owner. A pet just summoned, whose
    /// body still loads, counts as shown: its summon sound comes with its add.</summary>
    bool PetShown(int petObjectId, int ownerId, bool ownerIsMine) =>
        Ms2.Ui.Items.PetActor.Shown(PetOptionHides(ownerId, remote?.NpcHiddenInClient(petObjectId) ?? false, ownerIsMine), ownerIsMine,
            GameOptions.Current?.StatusOption?.DisplayShowOnlyMyPet ?? false);

    /// <summary>
    /// CPet::FUN_140b10150 (<see cref="Ms2.Ui.Items.PetActor.Hidden"/>) with the game options: DisplayHideMyPet for the own pc's pet,
    /// and for another pc's pet the profile's switch (<see cref="Ms2.Ui.Items.PetActor.HideOtherPets"/>). The pet has an owner while
    /// GetOwnerPC finds the pc.
    /// </summary>
    internal bool PetOptionHides(int ownerId, bool hideReasons) => PetOptionHides(ownerId, hideReasons, ownerId != 0 && ownerId == selfObject);

    bool PetOptionHides(int ownerId, bool hideReasons, bool ownerIsMine)
    {
        var status = GameOptions.Current?.StatusOption;
        bool hideOthers = Ms2.Ui.Items.PetActor.HideOtherPets(GameProfile.IsGms2, status?.DisplayShowOnlyMyPet ?? false, status?.DisplayHideOtherPet ?? false);
        return Ms2.Ui.Items.PetActor.Hidden(PetOwnerAt(ownerId) != null || ownerIsMine, ownerIsMine, status?.DisplayHideMyPet ?? false,
            hideOthers, hideReasons);
    }

    /// <summary>The owner pc's position (vfunc_18) in client coordinates; null when the pc is not here (GetOwnerPC 0).</summary>
    System.Numerics.Vector3? PetOwnerAt(int ownerId)
    {
        if (ownerId != 0 && ownerId == selfObject && player != null && IsInstanceValid(player)) return ClientPositionOf(player);
        return remote?.PositionOf(ownerId);
    }

    /// <summary>FUN_1411a5110("ms2sound/sound/system", s_strPetSummonSound, "", 1, at, 1.0, 0).</summary>
    void PlayPetSummonSound(System.Numerics.Vector3 at)
    {
        if (LiveCheck) GD.Print($"live: pet summon sound at {at}");
        PlayPetSound(PetSummonSound, at);
    }

    /// <summary>FUN_1411a5110("ms2sound/sound/system", name, "", 1, the owner's position, 1.0, 0).</summary>
    void PlayPetSound(string path, System.Numerics.Vector3 at) =>
        FieldAudio.Instance?.PlaySoundEvent(path, PetSummonSoundKind, new Vector3(at.X, at.Z, -at.Y),
            player != null && IsInstanceValid(player) ? player.GlobalPosition : null);

    /// <summary>
    /// OnTombstone's pet sound (scenestategame.cpp:9660-9675, <see cref="Ms2.Ui.Items.PetActor.TombSoundPlays"/>):
    /// FUN_1411a5110("ms2sound/sound/system", DAT_143ae7998, "", 1, the owner's position, 1.0, 0).
    /// </summary>
    void PetTombSound(int ownerId, int petObjectId)
    {
        bool own = ownerId != 0 && ownerId == selfObject;
        var at = PetOwnerAt(ownerId);
        bool shown = petObjectId != 0 && PetShown(petObjectId, ownerId, own);
        if (LiveCheck) GD.Print($"live: pet tomb hit owner {ownerId} pet {petObjectId} shown {shown} owner here {at != null}");
        if (!Ms2.Ui.Items.PetActor.TombSoundPlays(true, petObjectId, shown, at != null)) return;
        if (LiveCheck) GD.Print($"live: pet tomb sound at {at.Value}");
        PlayPetSound(Ms2.Ui.Items.PetActor.TombSound, at.Value);
    }

    /// <summary>WorldService::FindPCById(object id)->vfunc_77: the own or a field player's name; null when the player is not here.</summary>
    public string PcNameOfObject(int objectId) =>
        objectId != 0 && objectId == selfObject && player != null && IsInstanceValid(player) ? Me.User?.Name ?? "" : remote?.NameOfUser(objectId);

    sealed class PetResponseHost : IPetResponseHost
    {
        readonly LiveSession s;
        public PetResponseHost(LiveSession s) { this.s = s; }

        bool Self(int objectId) => objectId != 0 && objectId == s.selfObject && s.player != null && IsInstanceValid(s.player);

        public bool PcExists(int objectId) => Self(objectId) || (s.remote?.HasUserOrHeld(objectId) ?? false);
        public bool IsLocalPc(int objectId) => Self(objectId);

        /// <summary>The own pc's pet fields; another pc's pet item and pet object id are kept by the remote layer (the pet
        /// object id for OnSkillUse's pet effect, the item for its worn ability sum).</summary>
        public void SetPcPet(int objectId, bool replaceItem, EquipItem item, int petObjectId, long summonedUid)
        {
            if (!Self(objectId)) { s.remote?.SetPcPet(objectId, replaceItem, item, petObjectId); return; }
            s.Me.SetPet(replaceItem, item, petObjectId, summonedUid);
        }

        public long PcSummonedUid(int objectId) => Self(objectId) ? s.Me.PetUid : 0;
        public EquipItem InventoryItem(long uid) => uid == 0 ? null : s.Items.Get(uid);
        public void RenameFieldPet(int ownerObjectId, string name) => s.remote?.RenamePet(ownerObjectId, name);
        public int OwnPetSlotCount() => s.OwnPetSlotCount();
        public void RefreshItemSlot(long uid) => s.PetItemSlotRefresh?.Invoke(uid);

        public int? PetTypeOfItem(long uid)
        {
            var item = s.Items.Get(uid);
            int petId = item != null ? ItemDataOf(item.Id)?.PetId ?? 0 : 0;
            if (petId == 0) return null;
            try { return CaptionTables().Pets.TypeOf((uint)petId); } catch { return null; }
        }

        public void InitPetInfo(bool up, bool attackType, int auto) => s.PetInfoInit?.Invoke(up, attackType, auto);

        public void Notice(int commonId)
        {
            var text = MessageBoxData.Common(commonId);
            if (!string.IsNullOrEmpty(text)) s.SystemNoticeSink?.Invoke(text);
        }

        public void MessageBox(int commonId) => MessageBoxQueue.ShowMessageBox(MessageBoxData.Common(commonId), 0, null, "");
        public void OpenCharge() => s.PetLackMeratAsk?.Invoke();

        public (int PetObjectId, EquipItem Item) PcPet(int objectId) =>
            Self(objectId) ? (s.Me.PetObjectId, s.Me.Pet) : s.remote?.PcPet(objectId) ?? (0, null);
        public string ItemName(int itemId) => ItemDataOf(itemId) == null ? null : CaptionTables().ItemName(itemId) ?? "";
        public string Common(string key) => MessageBoxData.CommonByKey(key) ?? "";
        public void ChatLine(string text) => Ms2Godot.Ui.HudScene.ChatLog.AddSystemLine(text, TalkKind.SystemNotice);

        public bool OwnPetShown(int ownerObjectId) =>
            Self(ownerObjectId) && s.Me.PetObjectId != 0 && (s.remote?.HasNpc(s.Me.PetObjectId) ?? false) && s.PetShown(s.Me.PetObjectId, ownerObjectId, true);

        public void PlaySummonSound(int ownerObjectId)
        {
            if (s.PetOwnerAt(ownerObjectId) is { } at) s.PlayPetSummonSound(at);
        }

        public bool SetFusionCount(int count)
        {
            if (s.Me.User == null) return false;
            s.Me.User.PetFusionCount = count;
            return true;
        }
        public void PlaySystemSound(string name) => FieldAudio.Instance?.PlayUi(name);
    }
}
