using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIHouseMark (uihousemark.cpp, UI 0x4e88, "HouseMark"): the sale sign marks over the field's plots. A UIHeadUpDisplay on
/// layer 7 (the ctor @0x14198c750: m_2c = 7) loaded with the game scene (uiservice.cpp:897) whose root (HouseMarkFactory)
/// makes one "House_Mark" clip per mark (createEntity, no arguments). The cube map service adds one mark per sale post
/// entity of the field (FUN_1410cf160 → FUN_1410bbf20, cubemapinformationservice_3.cpp:3189-3211, 4026-4032): the post's
/// CubeSalableGroup and its position.
/// <para>
/// Each mark (UIHouseMarkEntity) shows its plot's icon (sale, waiting, myhouse, open, closed), the waiting gauge of a plot
/// whose sale is pending, and on roll over a popup with the plot's address, owner and price. Its click opens the plot
/// purchase window (0x4e76) for the plot (FUN_14198c410, FUN_14198c5a0).
/// </para>
/// <para>
/// The movie's own ExternalInterface calls (showPopupDetail, hidePopupDetail, popupContract) are not taken: the client binds
/// the m_btn button's click, roll over and roll out (AttachMovieClip @0x14198ae60) and answers nothing else.
/// </para>
/// </summary>
public sealed class HouseMarkController : UiController
{
    public override string Movie => "uihousemark";
    protected override string EntityMethod => "createEntity";
    protected override bool IsDialog => false;              // a UIHeadUpDisplay
    public override int LoadLayer => CommonDepth.ChatBalloon;   // m_2c = 7
    public override IReadOnlyList<string> ReadAheadClasses => [MarkClass];   // the first mark shows as the pc comes near a plot
    /// <summary>The class of each mark's clip, the one createEntity attaches.</summary>
    public const string MarkClass = "House_Mark";

    /// <summary>HouseMarkShowDistance (constants +0x1240, int 2000, constantsblocks.cpp:783).</summary>
    public float ShowDistance = 2000;
    /// <summary>HouseMarkShowClippingUp (+0x1298, 1500, constantsblocks.cpp:785).</summary>
    public float ClippingUp = 1500;
    /// <summary>HouseMarkShowClippingDown (+0x12f0, 200, constantsblocks.cpp:786).</summary>
    public float ClippingDown = 200;
    /// <summary>UgcHomeSaleWaitingTime (+0x4180, 0, constantsblocks.cpp:920).</summary>
    public Func<int> SaleWaitingTime = () => 0;
    /// <summary>AddressPopupDuration (+0x4390, 3000, constantsblocks.cpp:926).</summary>
    public int PopupDuration = 3000;
    /// <summary>HouseMarkPopupDistance (+0x1348, int 200, constantsblocks.cpp:786; 160 in the data): the plot popup's
    /// open and close range (<see cref="UpdateNearest"/>).</summary>
    public float PopupDistance = 200;

