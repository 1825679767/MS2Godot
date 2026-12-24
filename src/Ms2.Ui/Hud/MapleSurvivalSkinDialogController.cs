using Ms2.Avm2;
using Ms2.Formats.World;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMapleSurvivalSkinDialog (the restored client's maplesurvivalskindialog.cpp, ported from the GMS 2019 client 0x7a4890-0x7a64c0;
/// UI id 0x4fc3, type name "MapleSurvivalSkinDialog", movie uimaplesurvivalskindialog): the Mushking Royale skins the player owns,
/// opened by the pass window's "+" on a skin slot (<see cref="MapleSurvivalPassDialogController.OpenSkinWindow"/>). Three
/// categories (tail, riding, gliding: the manager's three skin slots), the owned unexpired skins of the picked one in a 60x60 tile
/// list (the equipped one marked "active"), a tooltip per skin (its name, description and end time), put on (mode 8 with the skin)
/// and take off (mode 8 with 0), and a copy of the local player in m_skinPreview with the Mushking shrink effect.
/// <para>The preview avatar is the host's (<see cref="Avatar"/> takes the mouse turn and zoom). A row pick stops the avatar's
/// tail (<see cref="StopTail"/>) and then shows the skin on it (<see cref="PreviewSkin"/>: a tail effect, a mount or a glide,
/// <see cref="AvatarSkinPreview"/>).</para>
/// </summary>
public sealed class MapleSurvivalSkinDialogController : UiController
{
    public MapleSurvivalSkinDialogController(MapleSurvivalManager survival) => Survival = survival ?? new MapleSurvivalManager();

    public override string Movie => "uimaplesurvivalskindialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => Name;                 // GetTypeName (GMS 0x7a4890)
    public const string Name = "MapleSurvivalSkinDialog";
    public const int UiId = 0x4fc3;

    /// <summary>The Mushking shrink effect (additional effect 71000068, level 1) GMS 0x7a64c0 puts on the preview avatar.</summary>
    public const int ShrinkEffect = 71000068;
    /// <summary>vfunc_25 (GMS 0x7a4950): the character camera with its target 30 lower and a 300 minimum distance.</summary>
    public const float CameraMinDistance = 300f, CameraTargetDrop = 30f;
    /// <summary>The tooltip's align (GMS 0x6a5400(5)).</summary>
    public const int TooltipAlign = 5;

    static readonly string[] CategoryKeys =
        { "s_maple_survival_ui_skin_category1", "s_maple_survival_ui_skin_category2", "s_maple_survival_ui_skin_category3" };

    public MapleSurvivalManager Survival { get; }

    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> SystemNotice = _ => { };
    public Func<MapleSurvivalTable> Table = () => null;
    /// <summary>CStringTable 0x51 / 0x52: a skin's name and description.</summary>
    public Func<int, string> SkinName = _ => "", SkinDescription = _ => "";
    /// <summary>WorldService::GetLocalPlayer exists (CreateAvatar makes nothing without one).</summary>
    public Func<bool> HasLocalPlayer = () => true;
    /// <summary>UIAvatarPC::vfunc_1's CLimitCharRotate; null: no limit.</summary>
    public AvatarRotateLimit RotateLimit;

    /// <summary>The row preview of OnItemSelect on the avatar: (category, value1).</summary>
    public Action<int, int> PreviewSkin;
    /// <summary>FUN_141663ea0 on the avatar's PC: its tail stopped, on every pick that names a row (before the skin lookup).</summary>
    public Action StopTail;

    /// <summary>The preview avatar's turn and zoom (UIAvatarBase::vfunc_27); null while no avatar is made.</summary>
    public AvatarControl Avatar { get; private set; }

    object items, category, okButton, cancelButton, skinPreview;
    readonly List<int> ids = new();
    int slot;

    /// <summary>m_nSlot: the category the window opens on (0 tail, 1 riding, 2 gliding).</summary>
    public int Slot => slot;
    /// <summary>m_ids: the skin of each list row.</summary>
    public IReadOnlyList<int> Ids => ids;

    bool Loaded => Host?.Entity != null && items != null;

    /// <summary>
    /// OnLoadComplete (GMS 0x7a5eb0): the close button and drag bar; the list, the category bar, ok and cancel; the list's
    /// listIndexChange, the clicks and the bar's clikIndexChange; the three category labels, validateNow and the slot's index;
    /// then RefreshSkins and CreateAvatar. Without the movie's root the window closes; on the global client (@0x140699310) also
    /// without the list, the bar or a button.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) { Close(); return; }
        if (Host.Child("m_closeButton") is { } close) Click(close, "skin close", Close);
        if (Host.Child("m_dragBar") is { } bar) Host.Invoke(Host.Entity, "setDragBar", bar);
        items = Host.Child("m_items");
        category = Host.Child("m_category");
        okButton = Host.Child("m_okButton");
        cancelButton = Host.Child("m_cancelButton");
        skinPreview = Host.Child("m_skinPreview");
        if (Survival.Gms2() && (items == null || category == null || okButton == null || cancelButton == null)) { Close(); return; }
        if (items != null) Listen(items, "listIndexChange", "skin select", OnItemSelect);
        Click(okButton, "skin ok", OnOk);
        Click(cancelButton, "skin cancel", OnCancel);
        if (category != null)
        {
            Listen(category, "clikIndexChange", "skin category", OnCategoryChange);
            var dp = Host.Get(category, "dataProvider");
            if (Rt.IsNullish(dp))
            {
                dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
                Host.Set(category, "dataProvider", dp);
            }
            foreach (var key in CategoryKeys) Host.Invoke(dp, "push", Host.Obj(("label", CommonByKey(key))));   // ASButtonBar::AddItem
            Validate(category);
            Host.Set(category, "selectedIndex", slot);
        }
        RefreshSkins();
        CreateAvatar();
    }

    /// <summary>CreateAvatar (GMS 0x7a5ac0): a copy of the local player, once; none without a local player. The host's avatar is
    /// ready as soon as it is made, so vfunc_o178_1 (GMS 0x7a64c0: the loaded avatar, the shrink effect, LoadRenderTarget) follows
    /// at once; the host gives the view its shrink when the render target asks for it.</summary>
    void CreateAvatar()
    {
        if (Avatar != null || !HasLocalPlayer()) return;
        Avatar = new AvatarControl(RotateLimit ?? new AvatarRotateLimit(0, 360), 0, 0, 90);
        LoadRenderTarget();
    }

    /// <summary>vfunc_28 (GMS 0x7a48f0): the dialog's own calls, then the avatar's (the preview's mouse turn and zoom).</summary>
    public override bool OnCallback(string name, object[] args) =>
        Avatar != null && name.StartsWith("OnAvatar", StringComparison.OrdinalIgnoreCase) && Avatar.OnCallback(name, args ?? Array.Empty<object>());

    /// <summary>LoadRenderTarget (GMS 0x7a6450): m_skinPreview.loadRenderTarget("").</summary>
    void LoadRenderTarget() { if (skinPreview != null) Host.Invoke(skinPreview, "loadRenderTarget", ""); }
    /// <summary>UnloadRenderTarget (GMS 0x7a4b60, 0x7a5270): m_skinPreview.unloadRenderTarget().</summary>
    void UnloadRenderTarget() { if (skinPreview != null) Host.Invoke(skinPreview, "unloadRenderTarget"); }

    /// <summary>vfunc_26 (GMS 0x7a5270): the children dropped, the render target unloaded, the avatar dropped; on the global client
    /// (@0x140699b10) the category goes back to the first.</summary>
    public override void Close()
    {
        if (IsClosed) return;
        UnloadRenderTarget();
        items = category = okButton = cancelButton = skinPreview = null;
        ids.Clear();
        Avatar = null;
        if (Survival.Gms2()) slot = 0;
        base.Close();
    }

    /// <summary>SetSlot (the pass window's "+", GMS 0x7a1420): the category, and the bar's index while the movie is up.</summary>
    public void SetSlot(int n)
    {
        if (n < 0 || n > 2) return;
        slot = n;
        if (Loaded && category != null) Host.Set(category, "selectedIndex", n);
    }

    /// <summary>SelectedCategory: the bar's index (m_nSlot without the bar); -1 outside 0..2.</summary>
    public int SelectedCategory()
    {
        int n = slot;
        if (Loaded && category != null) n = Rt.ToInt32(Host.Get(category, "selectedIndex"));
        return n is >= 0 and <= 2 ? n : -1;
    }

    /// <summary>OnCategoryChange (GMS 0x7a5ea0): the bar's index becomes the slot, then RefreshSkins.</summary>
    void OnCategoryChange()
    {
        int n = SelectedCategory();
        if (n >= 0) slot = n;
        RefreshSkins();
    }

    long NowUnix() => new DateTimeOffset(Model.Now).ToUnixTimeSeconds();

    /// <summary>
    /// RefreshSkins (GMS 0x7a5b90): the list reset; for each owned skin of the category that the skin table has and that has not
    /// expired, a row {id, expireDate (the expiry as decimal text), imagePath, active (it is the equipped one)}; no row selected.
    /// </summary>
    public void RefreshSkins()
    {
        if (!Loaded) return;
        Host.Invoke(items, "resetRenderer");
        var dp = Host.Get(items, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        ids.Clear();
        int cat = SelectedCategory();
        if (cat < 0) return;
        var skins = Table()?.Skins;
        var s = Survival.SkinSlots[cat];
        long now = NowUnix();
        if (skins != null && !Rt.IsNullish(dp))
            foreach (var owned in s.Skins)
            {
                if (!skins.TryGetValue(owned.Id, out var info) || owned.Expiry < now) continue;
                Host.Invoke(dp, "push", Host.Obj(("id", owned.Id), ("expireDate", owned.Expiry.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("imagePath", info.ImagePath ?? ""), ("active", owned.Id == s.Equipped)));
                ids.Add(owned.Id);
            }
        Host.Set(items, "selectedIndex", -1);
    }

    int SelectedRow() => items == null ? -1 : Rt.ToInt32(Host.Get(items, "selectedIndex"));

    /// <summary>OnItemSelect (GMS 0x7a5440): the picked row's skin on the avatar: <see cref="PreviewSkin"/> with the category and the
    /// skin's value1 (the tail id, the mount item or the glider item), after <see cref="StopTail"/> (the restore's
    /// maplesurvivalskindialog.cpp:250-288: the tail stop comes before the table lookup, so a skin the table lacks still stops
    /// it).</summary>
    void OnItemSelect()
    {
        if (!Loaded || Avatar == null) return;
        int cat = SelectedCategory(), row = SelectedRow();
        if (cat < 0 || row < 0 || row >= ids.Count || ids[row] == 0) return;
        StopTail?.Invoke();
        if (Table()?.Skins is not { } skins || !skins.TryGetValue(ids[row], out var info)) return;
        PreviewSkin?.Invoke(cat, info.Value1);
    }

    /// <summary>Global OnOk and OnCancel: on a survival field medals stay as they are.</summary>
    bool NotHere()
    {
        if (!Survival.Gms2() || !Survival.OnSurvivalField()) return false;
        Notice("s_maple_survival_ui_skin_err_not_here");
        return true;
    }

    void Notice(string key) => SystemNotice(CommonByKey(key));

    /// <summary>OnOk (GMS 0x7a5680): no row picked, the skin already on, or an expired (or no longer owned) skin each give their
    /// line, on the global client a survival field too; else EquipSkin(category, skin).</summary>
    public void OnOk()
    {
        if (items == null) return;
        int row = SelectedRow();
        if (row < 0 || row >= ids.Count) { Notice("s_maple_survival_ui_skin_err_no_select_item"); return; }
        int id = ids[row], cat = SelectedCategory();
        if (id == 0 || cat < 0) return;
        var s = Survival.SkinSlots[cat];
        if (s.Equipped == id) { Notice("s_maple_survival_ui_skin_err_already_puton"); return; }
        long? expiry = null;
        foreach (var owned in s.Skins) if (owned.Id == id) { expiry = owned.Expiry; break; }
        if (expiry is not { } e || e < NowUnix()) { Notice("s_item_err_puton_expired"); return; }
        if (NotHere()) return;
        Survival.EquipSkin(cat, id);
    }

    /// <summary>OnCancel (GMS 0x7a5910): nothing on gives its line, else EquipSkin(category, 0).</summary>
    public void OnCancel()
    {
        int cat = SelectedCategory();
        if (!Loaded || cat < 0) return;
        if (Survival.SkinSlots[cat].Equipped == 0) { Notice("s_maple_survival_ui_skin_err_not_puton"); return; }
        if (NotHere()) return;
        Survival.EquipSkin(cat, 0);
    }

    /// <summary>
    /// vfunc_49 (GMS 0x7a4bb0): the row object's id and expireDate. s_maple_survival_ui_skin_tooltip with "\n" made a line break,
    /// {0} the skin's name and {1} its description; unless the skin never expires (INT64_MAX), a line break and s_item_end_time
    /// (s_item_end_time_expired once past) with the end's year, month, day, hour and minute. The restore also leaves the line out
    /// for a time the date conversion cannot break down (year 0, or past what it converts), as a skin that never expires.
    /// The global client still says when it ends in the very second it does (@0x140699d10). A text tooltip with align 5.
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (args is not { Length: > 0 } || Rt.IsNullish(args[0]) || args[0] is not AsObject row) return null;
        var idValue = Host.Get(row, "id");
        if (Rt.IsNullish(idValue)) return null;
        int id = Rt.ToInt32(idValue);
        long.TryParse(Rt.ToString(Host.Get(row, "expireDate")) ?? "", System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out long expire);
        return AsTooltipOf(TooltipText(id, expire));
    }

    static AsTooltip AsTooltipOf(string text)
    {
        var tip = AsTooltip.Text(text);
        tip?.SetTooltipAlign(TooltipAlign);
        return tip;
    }

    /// <summary>The tooltip text of a skin with its expiry (unix seconds).</summary>
    public string TooltipText(int id, long expire)
    {
        string text = (CommonByKey("s_maple_survival_ui_skin_tooltip") ?? "").Replace("\\n", "\n")
            .Replace("{0}", SkinName(id) ?? "").Replace("{1}", SkinDescription(id) ?? "");
        if (expire == long.MaxValue) return text;
        var d = DateParts(expire);
        if (d.Year <= 0) return text;
        int[] parts = { d.Year, d.Month, d.Day, d.Hour, d.Minute };
        return text + "\n" + FillArgs(CommonByKey(expire > NowUnix() - (Survival.Gms2() ? 1 : 0) ? "s_item_end_time" : "s_item_end_time_expired"), parts);
    }

    /// <summary>FUN_14088dfa0(time, 0); a time past what the conversion takes is year 0.</summary>
    static UgcReserveDate DateParts(long unix) =>
        unix > DateTimeOffset.MaxValue.ToUnixTimeSeconds() - 86400 ? default : UgcReserveDate.FromUnixSeconds(unix, 0);

    /// <summary>FillArgs: "\n" made a line break, then {i} the number and {i:02d} the number zero-padded to two digits.</summary>
    static string FillArgs(string text, int[] args)
    {
        text = (text ?? "").Replace("\\n", "\n");
        for (int i = 0; i < args.Length; i++)
        {
            string v = args[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            text = text.Replace("{" + i + "}", v).Replace("{" + i + ":02d}", args[i].ToString("00", System.Globalization.CultureInfo.InvariantCulture));
        }
        return text;
    }

    Func<object[], object> Handler(string name, Action a) => _ => { Host.RT.Guard(name, a); return null; };

    void Click(object button, string name, Action a)
    {
        if (button != null) Host.Invoke(button, "addEventListener", "buttonClick", Handler(name, a), false, 0, false);
    }

    void Listen(object target, string evt, string name, Action a) =>
        Host.Invoke(target, "addEventListener", evt, Handler(name, a), false, 0, false);

    /// <summary>ASUIComponent::vfunc_24(true): invalidate, then validateNow.</summary>
    void Validate(object c)
    {
        Host.Invoke(c, "invalidate");
        Host.Invoke(c, "validateNow");
    }
}
