using System.Numerics;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// Session-lived PC bang state for <see cref="Hud.PcBangDialogController"/> (UIPcBangDialog 0x4ecf, uipcbangdialog.cpp)
/// and <see cref="Hud.UpperHudController"/> (UIUpperHudDialog::RefreshPcBang, uiupperhuddialog.cpp:795).
/// </summary>
public sealed class PcBangState
{
    public const int FeatureId = 0x3c; // Feature "PCBang" (60, featuremanager.cpp:250; uipcbangdialog.cpp:287)

    readonly Dictionary<int, PcBangGiftItem> giftsById = new();

    public int InfoState { get; private set; }      // m_nState (0 before Info, 1 after)
    public byte Grade { get; private set; }
    public int StartTick { get; private set; }
    public int PlayTimeMs { get; private set; }
    public byte ReceivedBits { get; private set; }
    public int BuffId { get; private set; }
    public IReadOnlyList<PcBangPlayBonus> PlayBonuses { get; private set; } = Array.Empty<PcBangPlayBonus>();
    public IReadOnlyList<PcBangGiftItem> Gifts { get; private set; } = Array.Empty<PcBangGiftItem>();
    public int ReceivableCount { get; private set; }

    /// <summary>UIPcBangDialog::GetPcBangGrade (@0x141324d80, uipcbangdialog.cpp:415): -1 before Info.</summary>
    public int PcBangGrade => InfoState == 0 ? -1 : Grade;
    /// <summary>UIPcBangDialog::IsPcBang (@0x1413267b0, uipcbangdialog.cpp:734).</summary>
    public bool IsPcBang => Grade > 0;

    public event Action Changed;
    public event Action OpenRequested;
    public event Action<byte> Played;
    public event Action<PcBangGiftItem> RewardReceived;
    public event Action StatusUpdated;
    public event Action<byte> NoticeReceived;

    /// <summary>UIPcBangDialog::ResetInfo (@0x141325e10, uipcbangdialog.cpp:593; clears data on NotifyGameStart and Info).</summary>
    public void ResetInfo()
    {
        Grade = 0;
        StartTick = 0;
        PlayTimeMs = 0;
        BuffId = 0;
        PlayBonuses = Array.Empty<PcBangPlayBonus>();
        Gifts = Array.Empty<PcBangGiftItem>();
        giftsById.Clear();
    }

    /// <summary>Full session reset (NotifyGameStart).</summary>
    public void ResetSession()
    {
        ResetInfo();
        InfoState = 0;
        ReceivedBits = 0;
        ReceivableCount = 0;
        Changed?.Invoke();
    }

    public PcBangGiftItem GetGift(int giftId) => giftsById.TryGetValue(giftId, out var g) ? g : null;
    public bool IsRowReceived(int index) => index >= 0 && index < 8 && (ReceivedBits & (1 << index)) != 0;
    public int ReceivedCount => BitOperations.PopCount(ReceivedBits);

    /// <summary>UIPcBangDialog::GetPlayTime (@0x141325ee0, uipcbangdialog.cpp:609).</summary>
    public uint GetPlayTime(uint serverTick)
    {
        if (!IsPcBang) return (uint)Math.Max(0, PlayTimeMs);
        uint start = (uint)Math.Max(0, StartTick);
        uint elapsed = serverTick > start ? serverTick - start : 0;
        return elapsed + (uint)Math.Max(0, PlayTimeMs);
    }

    /// <summary>UIPcBangDialog::CountReachedBonus (@0x1413266e0, uipcbangdialog.cpp:718).</summary>
    public int CountReachedBonus(uint serverTick)
    {
        uint play = GetPlayTime(serverTick);
        int count = 0;
        for (int i = 0; i < PlayBonuses.Count; i++)
        {
            if (play < (uint)Math.Max(0, PlayBonuses[i].RequiredTimeMs)) break;
            count = i + 1;
        }
        return count;
    }

    /// <summary>The global client claims a reached play bonus by itself (@0x140a488f0, from the dialog's 5000 ms timer @0x140a46070 while the
    /// grade is above 0): the tier to claim, the number of bonuses received, or -1 with nothing to claim.</summary>
    public int NextClaim(uint serverTick)
    {
        int received = ReceivedCount;
        return IsPcBang && received < PlayBonuses.Count && received < CountReachedBonus(serverTick) ? received : -1;
    }

    /// <summary>UIPcBangDialog::UpdateReceivable (@0x1413265a0, uipcbangdialog.cpp:706).</summary>
    public bool UpdateReceivable(uint serverTick)
    {
        if (ReceivedCount >= PlayBonuses.Count) return false;
        int prev = ReceivableCount;
        ReceivableCount = Math.Max(0, CountReachedBonus(serverTick) - ReceivedCount);
        if (prev != ReceivableCount)
        {
            Changed?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>UIPcBangDialog::OnPacket (@0x141323f40, uipcbangdialog.cpp:269).</summary>
    public void Apply(PcBangBonus m, bool featurePcBangEnabled, uint serverTick)
    {
        switch (m.Kind)
        {
            case PcBangBonusKind.Info:
                ResetInfo();
                if (!featurePcBangEnabled) return; // uipcbangdialog.cpp:287
                Grade = m.Grade;
                StartTick = m.StartTick;
                PlayTimeMs = m.PlayTimeMs;
                ReceivedBits = m.ReceivedBits;
                BuffId = m.BuffId;
                PlayBonuses = m.PlayBonuses;
                Gifts = m.Gifts;
                foreach (var g in m.Gifts) giftsById[g.GiftId] = g;
                InfoState = 1;
                ReceivableCount = IsPcBang ? Math.Max(0, CountReachedBonus(serverTick) - ReceivedCount) : 0;
                Changed?.Invoke();
                if (m.Show) OpenRequested?.Invoke();
                break;

            case PcBangBonusKind.Played:
                ReceivedBits = m.ReceivedBits;
                ReceivableCount = Math.Max(0, CountReachedBonus(serverTick) - ReceivedCount);
                Played?.Invoke(m.PlayedIndex);
                Changed?.Invoke();
                break;

            case PcBangBonusKind.Reward:
                if (giftsById.TryGetValue(m.RewardGiftId, out var gift))
                    RewardReceived?.Invoke(gift);
                break;

            case PcBangBonusKind.Status:
                Grade = m.Grade;
                StartTick = m.StartTick;
                PlayTimeMs = m.PlayTimeMs;
                ReceivedBits = m.ReceivedBits;
                ReceivableCount = IsPcBang ? Math.Max(0, CountReachedBonus(serverTick) - ReceivedCount) : 0;
                StatusUpdated?.Invoke();
                Changed?.Invoke();
                break;

            case PcBangBonusKind.Notice:
                NoticeReceived?.Invoke(m.NoticeCode);
                break;
        }
    }
}
