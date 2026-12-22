using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUGCBannerDialog (uiugcbannerdialog.cpp:161-808, UI id 0x4e70, movie <c>uiugcbannerdialog</c>, type <c>UGCBannerDialog</c>):
/// the timed ad-banner upload and hour-reservation dialog opened by <see cref="UgcManager.OpenBannerUpload"/> for banners
/// with <c>ad == 1</c>.
/// </summary>
public sealed class UgcBannerDialogController : UiController, IMessageBoxListener
{
    public const int UiId = UgcManager.BannerDialogId;   // 0x4e70

    readonly HashSet<int> pickedHours = new();
    readonly int checkTime;

    UgcReserveDate openDate;
    UgcReserveDate selectedDate;
    int dayOffset;
    int lastHour = -1;
    uint lastTickMs;
    bool hasLastTick;
    bool thumbnailChanged;
    /// <summary>A mode 0x13 reserve is out and its 0x14 (or the upload error) has not come back. The client's terms box is
    /// modal over the dialog, so one agreement sends one 0x13 (OnMessage, uiugcbannerdialog.cpp:301-313); a second Upload
    /// click while it is out would reserve the hours twice and fail the second 0x14 with 0x2b (:508-509).</summary>
    bool reservePending;

    /// <summary>A reserve request is out (see <see cref="reservePending"/>).</summary>
    public bool ReservePending => reservePending;

    /// <summary>The reserve's answer came (mode 0x14 or the mode 0 upload error).</summary>
    public void ReserveAnswered() => reservePending = false;

    /// <summary>UIUGCBannerDialog::UIUGCBannerDialog (@0x141b34100, uiugcbannerdialog.cpp:161-170): tween on, reads UgcBannerCheckTime.</summary>
    public UgcBannerDialogController(UgcManager manager)
    {
        Manager = manager;
        checkTime = manager.GameTables.UgcBannerCheckTime;
    }

    public UgcManager Manager { get; }
    public override string Movie => "uiugcbannerdialog";
    protected override bool TweenEnabled => true;   // UIUGCBannerDialog ctor: SetTweenEnabled(1) (uiugcbannerdialog.cpp:168)
    protected override string EntityMethod => "buildUGCFiles";
    public override string TypeName => "UGCBannerDialog";

    /// <summary>m_188: active banner id (0 when closed).</summary>
    public int BannerId { get; private set; }
    /// <summary>m_1f4: current day offset within [MinDayOffset .. MaxDayOffset].</summary>
    public int DayOffset => dayOffset;
    /// <summary>m_1c0: currently displayed reservation day.</summary>
    public UgcReserveDate SelectedDate => selectedDate;
    /// <summary>m_1f8: currently picked hour slots (0..23) on <see cref="SelectedDate"/>.</summary>
    public IReadOnlySet<int> PickedHours => pickedHours;

    int MinDayOffset => checkTime < 24 ? 0 : 1;
    int MaxDayOffset => checkTime < 24 ? 2 : 3;