    /// <summary>GetTickCountMs2.</summary>
    public Func<long> TickMs = () => Environment.TickCount64;
    /// <summary>GetServerTime (seconds).</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>The local player's position; null without one.</summary>
    public Func<Vec3?> PcPosition = () => null;
    /// <summary>CameraMgr FUN_140af0700 times the movie scale: the field point on the stage, null when it does not project.</summary>
    public Func<Vec3, (float X, float Y)?> Project = _ => null;
    /// <summary>PC::IsInCubeMode of the local player.</summary>
    public Func<bool> InCubeMode = () => false;
    /// <summary>WorldService FUN_141bd3cd0 / FUN_141bd3d50: the marks are hidden while either is set (the minimap edit flags,
    /// false in play).</summary>
    public Func<bool> WorldHides = () => false;
    /// <summary>GetRegion (the data's region, KR 0, JP 1, NA 2, CN 3).</summary>
    public Func<int> Region = () => 0;
    /// <summary>FUN_1410c8670 for the mark's group: the icon state and the group's sellType.</summary>
    public Func<int, (int State, int SellType)> IconState = _ => (0, 0);
    /// <summary>The global version's apartment marks (<see cref="SetApart"/>): whether the group is contracted for merets
    /// (its contract price item, FUN_1408ad2f0); null without the group's row. Unset = the KMS version, which has no such call.</summary>
    public Func<int, bool?> SoldForMerets;
    /// <summary>FUN_1410c8470 for the mark's group: the plot's sale state and its start time when the state is 4 or 1.</summary>
    public Func<int, (int State, long Value)?> SaleState = _ => null;
    /// <summary>UpdateAddress's arguments for the group (state, map, owner, price, item, address); null when the group row is
    /// missing (FUN_1408a0d30 fails).</summary>
    public Func<int, AddressArgs?> Address = _ => null;
    /// <summary>Whether the plot purchase window (0x4e76) is open.</summary>
    public Func<bool> ContractOpen = () => false;
    /// <summary>FUN_14198c5a0: the plot purchase window toggled for the group (SetGroupAndMapId first when it opens).</summary>
    public Action<int> ToggleContract = _ => { };
    /// <summary>The terms box (type 0x1e) of the JP data; its OK runs the action (OnTermsResult result 0).</summary>
    public Action<string, string, Action> TermsBox = (_, _, _) => { };
    /// <summary>PlaySystemSound.</summary>
    public Action<string> PlaySound = _ => { };

    /// <summary>setAddress's arguments (UpdateAddress @0x14198b970): the third is always "".</summary>
    public readonly record struct AddressArgs(int State, string Map, string Owner, string Price, string Item, string Address);

    /// <summary>One UIHouseMarkEntity (the ctor @0x14198aca0).</summary>
    public sealed class Mark
    {
        public int Group;                 // m_nId
        public Vec3 Position;             // m_pos
        public bool NoSalable;            // m_b28 (the info's m_b30: the post's hideEmoticon is 0); read by SetApart (GMS2)
        public object Clip;               // m_clip
        public object Button;             // m_btn
        public bool Popup;                // m_bPopup
        public long PopupTick;            // m_nPopupTick
        public bool Reset;                // m_bReset
        public bool Visible;              // m_bVisible
        public int WaitingProgress;       // m_nWaitingProgress
        public int IconType;              // m_nIconType
        public int SellType;              // m_n44
        public long NextCheck = long.MinValue;   // m_timer (Check(500))
        public float X, Y;
        public string LastIcon;           // the setIconType names sent, for the tests and shots
        public AddressArgs? LastAddress;
        public int Clicks;
    }

    readonly SortedDictionary<int, Mark> marks = new();       // m_entities (std::map by id)
    readonly LinkedList<Mark> pending = new();                // m_pending
    Mark held;                                                // CubeMapInformationService f158 (its post's mark)

    /// <summary>The mark whose popup the pc's place opened (<see cref="UpdateNearest"/>), null without one.</summary>
    public Mark Held => held;

    public IReadOnlyDictionary<int, Mark> Marks => marks;
    public int PendingCount => pending.Count;

    /// <summary>UIHouseMark::FindEntity (@0x14198ce50, uihousemark.cpp:682): the mark's world position for a guide arrow
    /// (UIGuideEventArrowDialog::GetHouseMarkPosition, uiguideeventarrow.cpp:819-834), null when absent.</summary>
    public Vec3? FindPosition(int group) => marks.TryGetValue(group, out var m) ? m.Position : null;

    /// <summary>OnLoadComplete (@0x14198cac0): vfunc_8(1), the movie shown.</summary>
    public override void OnLoadComplete() => Host.SetVisible(Host.Entity, true);

    /// <summary>The root stays where the movie put it.</summary>
    public override void Layout(double stageW, double stageH) => Host.SetVisible(Host.Entity, true);

    /// <summary>AddHouseMark (@0x14198cb00): a new mark, pending while the movie is not loaded, else made now.</summary>
    public void Add(int group, Vec3 position, bool noSalable)
    {
        var m = new Mark { Group = group, Position = position, NoSalable = noSalable };
        if (Host?.Entity == null) { pending.AddLast(m); return; }
        Create(m);
    }

