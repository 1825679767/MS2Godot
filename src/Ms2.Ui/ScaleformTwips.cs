using Ms2.Avm2;

namespace Ms2.Ui;

/// <summary>
/// Scaleform answers a display object's width and height in whole twips: DisplayObjectBase::GetHeight (@0x1425f1f60,
/// sfr_gfx_06.cpp:466-470; GetWidth :634-638 alike) floors the transformed bounds' size in twips before it turns them
/// into pixels, and the AS3 getters (DisplayObject::heightGet @0x14244e520 / widthGet @0x142454a00, sfr_as3_07.cpp:891,
/// :957) hand that value over. Our runtime gives the exact size, so a size made by a scaled symbol can come out a
/// fraction of a twip larger than the client's. CLIK's TileList takes its cell size from its first renderer's size when
/// the movie leaves rowHeight / columnWidth at 0 (TileList.calculateRendererTotal) and fits floor(availableHeight /
/// rowHeight) rows: the furnishing palette's cell is a 60 px frame scaled 1.567 (94.02 px exact, 94 px in whole twips)
/// in a 188 px list, two rows in the client and one here. <see cref="FloorAutoCellSize"/> sets such a list's measured
/// cell size to the client's value.
/// </summary>
public static class ScaleformTwips
{
    /// <summary>A size in pixels as Scaleform answers it: floored to a whole twip (1/20 px). The small allowance keeps an
    /// exact whole-twip size from dropping a twip through double rounding.</summary>
    public static double Floor(double px) => Math.Floor(px * 20 + 1e-6) / 20;

    /// <summary>Draws <paramref name="list"/> (a CLIK TileList whose movie leaves rowHeight and columnWidth to the first
    /// renderer) and sets its measured cell size to whole twips, so its row and column counts are the client's.</summary>
    public static void FloorAutoCellSize(UiHost host, object list)
    {
        if (host == null || Rt.IsNullish(list)) return;
        host.Invoke(list, "validateNow");
        bool changed = false;
        foreach (var member in new[] { "rowHeight", "columnWidth" })
        {
            double v = Rt.ToNumber(host.Get(list, member));
            if (double.IsNaN(v) || v <= 0) continue;
            double f = Floor(v);
            if (f == v) continue;
            host.Set(list, member, f);
            changed = true;
        }
        if (changed) host.Invoke(list, "validateNow");
    }
}
