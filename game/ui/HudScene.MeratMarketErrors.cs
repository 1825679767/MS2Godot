using System;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;

namespace Ms2Godot.Ui;

// The refused market requests (CMeratMarketMan::OnErrorReply): shown by the HUD itself, with no market window open too.
public partial class HudScene
{
    Action unwatchMeratErrors;

    void WatchMeratMarketErrors()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var tables = hudModel.Tables;
        var errors = new MeratMarketErrors
        {
            Text = id => tables.Common(id) ?? "",
            TextKey = key => tables.Common(key) ?? "",
            ProtectionTime = () => tables.PropertyProtectionTime,
            ShowBox = text => MessageBoxQueue.ShowMessageBox(text, 0, null, ""),
            Notice = SystemNoticeText,
            PlaySound = Ms2.Ui.UiSound.PlayName,
            LackMerat = LackMeratAsk,
            ClearTagInputs = () => { if (meratRegister is { IsClosed: false } r) r.ClearTagInputs(); },
            ClearSearchInput = blueprint =>
            {
                if (blueprint) { if (blueprintMarket is { IsClosed: false } b) b.ClearSearchInput(); }
                else if (meratMarket is { IsClosed: false } m) m.ClearSearchInput();
            },
            EndPurchases = () => liveShop?.Purchases.Cancel(),
        };
        live.MeratHeld.ErrorReceived += errors.OnError;
        unwatchMeratErrors = () => live.MeratHeld.ErrorReceived -= errors.OnError;
    }

    void UnwatchMeratMarketErrors()
    {
        unwatchMeratErrors?.Invoke();
        unwatchMeratErrors = null;
    }
}
