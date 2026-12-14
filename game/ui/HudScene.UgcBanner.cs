using System;
using System.Linq;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIUGCBannerDialog (0x4e70, movie <c>uiugcbannerdialog</c>, uiugcbannerdialog.cpp:161-808):
/// opened by <see cref="UgcManager.OpenBannerUpload"/> when the local player activates <see cref="RegistUgcActionState"/>
/// (action key 0x10) on an ad banner (<c>ad == 1</c>).
/// </summary>
public partial class HudScene
{
    UgcBannerDialogController bannerDialog;
    MovieDialog bannerDialogMovie;

    /// <summary>Open banner dialog, or null when closed.</summary>
    public UgcBannerDialogController BannerDialog => bannerDialog is { IsClosed: false } ? bannerDialog : null;

    /// <summary>The scripted live run's hover point: the window point over the banner window's hour slot (the display object
    /// named m_timeSlot&lt;hour&gt;, whose tooltip the movie asks with that name), null while the window is shut.</summary>
    public Vector2? BannerHourPointScripted(int hour)
    {
        if (BannerDialog == null || bannerDialogMovie == null) return null;
        var root = bannerDialogMovie.Host.Entity as Ms2.Avm2.Flash.AsDisplayObject;
        var slot = bannerDialogMovie.Host.FindNamed("m_timeSlot" + hour, root)
            ?? bannerDialogMovie.Host.FindNamed("m_timeSlot" + hour.ToString("00"), root);
        if (slot == null && root != null)
        {
            // the hour rows' names as the movie made them, for the log; a name ending in the hour number is taken
            var names = new System.Collections.Generic.List<string>();
            void Walk(Ms2.Avm2.Flash.AsDisplayObject o)
            {
                string n = o.InstanceName ?? "";
                if (n.Contains("lot", StringComparison.OrdinalIgnoreCase) || n.Contains("time", StringComparison.OrdinalIgnoreCase))
                {
                    names.Add(n);
                    if (slot == null && n.EndsWith(hour.ToString(), StringComparison.Ordinal) && !char.IsDigit(n[^(hour.ToString().Length + 1)])) slot = o;
                }
                if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) Walk(k);
            }
            Walk(root);
            GD.Print($"live: banner hour slots: {string.Join(" ", names.Take(60))}");
        }
        return slot == null ? null : WindowPoint(bannerDialogMovie, slot);
    }

    /// <summary>The hour tooltip pinned on the banner window through the movie's own route (MS2DataModel.getUserData(id,
    /// "getTooltip", "m_timeSlot&lt;hour&gt;") into TooltipManager.createTooltip, as a hover asks it); the log line.</summary>
    public string PinBannerHourTipScripted(int hour)
    {
        if (BannerDialog == null || bannerDialogMovie?.Host.Entity is not Ms2.Avm2.Flash.AsDisplayObject field) return "no banner window";
        var p = bannerDialogMovie.Player;
        var rt = p.RT;
        if (rt.GetClass("scaleform.ms2.manager.TooltipManager") is not { } tm) return "no TooltipManager class";
        var manager = p.Call(tm, "init", p.Stage);
        if (Ms2.Avm2.Rt.IsNullish(manager)) return "no tooltip manager";
        var id = p.Call(rt.GetClass("scaleform.ms2.common.CommonDef"), "getID", field);
        var data = p.Call(rt.GetClass("scaleform.ms2.Data.MS2DataModel"), "getUserData", id, "getTooltip", "m_timeSlot" + hour);
        if (Ms2.Avm2.Rt.IsNullish(data)) return $"m_timeSlot{hour} gave nothing";
        object CallOwn(string local, params object[] args)
        {
            var ns = (manager as Ms2.Avm2.AsObject)?.Traits?.All.FirstOrDefault(b => b.Local == local && b.Kind == Ms2.Avm2.BindingKind.Method)?.Ns ?? Ms2.Avm2.Ns.Public;
            object r = null;
            rt.Guard("invoke " + ns + "::" + local, () => r = rt.CallProperty(manager, new Ms2.Avm2.Name(local, new[] { ns }), args));
            return r;
        }
        CallOwn("destroyTooltipByOwner", field);
        CallOwn("createTooltip", data, field);
        return $"m_timeSlot{hour} -> createTooltip, tooltips open {OpenTooltipsScripted()}";
    }

    /// <summary>The banner window's fee label text (m_labelMeso.htmlText as SetPriceText set it).</summary>
    public string BannerFeeTextScripted() =>
        bannerDialogMovie?.Host is { Entity: { } e } h ? Ms2.Avm2.Rt.ToString(h.Get(h.Get(e, "m_labelMeso"), "htmlText")) : null;

    /// <summary>CUIService::ToggleDialog(0x4e70) when closed: opens UIUGCBannerDialog over the HUD.</summary>
    void OpenBannerDialog()
    {
        if (GuideRefusesOpen("UGCBannerDialog")) return;
        if (bannerDialogMovie != null)
        {
            bannerDialogMovie.Host.Unload();
            bannerDialogMovie.QueueFree();
            bannerDialogMovie = null;
        }
        var c = new UgcBannerDialogController(Ugc());
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (bannerDialogMovie == m) bannerDialogMovie = null;
        };
        bannerDialog = c;
        bannerDialogMovie = m;
        uiRoot.AddChild(m);
    }

    /// <summary>Opens the banner upload flow for <paramref name="bannerId"/> on <paramref name="fieldId"/> (RegistUgcAction 0x10).</summary>
    public bool OpenUgcBanner(int bannerId, int fieldId) =>
        Ugc().OpenBannerUpload(bannerId, fieldId, Net.LiveSession.Instance?.Me.User?.Level ?? 1);

    /// <summary>UIUGCBannerDialog::vfunc_72 (@0x141b34520): per-frame tick.</summary>
    void TickBannerDialog()
    {
        if (bannerDialog is { IsClosed: false } dlg)
            dlg.Tick((uint)Time.GetTicksMsec());
    }
}
