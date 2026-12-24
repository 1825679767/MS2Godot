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
/// check. Every such hook in src/Ms2.Ui, of a <c>*Controller</c> or of a class beside it (a book, a manager, a slot's sources),
/// is set somewhere in src or game, has a real default, or stands in <see cref="Unset"/> or <see cref="Others"/> with its reason.
/// </summary>
/// <remarks>
/// What counts as set: the name before <c>=</c>, <c>+=</c> or <c>??=</c>, on the controller. Whose hook it is comes from the object
/// initializer it stands in, or from the declaration of the variable before the dot: the nearest one above in the file, else the
/// fields of the class part (all <c>Name.*.cs</c> of a directory). A class derived from the controller counts as the controller.
/// A receiver behind another object (<c>session.Book</c>) may be any public member of that name. Where the text does not tell the
/// type (a lambda's argument, a <c>var</c> from a call, a generic), a class part that names the class is taken to set it; for a class
/// that is no controller also one that reads a public member of that type.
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
              SelectSuperWorldChat.SelectedOverride BeautyStyleDialog.SelectedIndex MyInfo.ItemLevel
              CubeBillDialog.CommonById CubeBillDialog.FeatureOn CubeBillDialog.Format RevivalDialog.CommonById SystemMenu.CommonById
              ManufactureDialog.Feature DynamicActionDialog.ActionKeyName DungeonControlCenter.IsFeatureEnabled DungeonSearch.IsFeatureEnabled
              RecallScrollNotify.ShowBox Inventory.InventoryClosed ItemBillboardDialog.JobName UgcItemEditDialog.HasFunds
              ItemEnchantDialog.IllustGlobalX ItemEnchantDialog.LowerCutGlobalY ItemSocketSystemDialog.NextUid MarketBillDialog.FeatureOn
              MarketBillDialog.HasNoHome QuestDialog.HasLocalPlayer"),
        ("A listener beside work the controller has already done: nobody has to listen.",
            @"MeratMarketDialog.PreviewChanged Shop.PreviewGachaItemRequested Shop.PreviewMainItems Shop.PreviewUnequipAll Shop.PreviewShowMyEquip
              Shop.PreviewUnequipSlot BlueprintMarketDialog.Calculate MeratMarketDialog.Calculate MeratMarketDialog.Command StoreDialog.ExpandEffect
              StoreDialog.SlotPushed GuildDialog.StorageHistoryTextBuilt GuildDialog.RaidHistoryRowsBuilt GuildDialog.ChampionshipRatingBuilt
              GuildDialog.PvpHistoryRowsBuilt GuildDialog.PvpSeasonRowsBuilt GuildDialog.HouseFacilityRowsBuilt GuildDialog.NpcRowsBuilt
              GuildDialog.EventRowsBuilt GuildDialog.MemberRowDrawn BillDialog.SumShown MailList.BuyAdRequested AdPushLimitedDialog.BuyRequested
              AdPushLimitedDialog.MinimizeToggled Minimap.ToggleModeChanged Minimap.IconFilterChanged Party.Vote ItemMultiOpenBox.Closing
              SelectItemBox.Closing SelectSuperWorldChat.Closing BeautyShopDialog.NoticeText BeautyStyleDialog.NoticeText BlueprintMarketDialog.Buy
              ServerListDialog.SendWaitingTicketCancel AdPushDialog.RequestAdList"),
        ("Asked of the client by a flag this window's tooltip does not carry: the answer is never read.",
            "Messenger.OwnerWearsUid GroupMessengerBrowser.OwnerWearsUid"),
        ("Set through a field in a file that does not name the class, or through a generic one.",
            "BuffBalloon.CameraReady ChatBalloon.CameraReady CharacterList.EndPopdown"),
        ("A platform or a region this client does not run as: the client's own branch is never taken here.",
            @"MeratMarketDialog.CheckBalance SkillBookTree.PlatformAddTab SkillBookTree.PlatformBusy SkillBookTree.PlatformBusyValue
              UgcItemEditDialog.ScreenshotMode UgcItemEditDialog.SaveScreenshot SceneLogin.OpenRegionList SceneLogin.PopupRegionList
              SceneLogin.PopdownRegionList CharacterCreateSelect.TermsAsked MyInfo.OffenseScore
              Shop.BanText"),
        ("Not reached in play: no caller, or the window that owns it is never made.",
            @"BuildBtnGuide.InstallKeyName IntroMovie.ShowGameWindow IntroMovie.PlayerTime IntroMovie.PlayNext IntroMovie.InLogoScene IntroMovie.Seek
              SkillPreview.PlaySkill ItemPreview.ZoomIn ItemPreview.ZoomOut
              AdPushDialog.DtRewardRetryRequested ClosetDialog.NotifyKeyChanged PetSystemDialog.RequestOpen ServerListDialog.ReconnectRequested"),
        ("For a game master or a debug build only.",
            @"Mastery.IsDebugMode ItemRemakeOptionDialog.DebugResend ServerListDialog.GmGrade Achieve.DebugMode MaidDialog.DebugMode PetSystemDialog.DebugMode
              HouseMark.WorldHides"),
        (InWork, "CharacterCreateSelect.JobShown CharacterCreateSelect.StopMusic"),
        ("The ranking windows' cache is emptied when a session ends, which every way to the server list goes through.",
            "ServerListDialog.ClearRanking"),
        ("The address behind it is the web server's: with none the ranking source is null and the window asks for no board.",
            "ArcadeMainDialog.HasRankingUrl"),
    };

    /// <summary>The same for the classes that are no controller, by their full names.</summary>
    static readonly (string Reason, string Hooks)[] Others =
    {
        ("A listener beside work the class has already done, or that its reader polls: nobody has to listen.",
            @"AnimatedFunctionCubeTracker.EntryAdded BeautyShopScene.OnLeaveCameraMode CashMarketState.BuyLimitsChanged CurrencyFeed.TokenChanged
              FieldProperties.MusicConcertApplied FittingDollStore.Posed InstrumentManager.ItemChanged MeratPurchaseQueue.Answered
              PetInventory.SlotsReset UiHost.Invoked"),
        ("Its own way when unset: the hook replaces the class's answer, the game uses the class's.",
            "BreakableObjects.Pick MicrogameManager.WithinDistance SmartPushField.Interaction WorldMapQuests.QuestName"),
        ("The answer is the same without it: the item lock is tested beside it.", "ItemBreakManager.TransferLocked"),
        ("Set by the messenger's controller through the interface of its views, after another view was made in the same method.",
            "ChatWindow.LogRightClicked PhoneTalkPage.LogRightClicked"),
        (InWorkPhone, "PhoneWindow.CloseAsked PhonePart.Hold"),
        ("Read only while the character list is open, where the session gives no name.", "MentoringBook.CharacterName"),
        ("Not reached in play: the client has no caller for it either, or the class is never made.",
            "PopupProfileImageMan.InParty IntroMovie.GoToScene"),
        ("A dialog the guide finds here is open already.", "GuideControllerDialog.OnOpen"),
        ("A platform, a region or a device this client does not run as.",
            "CashMarketState.PickedUp KeyTable.ActionKeyMapsRebuilt NewsNotificationRouter.TokenRequested UgcManager.IsRegionCn"),
        ("Not ported: a vibrating entity keeps the field's model.", "FieldVibrates.ModelSet"),
    };

    /// <summary>In work elsewhere; may be set already: take the hook out of the list then.</summary>
    const string InWork = "In work: the character screen's job music.";
    const string InWorkPhone = "In work: the phone windows with an owner that closes them and with parts to hold; the talk closes itself.";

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
    static readonly Regex Name = new(@"\b[A-Z]\w*\b", RegexOptions.Compiled);
    static readonly Regex MemberRead = new(@"\.(?<name>[A-Z]\w*)", RegexOptions.Compiled);
    /// <summary>"public Type Name": what another class reads as x.Name.</summary>
    static readonly Regex Member = new(
        @"\b(?:public|internal)[ \t]+(?:readonly[ \t]+|static[ \t]+)*(?:\w+\.)*(?<type>[A-Z]\w*)\??[ \t]+(?<name>\w+)[ \t]*(?=[;={])", RegexOptions.Compiled);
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

    /// <summary>The hooks in one source that have no default that does something, "Class.Hook"; counts them all.</summary>
    static List<string> IdleHooks(string text, ref int all)
    {
        var idle = new List<string>();
        var types = Type.Matches(text).Select(m => (m.Index, Indent: m.Groups["in"].Length, Name: m.Groups["name"].Value)).ToList();
        foreach (Match m in Hook.Matches(text))
        {
            string owner = types.LastOrDefault(t => t.Index < m.Index && t.Indent < m.Groups["in"].Length).Name ?? "";
            if (owner.Length == 0) continue;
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

    static readonly Regex Strings = new(@"""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])'", RegexOptions.Compiled);
    /// <summary>"Type name" of a field, a local or a parameter.</summary>
    static readonly Regex Declared = new(@"(?<![\w.])(?:\w+\.)*(?<type>[A-Z]\w*)(?:<[^<>;={}]*>)?\??[ \t]+(?<name>\w+)[ \t]*(?=[;,){=])", RegexOptions.Compiled);
    /// <summary>"name = new Type", also through a chain: "var c = field = new Type".</summary>
    static readonly Regex Constructed = new(
        @"\b(?<name>\w+)[ \t]*(?:\?\?=|=)[ \t]*(?=(?:[\w.]+[ \t]*(?:\?\?=|=)[ \t]*)*new[ \t]+(?:\w+\.)*(?<type>[A-Z]\w*))", RegexOptions.Compiled);
    /// <summary>Names whose type the text does not give: var, a pattern's name, a lambda's argument.</summary>
    static readonly Regex Untyped = new(
        @"\bvar[ \t]+(?<name>\w+)[ \t]*(?:=|\bin\b|[;,)])|\bis[ \t]*\{[^{}]*\}[ \t]*(?<name>\w+)|(?<![\w.])(?<name>\w+)[ \t]*=>", RegexOptions.Compiled);
    static readonly Regex Derived = new(@"\bclass[ \t]+(?<name>\w+)(?:<[^>]*>)?(?:\([^)]*\))?[ \t]*:[ \t]*(?:\w+\.)*(?<base>\w+)", RegexOptions.Compiled);
    /// <summary>What stands before the brace of an object initializer.</summary>
    static readonly Regex Opened = new(
        @"(?:new\s+(?:\w+\.)*(?<type>\w+)(?:<[^{}]*>)?|\b(?<type>[A-Z]\w*)\??\s+\w+\s*=\s*new|\b(?<type>[A-Z]\w*)\??\s+\w+\([^{};]*\)\s*(?:=>|\{\s*return)\s*new)\s*(?:\([^{};]*\))?\s*\z",
        RegexOptions.Compiled);
    static readonly Regex Step = new(
        @"[{}]|(?:(?<on>[\w.]+)[!?]?\.)?(?<!\w)(?<name>[A-Z]\w*)\s*(?:\+=|\?\?=|=(?![=>]))", RegexOptions.Compiled);

    /// <summary>One place that sets a name: on a type the text gives, or on a variable declared elsewhere, or neither.</summary>
    readonly record struct Site(string Name, string? Type, string? Variable, string? Member = null);

    /// <summary>One source file as the scan reads it. A type of "" is one the text does not give.</summary>
    sealed class Source
    {
        public string Part = "";
        public int Hooks;
        public List<string> Idle = new();
        public HashSet<string> Names = new(), Reads = new();
        public List<(string Name, string Type)> Members = new();
        public List<(int At, string Name, string Type)> Variables = new();
        public List<Site> Sites = new();
        public List<(string Name, string Base)> Bases = new();
    }

    static Source Read(string path, string text)
    {
        var s = new Source { Part = Part(path) };
        if (path.Replace('\\', '/').Contains("src/Ms2.Ui/")) s.Idle = IdleHooks(text, ref s.Hooks);
        // "A = _ => null, B = _ => null;" gives B its default, it does not wire B
        var declared = Hook.Matches(text).Select(h => h.Index).ToHashSet();
        text = Strings.Replace(text, m => "\"" + new string('_', m.Length - 2) + "\"");
        foreach (Match m in Name.Matches(text)) s.Names.Add(m.Value);
        foreach (Match m in MemberRead.Matches(text)) s.Reads.Add(m.Groups["name"].Value);
        foreach (Match m in Member.Matches(text)) s.Members.Add((m.Groups["name"].Value, m.Groups["type"].Value));
        foreach (Match m in Derived.Matches(text)) s.Bases.Add((m.Groups["name"].Value, m.Groups["base"].Value));
        // a generic's T is no type of its own
        string TypeOf(Match m) => m.Groups["type"].Value is { Length: > 1 } type ? type : "";
        foreach (Match m in Declared.Matches(text))
            if (m.Groups["type"].Value is not ("Func" or "Action")) s.Variables.Add((m.Index, m.Groups["name"].Value, TypeOf(m)));
        foreach (Match m in Constructed.Matches(text)) s.Variables.Add((m.Index + 1, m.Groups["name"].Value, TypeOf(m)));
        foreach (Match m in Untyped.Matches(text)) s.Variables.Add((m.Index, m.Groups["name"].Value, ""));
        s.Variables.Sort((a, b) => a.At.CompareTo(b.At));
        var above = s.Variables.ToLookup(v => v.Name);

        var open = new Stack<string?>();
        foreach (Match m in Step.Matches(text))
        {
            if (m.Value == "{")
            {
                int from = Math.Max(0, m.Index - 400);
                var o = Opened.Match(text[from..m.Index]);
                open.Push(o.Success ? o.Groups["type"].Value : null);
                continue;
            }
            if (m.Value == "}") { open.TryPop(out _); continue; }
            var name = m.Groups["name"];
            int line = name.Index == 0 ? 0 : text.LastIndexOf('\n', name.Index - 1) + 1;
            if (declared.Contains(line) || Declares.IsMatch(text[line..name.Index])) continue;
            string? type = null, variable = null, member = null;
            if (m.Groups["on"] is { Success: true, Value: var on })
            {
                variable = on[(on.LastIndexOf('.') + 1)..];
                if (on.Contains('.')) member = variable;
                foreach (var v in above[variable]) if (v.At < m.Index) type = v.Type;
                if (type != null) variable = null;
            }
            // after ")." or "]." the text does not give the type
            else if (!text.AsSpan(0, m.Index).TrimEnd().EndsWith(".") && open.TryPeek(out var opened)) type = opened;
            s.Sites.Add(new Site(name.Value, string.IsNullOrEmpty(type) ? null : type, variable, member));
        }
        return s;
    }

    /// <summary>The hooks of src/Ms2.Ui that nothing sets.</summary>
    static SortedSet<string> UnsetHooks(IReadOnlyDictionary<string, string> sources, out int hooks)
    {
        var read = sources.AsParallel().Select(f => Read(f.Key, f.Value)).ToList();
        hooks = read.Sum(s => s.Hooks);
        var bases = new Dictionary<string, string>();
        var namesOfPart = new Dictionary<string, HashSet<string>>();
        var readsOfPart = new Dictionary<string, HashSet<string>>();
        var members = read.SelectMany(s => s.Members).Distinct().ToLookup(m => m.Name, m => m.Type);
        var typesOfPart = new Dictionary<(string, string), HashSet<string>>();
        var sites = new Dictionary<string, List<(string Part, Site Site)>>();
        foreach (var s in read)
        {
            foreach (var (name, b) in s.Bases) bases[name] = b;
            if (!namesOfPart.TryGetValue(s.Part, out var named)) namesOfPart[s.Part] = named = new HashSet<string>();
            named.UnionWith(s.Names);
            if (!readsOfPart.TryGetValue(s.Part, out var readTypes)) readsOfPart[s.Part] = readTypes = new HashSet<string>();
            foreach (string r in s.Reads) readTypes.UnionWith(members[r]);
            foreach (var v in s.Variables)
            {
                if (!typesOfPart.TryGetValue((s.Part, v.Name), out var types)) typesOfPart[(s.Part, v.Name)] = types = new HashSet<string>();
                types.Add(v.Type);
            }
            foreach (var site in s.Sites)
            {
                if (!sites.TryGetValue(site.Name, out var of)) sites[site.Name] = of = new();
                of.Add((s.Part, site));
            }
        }
        bool Is(string type, string owner)
        {
            for (int i = 0; i < 10; i++)
            {
                if (type == owner) return true;
                if (!bases.TryGetValue(type, out string? b)) return false;
                type = b;
            }
            return false;
        }
        bool Sets(string part, Site site, string owner)
        {
            // set through the interface the owner is made for ("IDrawn drawn; drawn.Changed = Wake"): the setter need not name the owner
            if (site.Type is ['I', >= 'A' and <= 'Z', ..] through && Is(owner, through)) return true;
            // set on a variable of a derived class: that part need not name the base ("TalkWindow Window; Window.Placed = Place")
            if (site.Type != null && site.Type != owner && Is(site.Type, owner)) return true;
            if (!namesOfPart[part].Contains(owner)
                && (owner.EndsWith("Controller", StringComparison.Ordinal) || !readsOfPart[part].Contains(owner))) return false;
            if (site.Member != null && members[site.Member].Any(t => Is(t, owner))) return true;
            if (site.Type != null) return Is(site.Type, owner);
            if (site.Variable == null || !typesOfPart.TryGetValue((part, site.Variable), out var types)) return true;
            return types.Contains("") || types.Count > 3 || types.Any(t => Is(t, owner));
        }
        var unset = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string hook in read.SelectMany(s => s.Idle))
        {
            int dot = hook.IndexOf('.');
            string owner = hook[..dot];
            if (!sites.TryGetValue(hook[(dot + 1)..], out var set) || !set.Any(p => Sets(p.Part, p.Site, owner))) unset.Add(hook);
        }
        return unset;
    }

    static IEnumerable<string> Words(string hooks) => hooks.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    static IEnumerable<string> Listed(string hooks) => Words(hooks).Select(h => h.Replace(".", "Controller."));

    [Test]
    public void EveryHookIsSetOrHasItsReason()
    {
        string root = Root();
        var sources = new[] { "src", "game" }.SelectMany(d => Sources(Path.Combine(root, d))).AsParallel()
            .ToDictionary(f => Path.GetRelativePath(root, f), f => StripComments(File.ReadAllText(f)));
        var unset = UnsetHooks(sources, out int hooks);
        Assert.That(hooks, Is.GreaterThan(2000), "the scan reads the hooks");

        var others = Others.SelectMany(u => Words(u.Hooks)).ToList();
        var listed = Unset.SelectMany(u => Listed(u.Hooks)).Concat(others).ToList();
        Assert.That(listed, Is.Unique);
        var found = unset.Except(listed).ToList();
        Assert.That(found, Is.Empty, "nothing sets these hooks: wire them in the host, give them a default, or list them with the reason:\n" + string.Join("\n", found));
        var stale = Unset.Where(u => u.Reason != InWork).SelectMany(u => Listed(u.Hooks)).Concat(Others.Where(u => u.Reason != InWorkPhone).SelectMany(u => Words(u.Hooks))).Except(unset).ToList();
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

    [Test]
    public void AHookSetThroughItsInterfaceIsSet()
    {
        var sources = new Dictionary<string, string>
        {
            ["src/Ms2.Ui/Planted.cs"] = @"namespace N;
public interface IShown
{
    Action Changed { get; set; }
}
public abstract class PlantedPart : IShown
{
    public Action Changed { get; set; }
    public Action Lost { get; set; }
}
public class OtherPart : IOther
{
    public Action Changed { get; set; }
}
",
            ["game/ui/Canvas.cs"] = "class Canvas { readonly IShown shown; void Start() { shown.Changed = Wake; } }",
        };
        Assert.That(UnsetHooks(sources, out _), Is.EqualTo(new[] { "OtherPart.Changed", "PlantedPart.Lost" }));
    }

    [Test]
    public void AnotherControllersHookOfTheSameNameDoesNotHideAnUnsetOne()
    {
        const string controllers = @"namespace N;
public class FirstController
{
    public Action Sound;
    public Action Closing;
    public Action Chained;
}
public sealed class ChildController : FirstController
{
    public Func<int> Count = () => 0;
}
public sealed class SecondController
{
    public Action Sound;
    public Action Closing;
    public Func<int> Count = () => 0;
    public Action Chained;
    public Action ByCall;
}
";
        const string host = @"namespace N;
partial class Host
{
    SecondController second;
    void Open()
    {
        var c = new FirstController { Sound = Play };
        c.Closing = Stop;
        var d = second = new SecondController();
        d.Chained = Run;
        Find(""x {"").ByCall += Run;
    }
    void Child() { ChildController e = new() { Count = Three }; e.Chained += Run; }
}
";
        var sources = new Dictionary<string, string> { ["src/Ms2.Ui/Planted.cs"] = controllers, ["game/ui/Host.cs"] = host };
        Assert.That(UnsetHooks(sources, out _), Is.EqualTo(new[] { "SecondController.Closing", "SecondController.Count", "SecondController.Sound" }));
        // a field of the other file of the class
        sources["game/ui/Host.More.cs"] = "partial class Host { void More() { second.Sound += Play; second.Closing ??= Stop; second.Count = Three; } }";
        Assert.That(UnsetHooks(sources, out _), Is.Empty);
    }

    [Test]
    public void AHookOfAClassBesideTheControllersIsFoundToo()
    {
        const string book = @"namespace N;
public sealed class PlantedBook
{
    public Func<int> Period = () => 0;
    public Func<int> Count;
    public event Action Changed;
}
";
        const string session = @"namespace N;
public partial class Session
{
    public PlantedBook Book { get; } = new();
    public Session Other;
}
";
        const string host = @"namespace N;
partial class Host
{
    Other Book;
    void Open(Session live)
    {
        var b = live.Book;
        b.Count = Three;
        live.Book.Changed += Refresh;
        Book.Period = Never;
    }
}
";
        var sources = new Dictionary<string, string> { ["src/Ms2.Ui/PlantedBook.cs"] = book, ["game/net/Session.cs"] = session, ["game/ui/Host.cs"] = host };
        Assert.That(UnsetHooks(sources, out _), Is.EqualTo(new[] { "PlantedBook.Period" }));
        sources["game/ui/Host.More.cs"] = "partial class Host { void More(Session live) { live.Book.Period = Seven; } }";
        Assert.That(UnsetHooks(sources, out _), Is.Empty);
    }
}
