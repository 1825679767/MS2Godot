using Godot;
using Ms2.Formats.Model;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>What the own rock paper scissors state (StateMicroGameRps, statemicrogame.cpp) and BannerAction (key 0x19,
/// actionkeyobject.cpp:2757-2857) read of the session: the event's ticket and game data, the partner's object id and
/// played card, and the nearest microgame banner PC.</summary>
public partial class LiveSession
{
    readonly BannerActionState bannerAction = new();
    int bannerCaptionType = -1;
    string bannerCaption;
    int? microGameMaxDistance;

    /// <summary>Clears cached BannerAction target, debounce, and caption on field leave/player drop (actionkeyobject.cpp:2757).</summary>
    void ResetBannerAction()
    {
        bannerAction.Reset();
        bannerCaptionType = -1;
        bannerCaption = null;
    }

    /// <summary>FUN_140b883c0 (@0x140b883c0): the rps event (CGameRule::GetRps) is held and the own count of its m_20 item, any
    /// rarity (Unk_Inventory::FUN_140a5f180(m_20, 0)), is above 0.</summary>
    public bool RpsTicket() => Rps.Current is { } e && ItemCount(e.UnreadValue, 0) > 0;

    /// <summary>The held event's game data (GameEventRpsCli::OnStart loads it from the event's text), parsed once per text.</summary>
    public RpsGameData RpsGame()
    {
        var text = Rps.Current?.Title;
        if (text != rpsGameText) { rpsGameText = text; rpsGame = RpsGameData.Parse(text); }
        return rpsGame;
    }
    string rpsGameText;
    RpsGameData rpsGame;

    /// <summary>WorldService::FUN_141bd1530 then the PC's object id: the field PC (the own one too) with this character id;
    /// null when none is here.</summary>
    public int? FieldObjectOfCharacter(long characterId) =>
        OwnFieldCharacterId == characterId ? selfObject : remote?.ObjectOfCharacter(characterId);

    /// <summary>The other players of the field who watch this character (state 0x3f with it as the target).</summary>
    public int ObserversOf(long characterId) => remote?.ObserversOf(characterId) ?? 0;

    /// <summary>The own PC's feet in the client's z-up coordinates; null without the player.</summary>
    public System.Numerics.Vector3? OwnClientPosition => ClientPositionOf(player);

    /// <summary>StateMicroGameRps::GetPlayedCard (@0x140b871c0) of another field PC: its synced card, -1 when it is not in
    /// state 0x3c or not here.</summary>
    public int RpsCardOf(int objectId) => remote?.RpsCardOf(objectId) ?? -1;

    /// <summary>Client::Constants::MicroGameMaxDistance (unit_1402ab440_constantsblocks.cpp:895, default 300), cached once.</summary>
    public int MicroGameMaxDistance() => microGameMaxDistance ??= Constants()?.Int("MicroGameMaxDistance", BannerActionState.DefaultMaxDistance)
        ?? BannerActionState.DefaultMaxDistance;

    /// <summary>IsWithinMicroGameDistance (@0x140b88470, statemicrogame.cpp:622): 3D distance to the target character &lt;= MicroGameMaxDistance.</summary>
    public bool IsWithinMicroGameDistanceOf(long characterId)
    {
        if (OwnClientPosition is not { } me) return false;
        if (remote?.ClientPositionOfCharacter(characterId) is not { } other) return false;
        return BannerActionState.IsWithinMicroGameDistance(new Vec3(me.X, me.Y, me.Z), new Vec3(other.X, other.Y, other.Z), MicroGameMaxDistance());
    }

    /// <summary>BannerAction::vfunc_1 (@0x14095eb80, actionkeyobject.cpp:2761-2777).</summary>
    public bool PollBannerAction(Vec3 playerMs2)
    {
        if (player == null || !IsInstanceValid(player)) return bannerAction.Poll(false, false, false, 0, false, 0);
        bool inCubeMode = CubeCraft.InCubeMode;
        bool canJoin = BannerState.CanJoinMicroGame(OwnCurStateIdNow, player.Craft.CubeMode1, player.OnWater,
            Ms2Godot.Ui.MovieLayerHost.Layers.CurrentSubScene == Ms2.Ui.SubSceneId.BeautyShop);
        int targetId = !inCubeMode && canJoin && remote != null ? remote.FindNearestBannerPc(playerMs2, MicroGameMaxDistance()) : 0;
        BannerController.Entity entity = null;
        bool hasEntity = targetId != 0
            && LiveBanners.Live?.Controller?.Entities.TryGetValue(targetId, out entity) == true
            && entity != null;
        return bannerAction.Poll(true, canJoin, inCubeMode, targetId, hasEntity, hasEntity ? entity.Type : 0);
    }

    /// <summary>BannerAction::vfunc_2 (@0x14095ec70, actionkeyobject.cpp:2779-2793): invokes UIBanner::OnClick(targetId).</summary>
    public void UseBannerAction(Vec3 playerMs2)
    {
        bool hasPlayer = player != null && IsInstanceValid(player);
        bool inCubeMode = CubeCraft.InCubeMode;
        int targetId = hasPlayer && !inCubeMode && remote != null ? remote.FindNearestBannerPc(playerMs2, MicroGameMaxDistance()) : 0;
        var bannerUi = LiveBanners.Live?.Controller;
        int clickId = bannerAction.TryActivate(hasPlayer, inCubeMode, targetId, bannerUi != null, (uint)Time.GetTicksMsec());
        if (clickId != 0) bannerUi.OnClick(clickId);
    }

    /// <summary>BannerAction::vfunc_6 (@0x14095ed20, actionkeyobject.cpp:2795-2807), cached by banner type (0 B/frame).</summary>
    string BannerActionCaption()
    {
        int type = bannerAction.BannerType;
        if (type != bannerCaptionType || bannerCaption == null)
        {
            bannerCaptionType = type;
            var t = CaptionTables();
            bannerCaption = bannerAction.Caption(t.Common, t.Common);
        }
        return bannerCaption;
    }
}
