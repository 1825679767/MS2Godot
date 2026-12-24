using Ms2.Quest;

namespace Ms2.Ui.Items;

/// <summary>
/// The field pet actor's name and its option hide: CPet (unit_140b0f4c0_petactor.cpp), made by CSceneStateGame::OnFieldAddPet
/// (scenestategame.cpp:9682).
/// </summary>
public static class PetActor
{
    /// <summary>The string table of the pet names (the table id FUN_141811980 is given at @0x140b10c80).</summary>
    public const int PetNameTable = 0x3b;

    /// <summary>
    /// CPet::FUN_140b10150 @0x140b10150 (:390): 0 without an owner pc; 1 for the own pc's pet while DisplayHideMyPet is on, 1 for
    /// another pc's pet while <paramref name="hideOtherPets"/> is on; else IsHidden (any hide reason on the pet).
    /// <paramref name="hideOtherPets"/> is the profile's switch for another pc's pet: DisplayShowOnlyMyPet (status +0x12) in the KMS
    /// client, DisplayHideOtherPet in the GMS2 one. The GMS2 twin @0x1405c89b0 reads the option object's +0x47 (DisplayHideMyPet) with
    /// the owner's class 0x6200004 and +0x48 (DisplayHideOtherPet) with another owner, then IsHidden; it never reads +0x46
    /// (DisplayShowOnlyMyPet), which there only gates the vfunc_127 twin @0x1405c9a70. The status struct sits at the option's +0x34
    /// (its loader @0x1409c7580 is called with option+0x34 at 0x1409b7f93), so +0x46/+0x47/+0x48 are status +0x12/+0x13/+0x14.
    /// </summary>
    public static bool Hidden(bool hasOwner, bool ownerIsMine, bool hideMyPet, bool hideOtherPets, bool hideReasons)
    {
        if (!hasOwner) return false;
        if (hideMyPet && ownerIsMine) return true;
        if (hideOtherPets && !ownerIsMine) return true;
        return hideReasons;
    }

    /// <summary>
    /// The switch that hides another pc's pet in FUN_140b10150 (<see cref="Hidden"/>): DisplayShowOnlyMyPet in the KMS client,
    /// DisplayHideOtherPet in the GMS2 one (twin @0x1405c89b0, option +0x48; it never reads DisplayShowOnlyMyPet).
    /// </summary>
    public static bool HideOtherPets(bool gms2, bool showOnlyMyPet, bool hideOtherPet) => gms2 ? hideOtherPet : showOnlyMyPet;

    /// <summary>
    /// CPet::vfunc_127 @0x140b11460 (:706) for a pet with an owner (the summon sound and talk): not while FUN_140b10150 holds
    /// (<paramref name="optionHidden"/>), nor for another pc's pet while DisplayShowOnlyMyPet is on. In the KMS client that second
    /// test repeats the first; in the GMS2 one (twin @0x1405c9a70, option +0x46) it is DisplayShowOnlyMyPet's only use.
    /// </summary>
    public static bool Shown(bool optionHidden, bool ownerIsMine, bool showOnlyMyPet) => !optionHidden && (ownerIsMine || !showOnlyMyPet);

    /// <summary>DAT_143ae7990 "02100200" (scenestategame.cpp:1201) in the system sound group: OnFieldRemovePet's sound.</summary>
    public const string RemoveSound = "ms2sound/sound/system/02100200";

    /// <summary>DAT_143ae7998 "02100201" (scenestategame.cpp:1200) in the system sound group: OnTombstone's pet sound.</summary>
    public const string TombSound = "ms2sound/sound/system/02100201";

    /// <summary>
    /// The sequence a pet plays for the idle sub 0x11 (StateIdlePet::PlayReviveAnimation @0x1417d03b0, stateidle.cpp:974-979; the
    /// StateSummonIdle copy FUN_1417f9380, statesummon.cpp:760-765): PlayAnimation("Revive_A", 1, false, false) unless a sequence
    /// of the action with key 0x44 plays (FUN_14166de90(0x44, ...)). The body loads no Act for keys 66-74
    /// (ActionAnims.TypeNames ends at 65), so no sequence is ever one of that key's and the name always plays.
    /// </summary>
    public const string ReviveSequence = "Revive_A";