    /// <summary>vfunc_3 (@0x14198c8b0) and FUN_14198cf50: every mark dropped.</summary>
    public void Clear()
    {
        foreach (var m in marks.Values) if (m.Clip != null) Host?.SetVisible(m.Clip, false);
        marks.Clear();
        pending.Clear();
        held = null;            // FUN_1410b76d0 at the next field: f158 0, f160 false
    }

    /// <summary>
    /// CreateEntity (@0x14198cc20): the root's createEntity() gives the clip (AttachMovieClip), and the mark goes to the map by
    /// its group (std::map insert: a second mark of the same group is dropped).
    /// </summary>
    void Create(Mark m)
    {
        if (Host?.Entity == null) return;
        var clip = Host.Invoke(Host.Entity, "createEntity");
        if (!Ms2.Avm2.Rt.IsNullish(clip)) Attach(m, clip);
        marks.TryAdd(m.Group, m);
    }

    /// <summary>
    /// AttachMovieClip (@0x14198ae60): the clip hidden; its m_btn's click (FUN_14198c670 → <see cref="Click"/>), roll over
    /// (OnRollOver → <see cref="OpenPopup"/>) and roll out (OnRollOut → <see cref="ClosePopup"/>) bound.
    /// </summary>
    void Attach(Mark m, object clip)
    {
        m.Clip = clip;
        SetVisible(m, false);
        var btn = Host.Get(clip, "m_btn");
        if (Ms2.Avm2.Rt.IsNullish(btn)) return;
        m.Button = btn;
        Func<object[], object> click = _ => { Host.RT.Guard("house mark click", () => Click(m)); return null; };
        Func<object[], object> over = _ => { Host.RT.Guard("house mark roll over", () => OpenPopup(m)); return null; };
        Func<object[], object> outF = _ => { Host.RT.Guard("house mark roll out", () => ClosePopup(m)); return null; };
        Host.Invoke(btn, "addEventListener", "buttonClick", click, false, 0, false);   // ASButton::AddClickHandler
        Host.Invoke(btn, "addEventListener", "rollOver", over, false, 0, false);       // asinteractiveobject.cpp:43
        Host.Invoke(btn, "addEventListener", "rollOut", outF, false, 0, false);        // asinteractiveobject.cpp:49
    }

    /// <summary>
    /// vfunc_15 (@0x14198c900): every mark's Update, then one pending mark made per frame.
    /// </summary>
    public void Tick()
    {
        if (Host?.Entity == null) return;
        UpdateNearest();
        foreach (var m in marks.Values) Update(m);
        if (pending.First is { } node)
        {
            pending.RemoveFirst();
            Create(node.Value);
        }
    }

    /// <summary>
    /// CubeMapInformationService::FUN_1410c93c0 (cubemapinformationservice_3.cpp:3366-3402, run by its OnTick each frame):
    /// the plot popup of the post the pc stands near. Without a held post, the nearest sale post of the field within
    /// <see cref="PopupDistance"/> (FUN_1410bb610 with mask 5, 3291-3322: owned and unowned groups alike, the 3D distance,
    /// sorted nearest first) opens its mark's popup (OpenPopup) and is held. A held post closes its mark's popup once the pc
    /// is <see cref="PopupDistance"/> or more away in the plane (GetPlanarDistance) and is let go; while one is held no other
    /// post opens. The client adds each mark as its post loads with the movie already up (uiservice.cpp:897); here the movie
    /// loads with the first mark and makes one pending mark per frame, so the check waits until none is pending.
    /// </summary>
    void UpdateNearest()
    {
        if (PcPosition() is not { } pc) return;
        if (held == null)
        {
            if (pending.Count != 0) return;
            Mark nearest = null;
            float best = 0;
            foreach (var m in marks.Values)
            {
                float d = Distance(pc, m.Position);
                if (d < PopupDistance && (nearest == null || d < best)) { nearest = m; best = d; }
            }
            if (nearest == null) return;
            OpenPopup(nearest);
            held = nearest;
        }
        else if (PlanarDistance(held.Position, pc) >= PopupDistance)
        {
            ClosePopup(held);
            held = null;
        }
    }

