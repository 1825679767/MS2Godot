using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;

namespace Ms2Godot.Net;

/// <summary>The own name tag symbol: the picker's Insignia send and MyPC::SendNametag's once a second check.</summary>
public partial class LiveSession
{
    /// <summary>The Insignia packets sent (the picker's onOk and the check below), for the live run.</summary>
    public int InsigniaSent;

    ulong nametagCheckMsec;

    /// <summary>The local player the symbol conditions read (<see cref="NametagSymbols.Player"/>); null before the own record.
    /// The shown game-layer items are the worn ones without a skin type (CollectShownItemsInLayer(list, 0), pc.cpp:3285; the
    /// per-slot shown flag is not kept, every worn item counts as shown, as in WornEquipment.InLayer).</summary>
    public NametagSymbols.Player SymbolPlayer()
    {
        if (Me.User is not { } u) return null;
        return new NametagSymbols.Player(u.Level, u.PrestigeLevel, u.GmGrade, Me.Titles, AchieveSum, ServerTime, Me.PremiumTime,
            u.Birthday, u.MentorRole, u.SurvivalLevel, ShownGear(Me.Equips), id => BurningLevelups.NametagMet(id, UserValues, u.CharacterId));
    }

    /// <summary>The (rarity, enchant level) of the shown game-layer items among a player's worn ones (the symbol conditions'
    /// input, <see cref="NametagSymbols.Player.ShownGear"/>); a worn item with an empty slot or a skin type is not one.</summary>
    public List<(int Rarity, int Enchant)> ShownGear(IEnumerable<Ms2.Net.Packets.EquipItem> worn)
    {
        var gear = new List<(int Rarity, int Enchant)>();
        if (worn != null)
            foreach (var e in worn)
                if ((int)e.Slot != 0 && ItemDataOf(e.Id) is { HasSkinType: false }) gear.Add((e.Rarity, e.Enchant?.Level ?? 0));
        return gear;
    }

    /// <summary>Cached predicate for game-layer items without a skin type (CollectShownItemsInLayer, pc.cpp:3285).</summary>
    internal static readonly System.Func<int, bool> IsShownGameItem = id => ItemDataOf(id) is { HasSkinType: false };

    /// <summary>Zero-allocation PC::FUN_141661e40 (pc.cpp:3282-3310): best qualifying shown game-layer item directly from a
    /// player's worn list without allocating a temporary list.</summary>
    public (int Level, int Rarity)? BestEnchant(IReadOnlyList<Ms2.Net.Packets.EquipItem> worn, NametagSymbols table) =>
        table?.BestEnchant(worn, IsShownGameItem);

    public void SendInsignia(IOutPacket packet)
    {
        InsigniaSent++;
        if (LiveCheck) GD.Print($"live: insignia sent {packet}");
        Send(packet);
    }

    /// <summary>
    /// MyPC::SendNametag (@0x14152fc20, from MyPC::vfunc_53's end): once a second, when the symbol's condition (CheckCondition) differs
    /// from the shown flag the server last gave, the own symbol is sent again so the server shows or hides it. Only the conditions
    /// <see cref="NametagSymbols"/> evaluates take part (every condition but none).
    /// </summary>
    void TickNametag()
    {
        if (Me.User == null) return;
        ulong now = Time.GetTicksMsec();
        if (now - nametagCheckMsec < 1000) return;
        nametagCheckMsec = now;
        var table = GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).NametagSymbols;
        if (table?.Get(Me.Insignia) is not { } symbol || !NametagSymbols.IsEvaluated(symbol.Condition)) return;
        bool met = table.CheckCondition(Me.Insignia, SymbolPlayer()) != 0;
        if (met != Me.InsigniaShown) SendInsignia(new InsigniaRequest(Me.Insignia));
    }
}
