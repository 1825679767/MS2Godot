using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;

namespace Ms2Godot.Ui;

/// <summary>The mailbox's and the letter window's own drawing (<see cref="Native.MailCanvas"/>, <see cref="Native.MailSendCanvas"/>), and
/// when the movies' windows open instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    /// <summary>The pictures of one of the two windows, from its movie. One whose movie lacks a part opens as the movie, the other stays.</summary>
    sealed class MailPictures(string movie, Action<Native.NativePictures> ask)
    {
        Native.NativeWindowArt art;                 // kept from the first open for the next ones
        Task<Native.NativeWindowArt> started;
        bool broken;

        public void Prepare(UiAssets assets)
        {
            if (art == null && started == null && !broken && !Settings.OriginalInventory && assets != null)
                started = Native.NativeWindowArt.Start(assets, movie, ask);
        }

        /// <summary>Null when the movie's window is to open.</summary>
        public Native.NativeWindowArt Finish(UiAssets assets)
        {
            if (Settings.OriginalInventory || broken) return null;
            try { art ??= Native.NativeWindowArt.Finish(started, assets, movie, ask); }
            catch (Exception e) { Refuse(e.Message); }
            started = null;
            if (art?.Pictures.Broken is { } what) Refuse(what);
            return art;
        }

        public void Refuse(string what)
        {
            GD.PushWarning($"{movie}: the original window opens, the UI packs lack a part of the new one ({what})");
            art?.EndReads();
            art = null;
            broken = true;
        }
    }

    readonly MailPictures mailArt = new(Native.MailCanvas.Movie, Native.MailCanvas.Ask), mailSendArt = new(Native.MailSendCanvas.Movie, Native.MailSendCanvas.Ask);

    /// <summary>Lays the pictures out on workers, so the first open only draws.</summary>
    void PrepareMailArt()
    {
        if (!MailPhoneChosen) mailArt.Prepare(assets);
        if (!MailSendPhoneChosen) mailSendArt.Prepare(assets);
    }

    bool mailPhoneBroken, mailSendPhoneBroken;      // the window for fingers lacked a picture: the desktop's opens instead
    bool MailPhoneChosen => !mailPhoneBroken && PhoneUi.Chosen(GetWindow());
    bool MailSendPhoneChosen => !mailSendPhoneBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>The mailbox and the page to write a letter laid out for fingers, while they are open.</summary>
    PhoneMailWindow PhoneMail => MailOpen && mailMovie?.View?.Native is Native.PhoneMailCanvas c ? c.Window : null;
    PhoneMailSendWindow PhoneMailSend => MailSendOpen && mailSendMovie?.View?.Native is Native.PhoneMailSendCanvas c ? c.Window : null;

    /// <summary>The mailbox laid out for fingers; null when it is not chosen or the player's UI packs lack a part of it.</summary>
    MovieDialog NewPhoneMailView(MailListController c)
    {
        if (!MailPhoneChosen || PhoneUi.For(assets, GetWindow(), PhoneMailWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneMailHost(c, new PhoneMailWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneMailCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"mailbox: the desktop's window opens, the phone's lacks a picture ({what})");
            mailPhoneBroken = true;
            if (mailMovie == m && IsInsideTree()) ReplaceMail();
        }));
        return m;
    }

    MovieDialog NewPhoneMailSendView(MailSendDialogController c)
    {
        if (!MailSendPhoneChosen || PhoneUi.For(assets, GetWindow(), PhoneMailSendWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneMailSendHost(c, new PhoneMailSendWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View?.ShowNative(new Native.PhoneMailSendCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"mail send: the desktop's window opens, the phone's lacks a picture ({what})");
            mailSendPhoneBroken = true;
            if (mailSendMovie == m && IsInsideTree()) ReplaceMailSend();
        }));
        return m;
    }

    /// <summary>Lays the open windows for fingers out for the screen as it is now, unless they are laid out for this one already.</summary>
    void RelayoutPhoneMail(PhoneScreen? now = null)
    {
        if (PhoneMail is { } box && now?.Layout != box.M.Screen.Layout) ReplaceMail();
        if (PhoneMailSend is { } page && now?.Layout != page.M.Screen.Layout) ReplaceMailSend();
    }

    MovieDialog NewMailView(MailListController c)
    {
        c.Native = null;
        if (NewPhoneMailView(c) is { } phone) return phone;
        var art = mailArt.Finish(assets);
        var native = art == null ? null : new MailWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.MailCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                mailArt.Refuse(what);
                if (mailMovie == m && IsInsideTree()) ReplaceMail();
            }));
        return m;
    }

    MovieDialog NewMailSendView(MailSendDialogController c)
    {
        c.Native = null;
        if (NewPhoneMailSendView(c) is { } phone) return phone;
        var art = mailSendArt.Finish(assets);
        var native = art == null ? null : new MailSendWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.MailSendCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                mailSendArt.Refuse(what);
                if (mailSendMovie == m && IsInsideTree()) ReplaceMailSend();
            }));
        return m;
    }

    /// <summary>The open windows in the form that is chosen now, on the same letter and with the same words.</summary>
    void ShowMailWindows()
    {
        if (MailOpen && mailMovie != null) ReplaceMail();
        if (MailSendOpen && mailSendMovie != null) ReplaceMailSend();
    }

    void ReplaceMail()
    {
        var (tab, page, open) = mail.Shown;
        DropMailView();
        ShowMailView();
        mail.ShowAgain(tab, page, open);
    }

    void ReplaceMailSend()
    {
        var (receiver, title, content) = mailSend.Typed;
        DropMailSendView();
        ShowMailSendView();
        mailSend.TypeAgain(receiver, title, content);
    }

    void DropMailView()
    {
        if (mailMovie is not { } m) return;
        mailMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }

    void DropMailSendView()
    {
        if (mailSendMovie is not { } m) return;
        mailSendMovie = null;
        m.Host.Unload();
        m.QueueFree();
    }

    void ShowMailView()
    {
        var t = System.Diagnostics.Stopwatch.StartNew();
        mailMovie = NewMailView(mail);
        GD.Print($"mail: load={mailMovie.Loaded} in {t.ElapsedMilliseconds} ms ({mail.Book.Mails.Count} mails)");
        uiRoot.AddChild(mailMovie);
    }

    void ShowMailSendView()
    {
        mailSendMovie = NewMailSendView(mailSend);
        GD.Print($"mail send: load={mailSendMovie.Loaded}");
        uiRoot.AddChild(mailSendMovie);
    }
}