    /// <summary>
    /// OnTombstone's pet part (@0x1417215a0, scenestategame.cpp:9655-9675): with the pet flag, once the pc's pet (PC::FUN_141676a10)
    /// is found (<paramref name="petObjectId"/> not 0) and put in state 1, the system sound <see cref="TombSound"/> plays at the
    /// owner's position (FUN_1411a5110 kind 1) while the pet is shown (vfunc_127, <see cref="Shown"/>) and GetOwnerPC finds the pc.
    /// </summary>
    public static bool TombSoundPlays(bool petFlag, int petObjectId, bool shown, bool ownerHere) => petFlag && petObjectId != 0 && shown && ownerHere;

    /// <summary>CPet::vfunc_116 (@0x140b0f9b0, unit_140b0f4c0_petactor.cpp:256): a pet's team is always 1, the friendly team, where
    /// a plain npc's (CNpc::vfunc_116) is its row's friendly; so no attack's target filter takes a pet for an enemy, whatever its
    /// skin npc row says.</summary>
    public const int Team = 1;

    /// <summary>The team vfunc_116 gives: <see cref="Team"/> for a pet, else the npc row's friendly.</summary>
    public static int TeamOf(bool pet, int rowFriendly) => pet ? Team : rowFriendly;

    /// <summary>
    /// CPet::FUN_140b10c80 @0x140b10c80 (:595), called with the packet's name by OnFieldAddPet (scenestategame.cpp:9709): an empty
    /// name becomes the pet name table's text of the pet id (<paramref name="tableName"/>); a name then (and an npc row with a name
    /// tag) is put on the tag by vfunc_76, for a pet without an owner (a taming npc) inside s_pet_tamingnpc_name with the prefix
    /// s_pet_tamingnpc_max_perfix_name at the maximum taming point or s_pet_tamingnpc_default_perfix_name. Null: the tag keeps
    /// the npc row's name (no name, or the row has no name tag).
    /// </summary>
    public static string TagText(string packetName, string tableName, bool rowNametag, int ownerId, bool tamingPointMax, Func<string, string> common)
    {
        string name = string.IsNullOrEmpty(packetName) ? tableName ?? "" : packetName;
        if (name.Length == 0 || !rowNametag) return null;
        if (ownerId != 0) return name;
        string prefix = common(tamingPointMax ? "s_pet_tamingnpc_max_perfix_name" : "s_pet_tamingnpc_default_perfix_name");
        return ClientFormat.Format(common("s_pet_tamingnpc_name"), prefix, name);
    }

    /// <summary>
    /// The name on an npc's tag, null for no tag. A plain npc's is its row's (string table npcname); a pet's is
    /// <see cref="TagText"/>, and the row's only where that is null. The wild pets' rows have no npcname entry, their names are in
    /// the pet name table alone, so a tag is ruled out only once both are empty (CPet::vfunc_124 @0x140b0f930 makes the row's name,
    /// then FUN_140b10c80 puts the pet's over it).
    /// </summary>
    public static string TagName(string rowName, bool rowNametag, bool pet, string packetName, string tableName, int ownerId, bool tamingPointMax,
        Func<string, string> common)
    {
        if (!rowNametag) return null;
        string name = (pet ? TagText(packetName, tableName, true, ownerId, tamingPointMax, common) : null) ?? rowName;
        return string.IsNullOrEmpty(name) ? null : name;
    }

    /// <summary>GEM_PETSKIN (itemgem.h): the pet skin gem, the type PC::GetPetSkinGem (@0x14165df00) asks the PC's gems for.</summary>
    public const int PetSkinGemType = 11;
    /// <summary>The feature PC::GetPetSkinGem tests before it looks at the gems (IsFeatureEnabled(0x6c)).</summary>
    public const int PetSkinFeature = 0x6c;

    /// <summary>
    /// The pet row's part of the name tag offset, CPet::vfunc_89 (@0x140b0fca0, unit_140b0f4c0_petactor.cpp:307-325): the pet's own
    /// row's nameTagOffsetY, or that of the row of the pet skin gem the owner wears (<paramref name="skinPetId"/>, the gem's pet id;
    /// 0 for none) when the table has a row for it. The tag's offset is that plus the actor's two (OffsetNpcNametag and m_f170).
    /// </summary>
    public static float TagRowOffset(PetDataTable pets, int petId, int skinPetId)
    {
        float row = 0;
        if (pets?.Find((uint)petId) is { } own) row = own.NameTagOffsetY;
        if (skinPetId != 0 && pets?.Find((uint)skinPetId) is { } skin) row = skin.NameTagOffsetY;
        return row;
    }
}
