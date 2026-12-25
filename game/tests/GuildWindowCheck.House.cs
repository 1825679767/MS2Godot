using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part house: the choice of the guild's house beside the original's window, picture against picture for a house of every level;
/// then with larger letters, a purchase with a refusal, the option with the window open, and a close and an open in one frame.</summary>
public partial class GuildWindowDriver
{
    /// <summary>How many pixels of the window may differ from the original's: the edges of letters, which are drawn a part of a pixel beside its.</summary>
    const double HouseLoose = 0.004;

    MovieDialog HouseMovie => Field<MovieDialog>("guildHouseUpgradeMovie");
    GuildHouseUpgradeDialogController HouseDialog => Field<GuildHouseUpgradeDialogController>("guildHouseUpgrade");
    GuildHouseCanvas HouseCanvas => HouseMovie is { } m && IsInstanceValid(m) ? m.View?.Native as GuildHouseCanvas : null;

    async Task CheckHouse()
    {
        bool was = Settings.OriginalInventory;
        var pictures = new Dictionary<int, Image>();
        foreach (var (size, original) in new[] { (100, false), (100, true), (150, false) })
        {
            (Settings.TextSize, Settings.OriginalInventory) = (size, original);
            await Open("master");
            await OpenHouse();
            Check(HouseCanvas == null == original, $"house {size}: the window that was asked for");
            for (int level = 1; level <= 5; level++)
            {
                HouseDialog.Pick(level, HouseDialog.Themes[level].Count);
                await Seconds(1.2);
                string name = $"house-{level}-{size}";
                var all = await Picture(name + (original ? "-original" : ""));
                if (!original) foreach (string part in CutTexts.Of(HouseCanvas)) Check(false, $"{name}: a text of {part} is cut");
                if (size == 100 && !original) { pictures[level] = all; continue; }
                if (original)
                {
                    using var ours = pictures[level];
                    double far = Differ(ours, all, 0), moved = Differ(ours, all, 1);
                    GD.Print($"guild window {name}: {far * 100:0.00} % of the pixels differ, {moved * 100:0.00} % when it stands a pixel beside");
                    Check(far < HouseLoose && moved > 2 * HouseLoose, $"{name}: the window looks as the original's");
                }
                all.Dispose();
            }
            await CloseHouse();
        }
        (Settings.TextSize, Settings.OriginalInventory) = (100, false);
        await Buys();
        await Replaced();
        Settings.OriginalInventory = was;
    }

    async Task OpenHouse()
    {
        Call("ToggleGuildHouseUpgrade");
        inHouse = true;
        HouseDialog.ShowBox = d => { asked.Add($"box {d.Type}"); box = d; };
        await Seconds(0.5);
    }

    async Task CloseHouse()
    {
        inHouse = false;
        HouseDialog.Close();
        await Seconds(0.3);
        Check(HouseMovie == null, "the choice of the house has gone");
    }

    /// <summary>How much of the window differs between two pictures, one of them moved to the right.</summary>
    double Differ(Image a, Image b, int right)
    {
        var from = (Vector2I)At(2, 2).Round();
        var end = (Vector2I)At(GuildHouseWindow.Width - 8, GuildHouseWindow.Height - 8).Round();
        byte[] p = a.GetData(), q = b.GetData();
        int wide = a.GetWidth(), other = 0;
        for (int y = from.Y; y < end.Y; y++)
            for (int x = from.X; x < end.X; x++)
            {
                int i = (y * wide + x) * 3, j = i + right * 3;
                if (Math.Abs(p[i] - q[j]) > 40 || Math.Abs(p[i + 1] - q[j + 1]) > 40 || Math.Abs(p[i + 2] - q[j + 2]) > 40) other++;
            }
        return other / (double)((end.X - from.X) * (end.Y - from.Y));
    }

    int HouseBoxes => asked.Count(static a => a.StartsWith("box"));
    int HouseSends => asked.Count(static a => a.StartsWith("sent"));

    async Task Buys()
    {
        await Open("master");
        book.Info.Fund = int.MaxValue;
        await OpenHouse();
        int theme = book.HouseTheme == 1 ? 2 : 1;
        var row = GuildHouseWindow.ThemeBox(theme - 1);
        var buy = GuildHouseWindow.Buy;
        await Click(row.X + row.W / 2, row.Y + row.H / 2);
        asked.Clear();
        async Task Buy() { await Click(buy.X + buy.W / 2, buy.Y + buy.H / 2); await Frames(3); }
        await Buy();
        Check((HouseBoxes, HouseSends) == (1, 0), "the button asks: " + string.Join(", ", asked));
        box.Callback(1, box);
        Check(HouseSends == 0, "no sends nothing");
        await Buy();
        box.Callback(0, box);
        Check((HouseBoxes, HouseSends) == (2, 1), "yes sends once: " + string.Join(", ", asked));
        await Buy();
        Check((HouseBoxes, HouseSends) == (2, 1), "the button rests while the answer is out");
        book.Apply(new Ms2.Net.Packets.GuildMessage(0x4f) { ErrorKind = 1, ErrorCode = 1 });
        await Buy();
        Check((HouseBoxes, HouseSends) == (3, 1), "after a refusal it asks again: " + string.Join(", ", asked));
    }

    async Task Replaced()
    {
        int level = HouseDialog.Level, theme = HouseDialog.Theme;
        Choose(true);
        await Seconds(0.6);
        Check(HouseCanvas == null && HouseDialog is { IsClosed: false } && (HouseDialog.Level, HouseDialog.Theme) == (level, theme), "the option shows the movie at once, on the same house");
        Choose(false);
        await Seconds(0.6);
        Check(HouseCanvas != null && (HouseDialog.Level, HouseDialog.Theme) == (level, theme), "and the own window again");
        // closed and opened again in one frame
        HouseDialog.Close();
        Call("ToggleGuildHouseUpgrade");
        await Seconds(0.6);
        Check(HouseCanvas != null && !HouseDialog.IsClosed && HouseDialog.Level == book.HouseLevel, "closed and opened in one frame the window stands");
        await Seconds(1);
        int marked = 0;
        for (int i = 0; i < 60; i++) { await Frames(1); if (HouseCanvas.Window.Dirty || HouseCanvas.Window.Counting) marked++; }
        Check(marked == 0, $"{marked} of 60 frames draw though nothing changes");
        await CloseHouse();
    }
}
