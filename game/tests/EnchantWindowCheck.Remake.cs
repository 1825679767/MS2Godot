using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Ui.Items;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The Change Attributes window with the same steps: "change N" opens it with N items, "first" is the server's answer to the open
/// window, "accept" the one to the chosen item, "roll" the new attributes, "applied" what the player kept, "refused CODE" an error.</summary>
public partial class EnchantWindowDriver
{
    bool changing;
    long changed;
    Action<bool> box;
    ItemRemakeOptionDialogController Change => Field<ItemRemakeOptionDialogController>("itemRemake");
    MovieDialog ChangeMovie => Field<MovieDialog>("itemRemakeMovie");
    bool Global => EnchantWindowCheck.Has("--global");
    static readonly int[] Rolled = { 1, 3, 26, 27 };

    /// <summary>Gear and jewels whose bonus attributes can be changed: two of each kind.</summary>
    int[] ChangeGear => changeIds ??= new[] { 112, 113, 118, 119, 120, 121, 114, 116, 117 }.SelectMany(kind => Enumerable.Range(kind * 100000, 5000)
        .Where(id => Tables.Items.Get(id) is { LevelLimit: >= 50 and < 100, RemakeDisable: false } && !string.IsNullOrEmpty(Tables.ItemName(id))).Take(2)).ToArray();

    int[] changeIds;

    EquipItem Attributes(EquipItem of, int count, int shift)
    {
        var e = new EquipItem { Id = of.Id, Uid = of.Uid, Rarity = of.Rarity, RemakeCount = count };
        foreach (var (stat, value) in of.Options.Stat[0]) e.Options.Stat[0][stat] = value;
        foreach (int stat in Rolled) e.Options.Stat[2][stat] = 10 + 3 * stat + shift;
        return e;
    }

    async Task OpenChange(int gear)
    {
        bag.Clear();
        changed = 0;
        have = Global ? 5000 : 12;     // the global tables ask for far more
        for (int i = 0; i < gear; i++)
        {
            var item = Item.Create(Tables.Items, ChangeGear[i % ChangeGear.Length], 4 + i % 3);
            if (item == null) continue;
            item.Uid = 1 + i;
            item.Rarity = 4 + i % 3;
            item.Record = Attributes(new EquipItem { Id = item.ItemId, Uid = item.Uid, Rarity = item.Rarity }, i, 0);
            bag[item.Uid] = item;
        }
        await PrepareArt();
        ShowChange(null, 0);
        await Frames(2);
    }

    void ShowChange(ItemRemakeOptionDialogController.Paid paid, long chosen)
    {
        var c = new ItemRemakeOptionDialogController
        {
            TakeOver = paid, FirstItem = chosen, Gms2 = Global,
            Send = p => { if (p is ChangeAttributesRequest { Mode: 0 or 4 } r) changed = r.Uid; asked.Add("sent " + p); },
            FindItem = uid => bag.GetValueOrDefault(uid),
            BagItems = cat => cat == 0 ? bag.Values.ToArray() : Array.Empty<Item>(),
            WornItems = () => Array.Empty<Item>(),
            CountByTag = (_, _) => have,
            Meso = () => 9_000_000,
            Store = item => { bag[item.Uid] = item; asked.Add("stored " + item.Uid); },
        };
        c.NoticeText += text => asked.Add("notice " + text);
        c.TalkModify += type => asked.Add("talk " + type);
        c.PlaySound += key => asked.Add("sound " + key);
        c.Closed += () => closed++;
        Call("ShowItemRemake", c, (Action<ItemRemakeOptionDialogController.Paid, long>)ShowChange);
        c.ShowData = d => { asked.Add($"box {d.Type} \"{d.Msg}\""); box = yes => d.Callback(yes ? 0 : 1, d); };
    }

    /// <summary>The steps of the Change Attributes window; false for the others.</summary>
    async Task<bool> ChangeStep(string[] a)
    {
        int Num(int i, int other) => a.Length > i ? int.Parse(a[i]) : other;
        switch (a[0])
        {
            case "change": changing = true; await OpenChange(Num(1, 5)); await Seconds(0.5); return true;
            case "open": changing = false; return false;
        }
        if (!changing) return false;
        switch (a[0])
        {
            case "first": Change.OnPacket(new ChangeAttributesPacket(6) { Result = 0 }, null); return true;
            case "unanswered":   // a result the player left unanswered when the window closed last time
                Change.OnPacket(new ChangeAttributesPacket(6) { Result = 1, ItemId = bag[Num(1, 1)].ItemId, Uid = Num(1, 1), ApplyUid = Num(1, 1), HasBody = true }, held => Attributes(held, held.RemakeCount + 1, 9));
                return true;
            case "accept":
                if (Global) return true;    // its server tells nothing of the chosen item: the window counts from the tables
                var needs = new List<EnchantIngredient>();
                foreach (string tag in new[] { "Onix", "ChaosOnix", "CrystalPiece" })
                    if (FirstTagged(Tables, tag) is var id and > 0) needs.Add(new EnchantIngredient(id, ItemTags.ByName(tag), 4 + 5 * needs.Count));
                Change.OnPacket(new ChangeAttributesPacket(4) { Uid = changed, Ingredients = needs }, null);
                return true;
            case "roll": Change.OnPacket(new ChangeAttributesPacket(1) { IsGms2 = Global, ApplyUid = changed, HasBody = true }, held => Attributes(held, held.RemakeCount + 1, Num(1, 7))); return true;
            case "applied": Change.OnPacket(new ChangeAttributesPacket(2) { IsGms2 = Global, ApplyUid = changed, HasBody = true }, held => Attributes(held, held.RemakeCount + 1, Num(1, 7))); return true;
            case "refused": Change.OnPacket(new ChangeAttributesPacket((byte)(Global ? 4 : 5)) { IsGms2 = Global, Code = Num(1, 1) }, null); return true;
            case "yes": case "no": box?.Invoke(a[0] == "yes"); box = null; return true;
            case "windows": Settings.OriginalInventory = a[1] == "classic"; Call("ShowNativeParts"); await Frames(2); return true;
            case "is": Check(Change.State == Num(1, 0), $"the change stands at {Change.State}, not at {a[1]}"); return true;
            case "state": GD.Print($"   state {Change.State} item {Change.Cur?.Uid} new {Change.New?.Record.RemakeCount} locked {Change.InputLocked}"); return true;
            default: return false;
        }
    }
}
