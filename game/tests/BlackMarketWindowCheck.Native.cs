using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Tests;

public partial class BlackMarketWindowDriver
{
    BlackMarketWindow Window => Market?.Native as BlackMarketWindow;

    /// <summary>Where the drawn window has the part a step names by its path in the original one, so that one file of steps plays on both.</summary>
    (double X, double Y, double Width, double Height)? PlaceOf(string[] path)
    {
        var w = Window;
        (double, double, double, double) Wide((double X, double Y, double Width) b) => (b.X, b.Y, b.Width, BlackMarketWindow.BoxHeight);
        int row = path.FirstOrDefault(p => p.StartsWith("row:", StringComparison.Ordinal)) is { } r ? int.Parse(r[4..]) : -1;
        string last = path[^1];
        if (row >= 0)
        {
            var (x, y, wide, high) = last switch
            {
                "m_slot" => (BlackMarketWindow.SlotAt, BlackMarketWindow.SlotAt, BlackMarketWindow.SlotSize, BlackMarketWindow.SlotSize),
                "m_name" => (72, 6, 222, 42),
                "m_level" => (295.5, 28, 105, 24),
                "m_buy" or "m_cancelSell" or "m_actionButton" => (BlackMarketWindow.ButtonX, BlackMarketWindow.ButtonY, BlackMarketWindow.ButtonWidth, BlackMarketWindow.ButtonHeight),
                _ => (0.0, 0.0, BlackMarketWindow.RowWidth, BlackMarketWindow.RowHeight),
            };
            return (BlackMarketWindow.ListX + x, BlackMarketWindow.ListY + row * BlackMarketWindow.RowStep + y, wide, high);
        }
        return last switch
        {
            "m_close" => w.Box(MarketSpot.Close),
            "tab:0" => w.Box(MarketSpot.TabSearch), "tab:1" => w.Box(MarketSpot.TabSell),
            "m_radioItem" => w.Box(MarketSpot.Items), "m_radioMeso" => w.Box(MarketSpot.Mesos),
            "m_detailOptionButton" => w.Box(MarketSpot.Details), "m_optionReset" => w.Box(MarketSpot.Reset),
            "m_mesoMarketDetailButton" => w.Box(MarketSpot.Help),
            "m_search" => w.Box(MarketSpot.Search), "m_register" => w.Box(MarketSpot.Register), "m_searchButton" => w.Box(MarketSpot.MesoSearch),
            "m_sortLevel" => w.Box(MarketSpot.SortLevel), "m_sortPrice" => w.Box(MarketSpot.SortPrice),
            "m_prevPage" => w.Box(MarketSpot.PageBack), "m_nextPage" => w.Box(MarketSpot.PageOn), "m_myMeratTooltip" => w.Box(MarketSpot.MeratInfo),
            "m_slot" => (BlackMarketWindow.SaleSlotX, BlackMarketWindow.SaleSlotY, BlackMarketWindow.SlotSize, BlackMarketWindow.SlotSize),
            "m_registerControl" => (BlackMarketWindow.SaleX, BlackMarketWindow.SaleY, 40, 20),
            "m_category" => Wide(BlackMarketWindow.BoxOf(MarketList.Kind)), "m_lowCategory" => Wide(BlackMarketWindow.BoxOf(MarketList.LowKind)),
            "m_job" => Wide(BlackMarketWindow.BoxOf(MarketList.Job)), "m_grade" => Wide(BlackMarketWindow.BoxOf(MarketList.Rank)),
            "m_option0" => Wide(BlackMarketWindow.BoxOf(MarketList.Option0)), "m_option1" => Wide(BlackMarketWindow.BoxOf(MarketList.Option1)),
            "m_option2" => Wide(BlackMarketWindow.BoxOf(MarketList.Option2)),
            "m_searchBegin" => Wide(BlackMarketWindow.BoxOf(MarketList.MesoFrom)), "m_searchEnd" => Wide(BlackMarketWindow.BoxOf(MarketList.MesoTo)),
            "m_mesoDropdown" => Wide(BlackMarketWindow.BoxOf(MarketList.MesoSale)),
            "m_name" => Wide(BlackMarketWindow.BoxOf(MarketField.Name)),
            "m_minLevel" => Wide(BlackMarketWindow.BoxOf(MarketField.MinLevel)), "m_maxLevel" => Wide(BlackMarketWindow.BoxOf(MarketField.MaxLevel)),
            "m_minOption0" => Wide(BlackMarketWindow.BoxOf(MarketField.Least0)), "m_minOption1" => Wide(BlackMarketWindow.BoxOf(MarketField.Least1)),
            "m_minOption2" => Wide(BlackMarketWindow.BoxOf(MarketField.Least2)),
            "m_enchantMinLevel" => Wide(BlackMarketWindow.BoxOf(MarketField.EnchantMin)), "m_enchantMaxLevel" => Wide(BlackMarketWindow.BoxOf(MarketField.EnchantMax)),
            "m_inputPrice" => Wide(BlackMarketWindow.BoxOf(MarketField.Price)), "m_inputCount" => Wide(BlackMarketWindow.BoxOf(MarketField.Amount)),
            "m_buyMerat" => Wide(BlackMarketWindow.BoxOf(MarketField.MesoPrice)),
            _ => null,
        };
    }

    /// <summary>What the drawn window shows, a line for each thing.</summary>
    string ShownNative()
    {
        var w = Window;
        var to = new StringBuilder();
        to.AppendLine($"page {w.Page} number {w.PageNumber} back {w.CanGoBack} on {w.CanGoOn} notice {w.Notice} waiting {w.Waiting} focus {w.Focused} list {w.OpenList} marked {w.Marked}");
        for (var f = MarketField.Name; f < MarketField.None; f++) if (w.Shown(f)) to.AppendLine($"field {f} \"{w.Text(f)}\"{(w.Editable(f) ? "" : " off")}");
        for (var l = MarketList.Kind; l <= MarketList.MesoSale; l++) if (w.Shown(l)) to.AppendLine($"box {l} \"{w.Caption(l)}\"{(w.ListEnabled(l) ? "" : " off")}");
        for (int i = 0; i < w.RowCount; i++)
            to.AppendLine(w.MesosAt(i) is { } m ? $"row {i} {m.Id} \"{m.Mesos}\" \"{m.Words}\" \"{m.Price}\" \"{m.PerUnit}\" \"{w.NoteOf(i)}\" [{w.ButtonOf(i)}]{(w.RowEnabled(i) ? "" : " off")}"
                : w.GoodsAt(i) is { } g ? $"row {i} {g.Id} \"{g.Name}\" {g.Level} \"{g.Price}\" \"{g.UnitPrice}\" \"{w.NoteOf(i)}\" [{w.ButtonOf(i)}]{(w.RowEnabled(i) ? "" : " off")}" : $"row {i} empty");
        if (w.Page == 1) to.AppendLine($"sale {w.Sale?.Uid} \"{w.Sale?.Name}\" of {w.Sale?.Count} like \"{w.ReferencePrice}\" total {w.Total} register {w.RegisterEnabled}");
        for (var t = MarketText.OwnCount; t < MarketText.Count; t++) if (w.Told(t) is { Length: > 0 } text) to.AppendLine($"text {t} \"{text}\"");
        return to.ToString();
    }

    string Shot() => Window != null ? ShownNative() : Shown();
}
