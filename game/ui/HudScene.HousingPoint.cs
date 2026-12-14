using System;
using System.Collections.Generic;
using Ms2.Net;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The housing point window (UIUGCHousingPointDialog, 0x4f28): the game scene's open list takes it in the own house when the plot
/// is in neither mode 3 nor mode 2 (uiservice.cpp:759-765; the resize window 0x4f7e takes mode 3). It follows the server's 0x27
/// (<see cref="Net.LiveSession.HousingGradeChanged"/>, RefreshInfo), the resize answers (vfunc_84) and the cube adds and removes
/// (the item event flush, vfunc_34).
/// <para>The place counts stand for FUN_1410d27c0 over the field's placed cubes against the field's UGC map group 1: the cube map
/// service's per-group cell sets (fd8) are not ported, so the count is of every placed cube rather than of the group's columns.</para>
/// </summary>
public partial class HudScene
{
    HousingPointDialogController housingPoint;
    MovieDialog housingPointMovie;
    Dictionary<int, int> housingCategoryCounts;      // f3c8, rebuilt after a cube change
    bool HousingPointOpen => housingPointMovie != null && housingPoint?.IsClosed == false;

    /// <summary>The 0x27 and resize hooks; returns the undo.</summary>
    Action BindHousingPoint(Net.LiveSession live)
    {
        // scenestategame.cpp:10560-10590: the mastery dialog's sub-tabs and marks (FUN_140eb4be0), then the housing point info
        Action onGrade = () =>
        {
            mastery?.UpdateSubTabsAndRewards();
            if (HousingPointOpen) housingPoint.RefreshInfo();
        };
        Action onResize = () => { if (HousingPointOpen) housingPoint.Refresh(); };
        live.HousingGradeChanged += onGrade;
        live.HomeResized += onResize;
        return () =>
        {
            live.HousingGradeChanged -= onGrade;
            live.HomeResized -= onResize;
        };
    }