    /// <summary>OnLoadInit + OnLoadComplete (@0x141b346a0, @0x141b34850, uiugcbannerdialog.cpp:246-291).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        var ctrl = Manager.Current;
        if (ctrl == null || ctrl.Dialog != UiId || ctrl.Kind != UgcManager.BannerKind || ctrl.Viewer is not BannerUploadViewer viewer)
        {
            Close();
            return;
        }
        BannerId = viewer.BannerId;
        long now = (Manager.ServerTime ?? Manager.Now)();
        openDate = UgcReserveDate.FromUnixSeconds(now, 0);
        selectedDate = UgcReserveDate.FromUnixSeconds(now, 0);
        dayOffset = checkTime >= 24 ? 1 : 0;
        RefreshFileList();
        drawnRows = null;
        RefreshTimeReserve();
        SetDateText();
        SetUploadFolder();
        SetPriceText(0);
    }

    /// <summary>vfunc_67 (@0x141b34410, uiugcbannerdialog.cpp:194-205): closes and notifies CUgcManager::OnUploadResult(0x4e70).</summary>
    public override void Close()
    {
        base.Close();
        Manager.OnUploadResult(UiId);
        BannerId = 0;
        pickedHours.Clear();
        lastTickMs = 0;
        hasLastTick = false;
        lastHour = -1;
        thumbnailChanged = false;
        reservePending = false;
    }

    /// <summary>vfunc_72 (@0x141b34520, uiugcbannerdialog.cpp:208-243): 500ms server-hour &amp; reserve refresh, plus thumbnail update.</summary>
    public void Tick(uint nowMs)
    {
        if (IsClosed || BannerId == 0) return;
        if (!hasLastTick) { lastTickMs = nowMs; hasLastTick = true; }
        if (nowMs - lastTickMs >= 500u)
        {
            lastTickMs = nowMs;
            var now = UgcReserveDate.FromUnixSeconds((Manager.ServerTime ?? Manager.Now)(), 0);
            if (now.Hour != lastHour)
            {
                lastHour = now.Hour;
                var shifted = openDate.AddHours(checkTime);
                bool changed = shifted.Date == selectedDate.Date;
                if (Manager.ReserveChanged)
                {
                    changed = true;
                    Manager.ReserveChanged = false;
                }
                if (changed) RefreshTimeReserve();
            }
        }
        if (thumbnailChanged)
        {
            UpdateThumbnailImage();
            thumbnailChanged = false;
        }
    }

    /// <summary>vfunc_ugc_4 (@0x141b35420, uiugcbannerdialog.cpp:482-487): marks thumbnail dirty when our dialog matches.</summary>
    public void ThumbnailChanged(int dialog)
    {
        if (dialog == UiId) thumbnailChanged = true;
    }

    /// <summary>vfunc_28 (@0x141b34b60, uiugcbannerdialog.cpp:335-430): dispatches movie callbacks.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        int ArgInt(int idx) => (int)Rt.ToNumber(args.ElementAtOrDefault(idx));
        switch (name.ToLowerInvariant())
        {
            case "onopenfolder":
                Manager.OpenUploadFolder(UgcManager.BannerKind);
                return true;
            case "onpreview":
                if (args.Length > 0) PreviewFile(ArgInt(0));
                return true;
            case "onupload":
                if (args.Length > 0) UploadFile(ArgInt(0));
                return true;
            case "onnewdraw":
                if (Manager.HasViewerContent()) RefreshFileList();
                return true;
            case "onaddimage":
                OnAddImage();
                return true;
            case "onscrollposition":
                if (args.Length > 0)
                {
                    int idx = ArgInt(0);
                    if (idx >= 0) BuildScrollPosition(idx);
                }
                return true;
            case "onscrollpositionreserve":
                RefreshTimeReserve();
                return true;
            case "ontimereserve":
                if (args.Length >= 2)
                {
                    int hour = ArgInt(0);
                    if (hour >= 0) SetHourPicked(hour, Ms2.Avm2.Rt.ToBoolean(args[1]));
                }
                return true;
            case "ondateoffset":
                if (args.Length > 0) MoveDay(ArgInt(0));
                return true;
            case "onitemdoubleclick":
                if (args.Length > 0)
                {
                    int idx = ArgInt(0);
                    if (idx == -1) { Manager.Box?.Invoke(0x2e0, null, ""); return true; }
                    Manager.OpenFileInPaint(idx);
                }
                return true;
        }
        return false;
    }

    /// <summary>vfunc_49 (@0x141b35070, uiugcbannerdialog.cpp:433-479): image thumbnail and hourly time-slot tooltips.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string kind = Rt.ToString(args.ElementAtOrDefault(0)) ?? "";
        if (kind == "image")
        {
            if (args.ElementAtOrDefault(1) is not AsObject renderer) return null;
            if (Host.Get(renderer, "data") is not AsObject data) return null;
            var tip = new AsTooltip();
            if (!tip.ApplyTextTooltip(Rt.ToString(Host.Get(data, "tooltip")) ?? "")) return null;
            tip.SetTooltipAlign(2);
            tip["offsetX"] = -4;
            tip["offsetY"] = 1;
            return tip;
        }
        if (kind.Contains("m_timeSlot", StringComparison.Ordinal))
        {
            int hour = Atoi(kind, 10, 2);   // atoi(strType.Mid(10, 2)): "m_timeSlot5" and "m_timeSlot05" are hour 5
            if (hour < 0 || hour >= 24) return null;
            var banner = Manager.GameTables.FieldBanners.GetBanner(BannerId);
            if (banner == null) return null;
            string price = Manager.FormatPrice(PayType(), banner.GetHourly(hour));
            string fmt = Manager.GameTables.Common(0x9b6);
            if (string.IsNullOrEmpty(fmt)) fmt = MessageBoxData.Common(0x9b6);
            string text = Ms2.Quest.ClientFormat.Format(string.IsNullOrEmpty(fmt) ? "{0}" : fmt, price);
            var tip = new AsTooltip();
            if (!tip.ApplyTextTooltip(text)) return null;
            return tip;
        }
        return null;
    }

    /// <summary>OnMessage (@0x141b34910, uiugcbannerdialog.cpp:301-332): terms agreement sends mode 0x13; "noexist" refreshes.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        if (button == 0)
        {
            if (MessageBoxQueue.TermsAgreed(tag))
                reservePending = Manager.ReserveBannerHours(pickedHours, selectedDate.Date);
            else if (tag == "noexist")
            {
                RefreshFileList();
                SelectThumbnail(-1);
                Manager.Current?.Viewer?.Restore();
            }
            MessageBoxQueue.Next();
            return true;
        }
        MessageBoxQueue.Next();
        return false;
    }

    /// <summary>OnUploadResult (@0x141b35480, uiugcbannerdialog.cpp:490-501): 0 shows box 0x468, nonzero shows notice; closes.</summary>
    public void OnUploadResult(int result)
    {
        reservePending = false;
        if (result == 0) Manager.Box?.Invoke(0x468, null, "");
        else if (UgcManager.ResultMessage(result) is { Length: > 0 } text) Manager.Notice?.Invoke(text);
        Close();
    }

    /// <summary>
    /// FUN_141b35540 (@0x141b35540, uiugcbannerdialog.cpp:504-527): validates mode 0x14 pre-reserve reply, stores
    /// the server's reserved slots on <see cref="BannerUploadViewer.Reserves"/>, clears picked hours, and begins upload.
    /// </summary>
    public int OnPreReserve(UgcBannerPreReserve pre)
    {
        reservePending = false;
        if (pre == null || pre.BannerId != BannerId) return 0x2a;
        if (pre.Reserves.Count != pickedHours.Count) return 0x2b;
        var ctrl = Manager.Current;
        if (ctrl == null) return 0xd;
        if (ctrl.Kind != UgcManager.BannerKind) return 0x5b;
        if (ctrl.Viewer is not BannerUploadViewer viewer) return 0x11;
        viewer.Reserves.Clear();
        foreach (var slot in pre.Reserves) viewer.Reserves.Add(slot);
        pickedHours.Clear();
        Manager.StartUpload();
        return 0;
    }

    /// <summary>RefreshFileList (@0x141b358d0, uiugcbannerdialog.cpp:545-554).</summary>
    public void RefreshFileList()
    {
        if (Host?.Entity == null) return;
        Manager.RefreshLocalFiles(UgcManager.BannerKind);
        Host.Invoke(Host.Entity, "buildUGCFiles", Manager.FileCount, (object)Manager.Rows(16, 0));
    }

    /// <summary>The same day drawn again with the other names, in place: without the last page's rows the movie does not slide it in, so
    /// the page with the old names is not seen on its way out.</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity == null) return;
        Host.SetSlot(Host.Entity, "m_prevData", null);
        drawnRows = null;
        RefreshTimeReserve();
    }

    /// <summary>The rows of the page on screen, which the movie writes into the page that slides out.</summary>
    List<Dictionary<string, object>> drawnRows;

    /// <summary>RefreshTimeReserve (@0x141b359b0, uiugcbannerdialog.cpp:557-568). With streamer mode on the hours' owners are labels.</summary>
    public void RefreshTimeReserve()
    {
        if (Host?.Entity == null) return;
        selectedDate = openDate.AddHours(dayOffset * 24 + checkTime);
        var arr = Manager.BuildTimeReserveRows(BannerId, selectedDate.Date, pickedHours);
        if (IsStreamerMode) foreach (var row in arr) row["name"] = ShownName((string)row["name"]);
        if (Host.Child("m_reserveList") is { } reserve && Host.Get(reserve, "m_list") is { } pages)
        {
            bool next = Rt.ToBoolean(Host.GetSlot(Host.Entity, "m_next"));
            KeepCaptions(Host.Get(pages, next ? "m_right" : "m_left"), arr);
            KeepCaptions(Host.Get(pages, next ? "m_left" : "m_right"), drawnRows);
        }
        drawnRows = arr;
        Host.Invoke(Host.Entity, "buildTimeReserve", dayOffset, (object)arr, MinDayOffset, MaxDayOffset);
    }

    /// <summary>A slot that gets another name writes the bare name, and its "reserved" or "pending" caption only when its state changes too
    /// (UGCBannerTimeSlot.setPostName, setState). So a slot that keeps its state and changes its name forgets the state first.</summary>
    void KeepCaptions(object page, List<Dictionary<string, object>> rows)
    {
        if (Rt.IsNullish(page) || rows == null) return;
        for (int i = 0; i < rows.Count; i++)
        {
            if ((int)rows[i]["state"] == 0 || Host.Child(SlotNames[i], page) is not { } slot) continue;
            if (Rt.ToInt32(Host.GetSlot(slot, "m_stateNum")) == (int)rows[i]["state"] && Rt.ToString(Host.GetSlot(slot, "m_postName")) != (string)rows[i]["name"])
                Host.SetSlot(slot, "m_stateNum", -1);
        }
    }

    static readonly string[] SlotNames = Enumerable.Range(0, 24).Select(i => "m_timeSlot" + i.ToString("00")).ToArray();

    /// <summary>SetUploadFolder (@0x141b35b80, uiugcbannerdialog.cpp:571-583). Neither the KMS2 nor the GMS2 movie declares
    /// setFolder, so the client's Invoke finds no member and does nothing; the call is kept for a movie that has it.</summary>
    void SetUploadFolder()
    {
        if (Host?.Entity == null || !Host.Has(Host.Entity, "setFolder")) return;
        Host.Invoke(Host.Entity, "setFolder", UgcManager.FolderOf(UgcManager.BannerKind));
    }

    /// <summary>PreviewFile (@0x141b35d00, uiugcbannerdialog.cpp:592-610).</summary>
    public bool PreviewFile(int index)
    {
        if (index == -1) { Manager.Box?.Invoke(0x2e0, null, ""); return false; }
        if (!Manager.FileExists(index)) { Manager.Box?.Invoke(0x2e2, this, "noexist"); return false; }
        if (!Manager.Preview(UgcManager.BannerKind, index)) { Manager.CommonNotice?.Invoke(0x2e1); return false; }
        return true;
    }

    /// <summary>UploadFile (@0x141b35e10, uiugcbannerdialog.cpp:613-644): validates block, selection, hours, price, file, then terms.</summary>
    public bool UploadFile(int index)
    {
        if (reservePending) return false;
        if (Manager.BlockNotice(UgcManager.BannerAction, this)) return false;   // uiugcbannerdialog.cpp:616
        if (index == -1) { Manager.Box?.Invoke(0x2e0, null, ""); return false; }
        if (pickedHours.Count == 0) { Manager.Box?.Invoke(0x2e4, null, ""); return false; }
        long price = TotalPrice();
        if (!Manager.CanPay(PayType(), price)) return false;
        if (!Manager.IsCurrentUploadFile(index)) { Manager.Box?.Invoke(0x2e2, this, "noexist"); return false; }
        MessageBoxQueue.ShowTerms(this, 1, 0x9d4, 0x9cf);
        return true;
    }

    void OnAddImage() => Manager.AddImage("./", UgcManager.ImageFilter, added =>
    {
        if (!added || IsClosed) return;
        RefreshFileList();
        SelectThumbnail(0);
    });

    /// <summary>FUN_141b36140 (@0x141b36140, uiugcbannerdialog.cpp:667-678).</summary>
    void BuildScrollPosition(int index)
    {
        if (index == -1 || Host?.Entity == null) return;
        int pos = index << 2;
        Host.Invoke(Host.Entity, "buildScrollPosition", pos, (object)Manager.Rows(16, pos));
    }

    /// <summary>SetHourPicked (@0x141b36230, uiugcbannerdialog.cpp:681-690).</summary>
    public void SetHourPicked(int hour, bool picked)
    {
        if (picked) pickedHours.Add(hour);
        else pickedHours.Remove(hour);
        UpdateTotalPrice();
        MarkReserveListDirty();
    }

    /// <summary>MoveDay (@0x141b362b0, uiugcbannerdialog.cpp:693-710): clamps dayOffset to [MinDayOffset..MaxDayOffset].</summary>
    public void MoveDay(int offset)
    {
        int next = Math.Clamp(dayOffset + offset, MinDayOffset, MaxDayOffset);
        if (next == dayOffset) return;
        dayOffset = next;
        pickedHours.Clear();
        RefreshTimeReserve();
        SetDateText();
        UpdateTotalPrice();
    }

    void UpdateThumbnailImage()
    {
        if (Manager.Current?.File != null && Host?.Entity != null)
            Host.Invoke(Host.Entity, "updateThumbnailImage");
    }

    /// <summary>SelectThumbnail (@0x141b364a0, uiugcbannerdialog.cpp:726-742).</summary>
    public void SelectThumbnail(int index)
    {
        if (index == -1)
        {
            if (Host?.Entity != null) Host.Invoke(Host.Entity, "selectThumbnail", -1);
            return;
        }
        if (Manager.GetFile(index) == null) return;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "selectThumbnail", index);
        PreviewFile(index);
    }

    /// <summary>FUN_141b365e0 (@0x141b365e0, uiugcbannerdialog.cpp:745-751).</summary>
    void SetDateText()
    {
        if (Host?.Entity == null) return;
        string text = selectedDate.FormatDateText(id =>
        {
            string s = Manager.GameTables.Common(id);
            return string.IsNullOrEmpty(s) ? MessageBoxData.Common(id) : s;
        }, Manager.WeekdayName);
        Host.Invoke(Host.Entity, "setDate", text);
    }

    /// <summary>FUN_141b366b0 (@0x141b366b0, uiugcbannerdialog.cpp:754-763).</summary>
    void UpdateTotalPrice()
    {
        if (IsClosed) return;
        if (Manager.GameTables.FieldBanners.GetBanner(BannerId) == null) return;
        SetPriceText(TotalPrice());
    }

    /// <summary>SetPriceText (@0x141b36750, uiugcbannerdialog.cpp:766-774): sets m_labelMeso.htmlText.</summary>
    void SetPriceText(long price)
    {
        if (Host?.Entity == null) return;
        if (Host.Get(Host.Entity, "m_labelMeso") is AsObject label)
            Host.Set(label, "htmlText", Manager.FormatPrice(PayType(), price));
    }

    /// <summary>FUN_141b368b0 (@0x141b368b0, uiugcbannerdialog.cpp:777-790): sum of hourly prices for picked hours.</summary>
    public long TotalPrice()
    {
        var banner = Manager.GameTables.FieldBanners.GetBanner(BannerId);
        if (banner == null) return 0;
        long total = 0;
        foreach (int h in pickedHours) total += banner.GetHourly(h);
        return total;
    }

    /// <summary>MarkReserveListDirty (@0x141b369d0, uiugcbannerdialog.cpp:793-800).</summary>
    void MarkReserveListDirty()
    {
        if (!IsClosed && Host?.Entity != null) Host.Invoke(Host.Entity, "dirtyReserveList");
    }

    /// <summary>FUN_141b36a60 (@0x141b36a60, uiugcbannerdialog.cpp:803-808): FUN_14036d710(99) (featuremanager.cpp:878-891) =
    /// feature 0x43 (RedMerat) and feature 99 (RedMeratUGCBanner) -> 10, else 3.</summary>
    public int PayType() => Manager.FeatureEnabled(Feature.RedMerat) && Manager.FeatureEnabled(99) ? 10 : 3;

    /// <summary>atoi(s.Mid(start, count)): leading white space, a sign, then the digits; 0 when there are none.</summary>
    static int Atoi(string s, int start, int count)
    {
        if (start >= s.Length) return 0;
        int end = Math.Min(s.Length, start + count), i = start, sign = 1, n = 0;
        while (i < end && char.IsWhiteSpace(s[i])) i++;
        if (i < end && (s[i] == '-' || s[i] == '+')) { if (s[i] == '-') sign = -1; i++; }
        while (i < end && s[i] >= '0' && s[i] <= '9') n = n * 10 + (s[i++] - '0');
        return sign * n;
    }
}