    /// <summary>GetDistance (actionkeyobject.cpp @0x140966f00).</summary>
    public static float Distance(Vec3 a, Vec3 b)
    {
        float dx = (float)(a.X - b.X), dy = (float)(a.Y - b.Y), dz = (float)(a.Z - b.Z);
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    /// <summary>GetPlanarDistance (actionkeyobject.cpp @0x140966ea0): the distance in the xy plane.</summary>
    public static float PlanarDistance(Vec3 a, Vec3 b)
    {
        float dx = (float)(a.X - b.X), dy = (float)(a.Y - b.Y);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Update (@0x14198b100): a reset mark is shown again; between the 500 ms checks a shown mark only follows the screen;
    /// at a check it hides while the world says so, closes a cube mode popup open past AddressPopupDuration, then places
    /// itself and reads the plot's sale state.
    /// </summary>
    void Update(Mark m)
    {
        if (m.Clip == null) return;
        if (m.Reset) { ShowAfterReset(m); return; }
        long now = TickMs();
        if (now < m.NextCheck)
        {
            if (m.Visible) UpdateScreenPosition(m);
            return;
        }
        m.NextCheck = now + 500;
        if (WorldHides()) { SetVisible(m, false); return; }
        if (PcPosition() != null && m.Popup && InCubeMode() && (uint)(m.PopupTick + PopupDuration) < (ulong)now) ClosePopup(m);
        UpdateScreenPosition(m);
        UpdateSaleState(m);
    }

    /// <summary>
    /// UpdateScreenPosition's test (@0x14198b340): a mark above the pc hides past ClippingUp of height, one below past
    /// ClippingDown; then past ShowDistance (the int constant as a float).
    /// </summary>
    public static bool Shown(Vec3 pc, Vec3 mark, float up, float down, float distance)
    {
        float pz = (float)pc.Z, mz = (float)mark.Z;
        float h = MathF.Abs(pz - mz);
        if (mz > pz ? h > up : h > down) return false;
        float dx = (float)(mark.X - pc.X), dy = (float)(mark.Y - pc.Y), dz = mz - pz;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz) <= distance;
    }

    /// <summary>UpdateScreenPosition (@0x14198b340): shown and placed (SetPositionFloat) where the camera projects it, else hidden.</summary>
    void UpdateScreenPosition(Mark m)
    {
        if (PcPosition() is not { } pc) return;
        if (Shown(pc, m.Position, ClippingUp, ClippingDown, ShowDistance) && Project(m.Position) is { } p)
        {
            SetVisible(m, true);
            if (m.X == p.X && m.Y == p.Y) return;
            m.X = p.X; m.Y = p.Y;
            Host.Set(m.Clip, "x", (double)p.X);
            Host.Set(m.Clip, "y", (double)p.Y);
        }
        else SetVisible(m, false);
    }

    /// <summary>
    /// UpdateSaleState's gauge (@0x14198b5b0): 100 without a waiting time, else the remaining share in [1, 100]
    /// (int arithmetic over the 32-bit remaining seconds).
    /// </summary>
    public static int WaitingProgress(long start, int waitTime, long now)
    {
        if (waitTime <= 0) return 100;
        int remain = unchecked((int)(start + waitTime - now));
        return Math.Min(Math.Max(remain * 100 / waitTime, 1), 100);
    }

    /// <summary>
    /// UpdateSaleState (@0x14198b5b0): the icon follows FUN_1410c8670's state; a changed sellType resets the gauge (unless
    /// the state is 1); a waiting plot (state 1, sale state 4) shows its gauge.
    /// </summary>
    void UpdateSaleState(Mark m)
    {
        var (state, sub) = IconState(m.Group);
        if (m.IconType != state)
        {
            m.IconType = state;
            SetIconType(m, state);
        }
        if (m.SellType != sub)
        {
            m.SellType = sub;
            SetApart(m, sub == 2);
            if (state != 1) SetWaitingProgress(m, 0);
        }
        if (state == 1 && SaleState(m.Group) is { State: 4 } s)
        {
            int n = WaitingProgress(s.Value, SaleWaitingTime(), ServerTime());
            if (n != m.WaitingProgress) SetWaitingProgress(m, n);
        }
    }

    /// <summary>
    /// FUN_1410c8670 (@0x1410c8670, cubemapinformationservice_3.cpp:2453-2491): with an owner of the group (block 1 when the
    /// sellType is 1), 2 for the own account and 3 for anyone else (the buddy test gives 3 on both arms); without one, 2 when
    /// the own home's map and group are this field and group, and 1 when the plot's sale state is 4 (absent: 2).
    /// </summary>
    public static int IconStateOf(bool hasOwner, bool ownOwner, bool ownHomeHere, int? saleState)
    {
        if (hasOwner) return ownOwner ? 2 : 3;
        int result = ownHomeHere ? 2 : 0;
        if ((saleState ?? 2) == 4) result = 1;
        return result;
    }

    /// <summary>
    /// UpdateAddress's state (@0x14198b970): 0 without an owner; 1 for the own account; 2 when a buddy's home is this map and
    /// group (CBuddyManager FUN_140ae52d0); else 3.
    /// </summary>
    public static int AddressStateOf(bool hasOwner, bool ownOwner, bool buddyHome) =>
        !hasOwner ? 0 : ownOwner ? 1 : buddyHome ? 2 : 3;

    /// <summary>
    /// FUN_1410c7ce0 (@0x1410c7ce0, cubemapinformationservice_3.cpp:2435-2452): "" with an owner; else common 0x7e7, 0x7e8
    /// when the sale state is 4, and 0x7e9 when the group is not salable and unowned (IsGroupSalableAndUnowned: the group
    /// row exists and block 0 has no owner). The global client counts an apartment house's free rooms there, and ends with 0x7ea
    /// when the own room is in this apartment house (<paramref name="ownApartment"/>, false on Korean data).
    /// </summary>
    public static string AddressText(bool hasOwner, int? saleState, bool salableAndUnowned, Func<int, string> common, bool ownApartment = false)
    {
        if (hasOwner) return "";
        string s = common(0x7e7);
        if ((saleState ?? 2) == 4) s = common(0x7e8);
        if (!salableAndUnowned) s = common(0x7e9);
        if (ownApartment) s = common(0x7ea);
        return s;
    }

    /// <summary>OpenPopup (@0x14198b2f0): UpdateAddress, then the popup shown.</summary>
    public void OpenPopup(Mark m)
    {
        UpdateAddress(m);
        ShowPopup(m, true);
    }

    /// <summary>ClosePopup (@0x14198b320).</summary>
    public void ClosePopup(Mark m) => ShowPopup(m, false);

    /// <summary>Streamer mode switched: the owners on the marks again.</summary>
    public override void OnStreamerModeChanged()
    {
        foreach (var m in marks.Values) if (m.LastAddress != null) UpdateAddress(m);
    }

    /// <summary>UpdateAddress (@0x14198b970): setAddress(state, map, "", owner, price, item, address); nothing without the
    /// local player or the group row.</summary>
    void UpdateAddress(Mark m)
    {
        if (m.Clip == null || PcPosition() == null || Address(m.Group) is not { } a) return;
        m.LastAddress = a;
        Host.Invoke(m.Clip, "setAddress", (double)a.State, a.Map ?? "", "", ShownName(a.Owner), a.Price ?? "", a.Item ?? "", a.Address ?? "");
    }

    /// <summary>The system sound an opened popup plays (<see cref="ShowPopup"/>).</summary>
    public const string PopupSound = "System_HouseIcon";

    /// <summary>FUN_14198c140 (@0x14198c140): an opened popup keeps its time and plays System_HouseIcon; showPopup(b).</summary>
    void ShowPopup(Mark m, bool popup)
    {
        if (m.Clip == null) return;
        if (popup)
        {
            m.PopupTick = TickMs();
            PlaySound(PopupSound);
        }
        m.Popup = popup;
        Host.Invoke(m.Clip, "showPopup", popup);
    }

    /// <summary>SetIconType (@0x14198c210): the state's name (an unknown state sends "").</summary>
    public static string IconTypeName(int type) => type switch
    {
        0 => "sale", 1 => "waiting", 2 => "myhouse", 3 => "open", 4 => "closed", _ => "",
    };

    void SetIconType(Mark m, int type)
    {
        if (m.Clip == null) return;
        m.LastIcon = IconTypeName(type);
        Host.Invoke(m.Clip, "setIconType", m.LastIcon);
    }

    /// <summary>SetWaitingProgress (@0x14198c370).</summary>
    void SetWaitingProgress(Mark m, int n)
    {
        if (m.Clip == null) return;
        m.WaitingProgress = n;
        Host.Invoke(m.Clip, "setWaitingProgress", (double)n);
    }

    /// <summary>SetVisible (@0x14198c0d0).</summary>
    void SetVisible(Mark m, bool visible)
    {
        if (m.Clip == null) return;
        m.Visible = visible;
        Host.SetVisible(m.Clip, visible);
    }

    /// <summary>ShowAfterReset (@0x14198c610).</summary>
    void ShowAfterReset(Mark m)
    {
        SetVisible(m, true);
        m.Reset = false;
        SetIconType(m, m.IconType);
        SetApart(m, m.SellType == 2);
    }

    /// <summary>
    /// UIHouseMarkEntity::SetApart, the global version only (GMS2 @0x140d7b540, uihousemark.cpp:503): the mark's look by the
    /// movie's setApart: 0 a house plot (also for a post that hides its emoticon), 1 an apartment (sellType 2), 2 one sold for
    /// merets. Nothing without the group's row.
    /// </summary>
    void SetApart(Mark m, bool apart)
    {
        if (m.Clip == null || SoldForMerets?.Invoke(m.Group) is not { } merets) return;
        Host.Invoke(m.Clip, "setApart", !(m.NoSalable && apart) ? 0 : merets ? 2 : 1);
    }

    /// <summary>
    /// FUN_14198c410 (@0x14198c410): a sale icon on the JP data (GetRegion 1) with the purchase window closed asks the terms
    /// box ($s_msgbox_ugc_turms_content, type 0x1e, OnTermsResult); else FUN_14198c5a0 at once.
    /// </summary>
    public void Click(Mark m)
    {
        m.Clicks++;
        if (m.IconType == 0 && Region() == 1 && !ContractOpen())
        {
            TermsBox("$s_msgbox_ugc_turms_content", "$s_msgbox_ugc_turms_title", () => ToggleContract(m.Group));
            return;
        }
        ToggleContract(m.Group);
    }
}

/// <summary>
/// When the HUD adds the field's sale sign marks. The client adds a mark as each sale post entity loads
/// (CubeMapInformationService::FUN_1410cef70, the entity change handler, runs FUN_1410cf160 for every entity outside world
/// state 6, cubemapinformationservice_3.cpp:2366-2375 and 4027-4032), so the login's first field gets its marks the same
/// as a field moved into. The HUD reads the kept map once the field has loaded: once for the first field, then once
/// after each move.
/// </summary>
public sealed class HouseMarkEntry
{
    bool pending = true;     // the login's first field, then each move's

    /// <summary>A field move started: the new field's marks are added at its load.</summary>
    public void FieldMoved() => pending = true;

    /// <summary>True once per field, at the first call after it has loaded.</summary>
    public bool Due(bool fieldLoaded)
    {
        if (!pending || !fieldLoaded) return false;
        pending = false;
        return true;
    }
}