    /// <summary>uiservice.cpp:759-765: in the own house (FUN_1418fd280) the open list takes 0x4f28 unless the plot is in mode 3 or
    /// bTab2 holds (FUN_1410c3600(2), :728: plot mode 2); <see cref="HousingPointDialogController.OpensOnEntry"/>.</summary>
    void OpenHousingPointOnEntry()
    {
        var live = Net.LiveSession.Instance;
        if (live == null || HousingPointOpen || !hudModel.HasLocalPlayer) return;
        if (live.CubeMap is not { } map || !HousingPointDialogController.OpensOnEntry(map.PlotMode) || map.Owner == 0 || map.Owner != live.OwnAccountId) return;
        if (GuideRefusesOpen("UGCHousingPointDialog")) return;
        if (housingPointMovie != null)
        {
            housingPointMovie.Host.Unload();
            housingPointMovie.QueueFree();
            housingPointMovie = null;
        }
        var tables = hudModel.Tables;
        housingCategoryCounts = null;
        var c = housingPoint = new HousingPointDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            Area = () => live.CubeMap?.Area ?? 0,
            Height = () => live.CubeMap?.Height ?? 0,
            Table = HousingExtend,
            FeatureEnabled = hudModel.IsFeatureEnabled,
            GradeCleared = (id, grade) => live.Achieves.IsGradeCleared(id, grade),
            TaggedTitle = (id, grade, format) => AchieveTextsFor(live.Achieves).TaggedTitle(id, grade, format),
            Notice = SystemNoticeText,
            Send = live.SendTalk,
            Grade = () => live.Housing.Grade,
            Exp = () => live.Housing.Exp,
            TakenToday = () => MsTime.IsNotRecentDayChange(live.Housing.DayChangeTime, live.ServerTime) == 0,
            PlotModeOne = () => live.CubeMap?.PlotMode == 1,
            Mastery = MasteryInterior,
            Interiors = () => tables.CubeInteriors,
            CategoryCount = cat => HousingCategoryCounts(tables).TryGetValue(cat, out int n) ? n : 0,
            PlaceCount = mode => HousingPlaceCount(live, tables, mode),
            OwnsHouse = () => live.CubeMap is { Owner: not 0 } m && m.Owner == live.OwnAccountId,
            InCubeMode = () => live.CubeCraft.InCubeMode,
            CategoryName = tables.UgcCubeCategoryName,
            MasteryOpen = () => MasteryOpen,
            OpenMastery = (tab, type) =>
            {
                if (mastery == null) Mastery();
                mastery.SetMainTab(tab);   // SetMainTab(2, 8): the housing type is the tab's first sub tab
                OpenMastery();
            },
            CloseMastery = () => { if (MasteryOpen) mastery.Close(); },
            // AddTrigger(0x1b HousePointReward, 1 / 2, 0) (uiugchousingpointdialog.cpp:276, :361)
            GuideTrigger = (type, arg) => Ms2.Ui.Guide.GuideManager.Current?.AddTrigger((Ms2.Ui.Guide.GuideTrigger)type, arg, 0),
        };
        Action<CubeChange> onCubes = _ => { housingCategoryCounts = null; if (HousingPointOpen) housingPoint.OnCubesChanged(); };
        var cells = player?.Cubes?.Cells;
        if (cells != null) cells.Changed += onCubes;
        var m = housingPointMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            if (cells != null) cells.Changed -= onCubes;
            m.Host.Unload();
            m.QueueFree();
            if (housingPointMovie == m) housingPointMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>f3c8: the placed cubes per housing category (FUN_1410d4cb0 counts each add and remove by the cube's housing
    /// categoryIndex).</summary>
    Dictionary<int, int> HousingCategoryCounts(GameTables tables)
    {
        if (housingCategoryCounts != null) return housingCategoryCounts;
        var counts = new Dictionary<int, int>();
        if (player?.Cubes?.Cells is { } cells && tables.Housing is { } housing)
            foreach (int key in cells.PlacedKeys)
                if (cells.TryCubeItemAtKey(key, out var item) && housing.Get(item.ItemId) is { } row)
                    counts[row.CategoryIndex] = (counts.TryGetValue(row.CategoryIndex, out int n) ? n : 0) + 1;
        return housingCategoryCounts = counts;
    }

    /// <summary>FUN_1410d27c0(account, mode) as far as it is ported: the field's UGC map group 1 gives the limit, the placed cubes
    /// whose install object passes <see cref="HousingPointDialogController.PlaceKind"/> the count; 0 / 0 without the map.</summary>
    (int, int) HousingPlaceCount(Net.LiveSession live, GameTables tables, int mode)
    {
        if (live.FieldId is not int field || live.UgcMaps()?.GroupOf(field, 1) is not { } group) return (0, 0);
        int count = 0;
        if (player?.Cubes?.Cells is { } cells)
            foreach (int key in cells.PlacedKeys)
                if (cells.TryCubeItemAtKey(key, out var item) && tables.Items.Get(item.ItemId) is { } data
                    && HousingPointDialogController.PlaceKind(mode, data, tables.ObjectDataOf(data.InstallObjCode)?.Cube))
                    count++;
        return (count, HousingPointDialogController.PlaceLimit(mode, group));
    }

    Ms2.Formats.World.MasteryInteriorTable masteryInterior;
    bool masteryInteriorTried;

    /// <summary>GetMasteryInteriorTable's grade and point rows, read once; null when the tables do not open.</summary>
    Ms2.Formats.World.MasteryInteriorTable MasteryInterior()
    {
        if (masteryInteriorTried) return masteryInterior;
        masteryInteriorTried = true;
        try { masteryInterior = new Ms2.Formats.World.MasteryInteriorTable(assets.Packs); }
        catch (Exception e) { Godot.GD.PushWarning("housing point tables: " + e.Message); }
        return masteryInterior;
    }
}
