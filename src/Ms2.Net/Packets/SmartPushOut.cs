using Maple2.PacketLib.Tools;
using Ms2.Net.Wire;

namespace Ms2.Net.Packets;

/// <summary>Outbound SmartPush 0x83 (CSmartPush::vfunc_5, smartpush.cpp:322): i32 the push id, i32 its m_n1c, i32 0, bool accept.</summary>
public sealed record SmartPushAnswer(int Id, int N1c, bool Accept) : IOutPacket {
    public Outbound Op => Outbound.SmartPush;
    public void Write(ByteWriter w) { w.WriteInt(Id); w.WriteInt(N1c); w.WriteInt(0); w.WriteBool(Accept); }
}

/// <summary>
/// Outbound SmartPush 0x83 from StateAutoInteraction::vfunc_3 (@0x1417d3440, stateinteractdata.cpp:740-746):
/// i32 pushId (m_n18), i32 count (m_n1c), i32 recipeId (m_n20), bool true.
/// </summary>
public sealed record SmartPushAutoInteractionRequest(int PushId, int Count, int RecipeId) : IOutPacket {
    public Outbound Op => Outbound.SmartPush;
    public void Write(ByteWriter w) { w.WriteInt(PushId); w.WriteInt(Count); w.WriteInt(RecipeId); w.WriteBool(true); }
}
