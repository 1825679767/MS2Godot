using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The club dialog: UIClubDialog (0x4f25, movie uiclubdialog) over CClubClientManager's state. Live, the book is the session's
/// (the Club packets) and the sends go out; offline, an empty book. The C++ side is kept between opens.
/// </summary>
public partial class HudScene
{
    ClubDialogController club;              // UIClubDialog's C++ side, kept between opens
    MovieDialog clubMovie;                  // its movie, from open until OnEndClose
    static ClubBook offlineClubs;

    bool ClubOpen => club != null && !club.IsClosed;

    /// <summary>CUIService::ToggleDialog(0x4f25): open when closed, else vfunc_67.</summary>
    void ToggleClub()
    {
        if (!ClubOpen) OpenClub();
        else club.Close();
    }

    void OpenClub()
    {
        if (ClubOpen) return;
        if (clubMovie != null) { clubMovie.Host.Unload(); clubMovie.QueueFree(); clubMovie = null; }
        var book = Ms2Godot.Net.LiveSession.Instance is { } live ? live.Clubs : (offlineClubs ??= new ClubBook());
        book.ShownName = name => hudModel.ShownName(name);
        book.ShownGroup = name => hudModel.ShownGroup(name);
        if (Ms2Godot.Net.LiveSession.Instance == null)
        {
            book.Common = id => hudModel.Tables.Common(id) ?? "";
            book.LocalName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "";
            book.InviteNameCheck = name => ClubBook.CheckInviteName(name, book.LocalName(), CommunityChecker());
        }
        if (club == null || club.Book != book)
        {
            var t = hudModel.Tables;
            var c = new ClubDialogController
            {
                Book = book,
                IsShutdown = id => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(id) == true,
                Notice = SystemNoticeText,
                Common = t.Common,
                CommonKey = key => t.Common(key) ?? "",
                JobName = t.JobName,
                MapName = id => t.MapName(id) ?? id.ToString(),
                ProfileImagePath = (id, code) => Ms2Godot.Net.ProfileImageService.Images.Path(id, code, true),
                MyName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
                NameLimit = () => t.ClubNameLengthMax,                                                   // ClubNameLengthMax
                BuffTable = t.ClubBuffs,                                                           // GetClubDataTable
                BuffName = (id, level) => t.AdditionalDescription((uint)id, (ushort)level, "name"),  // CStringTable::FUN_141812290
                BuffIcon = (id, level) => t.Additional.GetLevel((uint)id, (ushort)level)?.Icon,    // SkillDataTableCli level data GetIcon
                Now = () => Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(), // GetServerTime
            };
            c.MemberPopupRequested += (x, y, member) => EnsurePopupMenu().OpenForClubMember(x, y, member);   // PopUpMenuFromClubMember
            c.Unloaded += () => { clubMovie?.Host.Unload(); clubMovie?.QueueFree(); clubMovie = null; };
            club = c;
        }
        if (!club.CanOpen()) return;
        clubMovie = new MovieDialog(assets, club, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"club: load={clubMovie.Loaded} (established {book.HasEstablishedClub})");
        uiRoot.AddChild(clubMovie);
    }
}
