using Godot;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>The own player's Mushking Royale skins and tail on a global session (<see cref="Ms2.Ui.Skills.SurvivalSkins"/>); the other
/// players' are the field layer's.</summary>
public partial class LiveSession
{
    public readonly Ms2.Ui.Skills.SurvivalSkins OwnSkins = new();

    /// <summary>The bag's first usable item of an id used as a skill (CItemInven @0x140a635f0); true when its cast was taken. Set by the HUD.</summary>
    public System.Func<int, bool> OwnItemSkillUse;

    /// <summary>The glider item, or the skin shown for it, as the own player lets go of the survival fields' glider npc.</summary>
    bool UseHeldGlider(int npcId, bool ownExit) =>
        Ms2.Ui.Skills.SurvivalSkins.LetGoGlides(GameProfile.IsGms2, npcId, ownExit, GlobalSurvivalKind)
        && OwnItemSkillUse?.Invoke(OwnSkins.Shown(Ms2.Ui.Skills.SurvivalSkins.GliderItem)) == true;

    /// <summary>The end of the own FieldAddUser (OnAddUser, @gms 0x140c2bd20's values).</summary>
    void AddOwnSkins(FieldAddUser u)
    {
        OwnSkins.Apply(u);
        ApplyOwnTail();
        if (u.SurvivalSkins.Count > 0) OwnSkillSetApplied?.Invoke();
    }

    void OnSyncValue(SyncValueMessage m)
    {
        if (LiveCheck) GD.Print($"live: sync value mode {m.Mode} object {m.ObjectId}: {string.Join(", ", m.Values)}");
        if (m.ObjectId != selfObject || selfObject <= 0) { remote?.SetSkins(m); return; }
        bool slots = OwnSkins.Apply(m);
        ApplyOwnTail();
        if (slots) OwnSkillSetApplied?.Invoke();
    }

    void OnTailCount(PvpTailCount m)
    {
        if (m.CharacterId != CharacterId) { remote?.SetTailCount(m.CharacterId, m.Count); return; }
        OwnSkins.TailCount = m.Count;
        ApplyOwnTail();
    }

    /// <summary>The own tail as <see cref="OwnSkins"/> says, once the body and the field's layer are there (<see cref="ownTailsAgain"/>).</summary>
    void ApplyOwnTail()
    {
        if (ownTails == null)
        {
            if (OwnSkins.TailCount <= 0) return;
            if (remote == null || !IsInstanceValid(remote) || player == null || !IsInstanceValid(player)) { ownTailsAgain = true; return; }
            ownTails = remote.NewTails();
            ownTails.Set.SetVisible(player.Visual?.Visible ?? true);
        }
        ownTails.Set.SetOwn(OwnSkins.TailCount, OwnSkins.TailId);
    }
}
