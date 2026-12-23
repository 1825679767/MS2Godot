using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Structural guard for the dialogs' hooks: a controller asks its host for what it does not own through a public Func, Action or
/// event (the sound of a craft, the other party's name, the shutdown list). One that nothing sets answers its default for ever,
/// and nothing fails: the guild master could not give a storage item away, and nine more windows had lost a box, a sound or a
/// check. Every such hook of a <c>*Controller</c> in src/Ms2.Ui is set somewhere in src or game, has a real default, or stands
/// in <see cref="Unset"/> with its reason.
/// </summary>
/// <remarks>
/// What counts as set: the name before <c>=</c>, <c>+=</c> or <c>??=</c> in a class part (all <c>Name.*.cs</c> of a directory)
/// that also names the controller. Two controllers wired in one host class that share a hook's name can hide each other there.
/// </remarks>
public class ControllerHookSiteTests
{
    /// <summary>The hooks that stay unset, by reason. A new line needs a reason that names what the window does without the hook.</summary>
    static readonly (string Reason, string Hooks)[] Unset =
    {
        ("Its own way when unset: the hook replaces the controller's answer (a test, a host with no movie), the game uses the controller's.",
            @"HomeOptionDialog.CallMovie HomeMenuDialog.CallMovie HomeInfoDialog.CallMovie HomeSaveSlotDialog.CallMovie PhotoStudioMenuDialog.CallMovie
              HomeMenuDialog.ChildButton PhotoStudioMenuDialog.ChildButton HomeMenuDialog.SetMember PhotoStudioMenuDialog.SetMember
              HomeSaveSlotDialog.SetIntMember CubeBillDialog.SetChildText Inventory.DialogHead LongTermAttendDialog.CanAfford
              VipGoodsShopDialog.CanAfford AttendGiftDialog.PlainBox SkillPreview.TopMostLayer ItemPreview.AvatarEvent MainPlayerInfo.HasSkillSet
              DynamicActionDialog.BuildSkillTooltip CoupleActionDialog.BuildSkillTooltip PopupMenu.CopyText HousingPointDialog.TextByKey
              TradeDialog.OwnedMeso RewardNotify.ItemOf WorldMap.HasBossRewardPreview WorldMap.MeratPlatformCheck UpperHpBar.AccumTagName
              Shop.CanBuyUgcPackage MarketBillDialog.Wallet CubeBillDialog.Wallet BillDialog.Wallet SelectItemBox.SelectedOverride
              SelectSuperWorldChat.SelectedOverride BeautyStyleDialog.SelectedIndex MyInfo.ItemLevel"),
        ("A listener beside work the controller has already done: nobody has to listen.",
            @"MeratMarketDialog.PreviewChanged Shop.PreviewGachaItemRequested Shop.PreviewMainItems Shop.PreviewUnequipAll Shop.PreviewShowMyEquip
              Shop.PreviewUnequipSlot BlueprintMarketDialog.Calculate MeratMarketDialog.Calculate MeratMarketDialog.Command StoreDialog.ExpandEffect
              StoreDialog.SlotPushed GuildDialog.StorageHistoryTextBuilt GuildDialog.RaidHistoryRowsBuilt GuildDialog.ChampionshipRatingBuilt
              GuildDialog.PvpHistoryRowsBuilt GuildDialog.PvpSeasonRowsBuilt GuildDialog.HouseFacilityRowsBuilt GuildDialog.NpcRowsBuilt
              GuildDialog.EventRowsBuilt GuildDialog.MemberRowDrawn BillDialog.SumShown MailList.BuyAdRequested AdPushLimitedDialog.BuyRequested
              AdPushLimitedDialog.MinimizeToggled Minimap.ToggleModeChanged Minimap.IconFilterChanged Party.Vote ItemMultiOpenBox.Closing
              SelectItemBox.Closing SelectSuperWorldChat.Closing"),
        ("Set through a field in a file that does not name the class.",
            "BuffBalloon.CameraReady ChatBalloon.CameraReady CharacterList.EndPopdown"),
        ("A platform or a region this client does not run as: the client's own branch is never taken here.",
            @"MeratMarketDialog.CheckBalance SkillBookTree.PlatformAddTab SkillBookTree.PlatformBusy SkillBookTree.PlatformBusyValue
              UgcItemEditDialog.ScreenshotMode UgcItemEditDialog.SaveScreenshot SceneLogin.OpenRegionList SceneLogin.PopupRegionList
              SceneLogin.PopdownRegionList CharacterCreateSelect.TermsAsked MyInfo.OffenseScore"),
        ("Not reached in play: no caller, or the window that owns it is never made.",
            @"BuildBtnGuide.InstallKeyName IntroMovie.ShowGameWindow IntroMovie.PlayerTime IntroMovie.PlayNext IntroMovie.InLogoScene IntroMovie.Seek
              SkillPreview.PlaySkill WorldMap.DungeonOpenToday PetSystemDialog.RequestOpen ServerListDialog.ReconnectRequested HouseMark.WorldHides"),
        ("For a game master or a debug build only.",
            "Mastery.IsDebugMode ItemRemakeOptionDialog.DebugResend ServerListDialog.GmGrade"),
        (Pending, "MeratMarketDialog.OpenSellerPopup UgcItemEditDialog.DesignTooltip UgcItemEditDialog.MadeSound"),
        ("STILL-OPEN: something of the client's is missing here and not yet followed to its effect.",
            @"ServerListDialog.ClearRanking ServerListDialog.SendWaitingTicketCancel CharacterCreateSelect.JobShown CharacterCreateSelect.StopMusic
              SystemShop.AutoInstrumentBuffId MeratMarketDialog.MarketNotice MeratMarketDialog.BuyMerat VipDialog.ItemUsableState
              PcBangDialog.ItemUsableState Inventory.FloorBelow FittingDollDialog.DestroyReason UgcItemEditDialog.PcAvatarEvent
              ItemEditDialog.GuideText ItemPreview.ZoomIn ItemPreview.ZoomOut ItemBillboardDialog.CheckDescription ClosetDialog.KeyLayout ClosetDialog.NotifyKeyChanged CoupleDanceEventDialog.OpenBannerCheck
              HomeResizeDialog.AlignY PopupMenu.OwnTrophy ArcadeMainDialog.Movable ArcadeMainDialog.HasRankingUrl AdPushDialog.RequestAdList
              AdPushDialog.DtRewardRetryRequested ChatBalloon.IsUpperTarget PopupProfileImage.IsUpperTarget SlimeEventBar.IsUpperTarget"),
    };

    /// <summary>The one reason whose hooks may be set already: the change that sets them is on its way.</summary>
    const string Pending = "Set by another change that is not in yet; take the hook out of the list once it is.";

    const string Generic = @"(?:<(?:[^<>;={}]|<(?:[^<>;={}]|<[^<>;={}]*>)*>)*>)?";

    static readonly Regex Hook = new(
        @"^(?<in>[ \t]*)public[ \t]+(?:new[ \t]+|required[ \t]+)*(?:event[ \t]+)?(?:System\.)?(?:Func|Action|Predicate|EventHandler)" + Generic +
        @"\??[ \t]+(?<name>\w+)[ \t]*(?<end>;|=(?!>)|,|\{[ \t]*get;[ \t]*(?:set|init);[ \t]*\}(?:[ \t]*=)?)(?<rest>[^\n]*)",
        RegexOptions.Multiline | RegexOptions.Compiled);
    static readonly Regex Type = new(
        @"^(?<in>[ \t]*)(?:(?:public|internal|private|sealed|abstract|partial|static|readonly)[ \t]+)*(?:class|record|struct|interface)[ \t]+(?:struct[ \t]+|class[ \t]+)?(?<name>\w+)",
        RegexOptions.Multiline | RegexOptions.Compiled);
    /// <summary>A default that does nothing: an empty body, a constant answer or null.</summary>
    static readonly Regex Idle = new(
        @"^\s*(?:null\s*[!;,]|(?:static\s+)?(?:\([^)]*\)|\w+)\s*=>\s*(?:\{\s*\}|true|false|null|default|""""|-?\d+)\s*[;,])", RegexOptions.Compiled);
    static readonly Regex Further = new(@"(?:^|,)\s*(?<name>[A-Z]\w*)\s*(?<end>=(?!>)|,|;)\s*(?<rest>[^\n]*)", RegexOptions.Compiled);
    static readonly Regex Assigned = new(@"(?<!\w)(?<name>[A-Z]\w*)\s*(?:\+=|\?\?=|=(?![=>]))", RegexOptions.Compiled);
    static readonly Regex Declares = new(@"^\s*(?:public|internal|private|protected|static|readonly)\b[^(={]*$", RegexOptions.Compiled);
    static readonly Regex ControllerName = new(@"\b[A-Z]\w*Controller\b", RegexOptions.Compiled);
    static readonly Regex Comment = new(@"(?<!:)//.*", RegexOptions.Compiled);

    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        return dir!.FullName;
    }

    /// <summary>The sources of src and game. The checks under game/tests are not the game's wiring.</summary>
    static IEnumerable<string> Sources(string dir, bool top = true)
    {
        foreach (string file in Directory.EnumerateFiles(dir, "*.cs")) yield return file;
        foreach (string sub in Directory.EnumerateDirectories(dir))
        {
            string name = Path.GetFileName(sub);
            if (name is "bin" or "obj" or ".godot" or "addons" || (top && name == "tests")) continue;
            foreach (string file in Sources(sub, false)) yield return file;
        }
    }

    /// <summary>The class part a file belongs to: HudScene.Shop.cs and HudScene.cs are one.</summary>
    static string Part(string path) => Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileName(path).Split('.')[0]);

    static string StripComments(string text) => Comment.Replace(text, "");

    /// <summary>The hooks of the controllers in one source that have no default that does something, "Class.Hook"; counts them all.</summary>
    static List<string> IdleHooks(string text, ref int all)
    {
        var idle = new List<string>();
        var types = Type.Matches(text).Select(m => (m.Index, Indent: m.Groups["in"].Length, Name: m.Groups["name"].Value)).ToList();
        foreach (Match m in Hook.Matches(text))
        {
            string owner = types.LastOrDefault(t => t.Index < m.Index && t.Indent < m.Groups["in"].Length).Name ?? "";
            if (!owner.EndsWith("Controller", StringComparison.Ordinal)) continue;
            string end = m.Groups["end"].Value, rest = m.Groups["rest"].Value;
            bool none = !end.Contains('=') || Idle.IsMatch(rest);
            all++;
            if (none) idle.Add($"{owner}.{m.Groups["name"].Value}");
            if (!none && end != ",") continue;
            // "A, B;" and "A = _ => null, B = _ => null;": the names behind the first one
            int comma = end == "," ? 0 : rest.IndexOf(',');
            if (comma < 0) continue;
            foreach (Match f in Further.Matches(rest[comma..]))
            {
                all++;
                if (f.Groups["end"].Value != "=" || Idle.IsMatch(f.Groups["rest"].Value)) idle.Add($"{owner}.{f.Groups["name"].Value}");
            }
        }
        return idle;
    }

    /// <summary>The hooks of the src/Ms2.Ui controllers that nothing sets.</summary>
    static SortedSet<string> UnsetHooks(IReadOnlyDictionary<string, string> sources, out int hooks)
    {
        hooks = 0;
        var idle = new List<string>();
        var partsThatSet = new Dictionary<string, HashSet<string>>();
        var controllersOfPart = new Dictionary<string, HashSet<string>>();
        foreach (var (path, text) in sources)
        {
            string part = Part(path);
            if (path.Replace('\\', '/').Contains("src/Ms2.Ui/")) idle.AddRange(IdleHooks(text, ref hooks));
            if (!controllersOfPart.TryGetValue(part, out var named)) controllersOfPart[part] = named = new HashSet<string>();
            foreach (Match m in ControllerName.Matches(text)) named.Add(m.Value);
            // "A = _ => null, B = _ => null;" gives B its default, it does not wire B
            var declared = Hook.Matches(text).Select(h => h.Index).ToHashSet();
            foreach (Match m in Assigned.Matches(text))
            {
                int line = m.Index == 0 ? 0 : text.LastIndexOf('\n', m.Index - 1) + 1;
                if (declared.Contains(line) || Declares.IsMatch(text[line..m.Index])) continue;
                string name = m.Groups["name"].Value;
                if (!partsThatSet.TryGetValue(name, out var parts)) partsThatSet[name] = parts = new HashSet<string>();
                parts.Add(part);
            }
        }
        var unset = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string hook in idle)
        {
            int dot = hook.IndexOf('.');
            string owner = hook[..dot];
            if (!partsThatSet.TryGetValue(hook[(dot + 1)..], out var parts) || !parts.Any(p => controllersOfPart[p].Contains(owner))) unset.Add(hook);
        }
        return unset;
    }

    static IEnumerable<string> Listed(string hooks) =>
        hooks.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(h => h.Replace(".", "Controller."));

    [Test]
    public void EveryHookOfAControllerIsSetOrHasItsReason()
    {
        string root = Root();
        var sources = new[] { "src", "game" }.SelectMany(d => Sources(Path.Combine(root, d))).AsParallel()
            .ToDictionary(f => Path.GetRelativePath(root, f), f => StripComments(File.ReadAllText(f)));
        var unset = UnsetHooks(sources, out int hooks);
        Assert.That(hooks, Is.GreaterThan(2000), "the scan reads the controllers");

        var listed = Unset.SelectMany(u => Listed(u.Hooks)).ToList();
        Assert.That(listed, Is.Unique);
        var found = unset.Except(listed).ToList();
        Assert.That(found, Is.Empty, "nothing sets these hooks: wire them in the host, give them a default, or list them with the reason:\n" + string.Join("\n", found));
        var stale = Unset.Where(u => u.Reason != Pending).SelectMany(u => Listed(u.Hooks)).Except(unset).ToList();
        Assert.That(stale, Is.Empty, "these hooks are set or gone, take them out of the list:\n" + string.Join("\n", stale));
    }

    [Test]
    public void AnUnsetHookIsFoundAndASetOneIsNot()
    {
        const string controller = @"namespace N;
public sealed class PlantedController
{
    public Action<int, Func<string, int>> Lost;
    public Func<bool> LostToo = () => false;
    public Func<string> First = () => """", Second = () => """";
    public event Action Heard;
    public Func<int> Own = () => Count();
    public Func<int> Wired { get; set; } = () => 0;
    public Action OnlyInAComment;
    public Action OtherClass;
}
";
        const string host = @"namespace N;
partial class Host
{
    void Open()
    {
        var c = new PlantedController { Wired = () => 3, First = Name };
        c.Heard += Listen;
        // c.OnlyInAComment = Listen;
        if (c.Lost == null) return;
    }
}
";
        var unset = UnsetHooks(new Dictionary<string, string>
        {
            ["src/Ms2.Ui/PlantedController.cs"] = StripComments(controller),
            ["game/ui/Host.cs"] = StripComments(host),
            ["game/ui/Elsewhere.cs"] = "var x = new Another { OtherClass = Run };",
        }, out int hooks);
        Assert.That(hooks, Is.EqualTo(9));
        Assert.That(unset, Is.EqualTo(new[]
        {
            "PlantedController.Lost", "PlantedController.LostToo", "PlantedController.OnlyInAComment", "PlantedController.OtherClass",
            "PlantedController.Second",
        }));
    }
}
