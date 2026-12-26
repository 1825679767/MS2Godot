using Godot;
using System.Text;

namespace Ms2Godot.Ui;

public partial class LoginScene
{
    Button registerButton;
    Window registration;
    CancellationTokenSource registrationRequest;

    static Button AccountButton(string text, bool primary)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(116, 40), FocusMode = FocusModeEnum.Click };
        foreach (string state in new[] { "normal", "hover", "pressed", "focus", "disabled" })
        {
            var box = new StyleBoxFlat {
                BgColor = new Color(state == "disabled" ? "d0d8e0" : primary
                    ? state == "pressed" ? "efa928" : state == "hover" ? "ffe686" : "ffcf49"
                    : state == "hover" ? "ffffff" : "e7eef5"),
                BorderColor = new Color(primary ? "b57416" : "a6b7c9"),
            };
            box.SetCornerRadiusAll(7);
            box.SetBorderWidthAll(2);
            button.AddThemeStyleboxOverride(state, box);
            button.AddThemeColorOverride(state == "normal" ? "font_color" : "font_" + state + "_color",
                new Color(primary ? "593506" : "25435e"));
        }
        return button;
    }

    void BuildRegistrationButton()
    {
        if (registerButton != null) return;
        registerButton = AccountButton("注册账号", true);
        registerButton.Visible = false;
        registerButton.Theme = new Theme { DefaultFont = LanguagePick.ReadableFont(), DefaultFontSize = 18 };
        registerButton.Pressed += OpenRegistration;
        AddChild(registerButton);
    }

    void UpdateRegistrationButton()
    {
        if (registerButton == null) return;
        registerButton.Visible = registration == null && MovieDialog.IsViewShown(dialog)
            && !Controller.Connecting && !ServerListOpen && options?.IsOpen != true && Net.LiveSession.Instance != null;
        if (registerButton.Visible)
            registerButton.Position = GetViewportRect().Size - registerButton.Size - new Vector2(26, 26);
    }

    void CloseRegistration()
    {
        registrationRequest?.Cancel();
        registrationRequest = null;
        registration?.QueueFree();
        registration = null;
    }

    void OpenRegistration()
    {
        if (registration != null || Controller.Connecting) return;
        var popup = registration = new Window {
            Title = "注册账号", Transient = true, Exclusive = true, Unresizable = true,
            Theme = new Theme { DefaultFont = registerButton.Theme.DefaultFont, DefaultFontSize = 16 },
        };
        AddChild(popup);
        var bg = new ColorRect { Color = new Color("f6f9fc") };
        popup.AddChild(bg);
        bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var form = new VBoxContainer { Position = new Vector2(24, 18), Size = new Vector2(360, 336) };
        form.AddThemeConstantOverride("separation", 7);
        bg.AddChild(form);
        LineEdit Field(string caption, string hint, bool secret)
        {
            var title = new Label { Text = caption };
            title.AddThemeColorOverride("font_color", new Color("203954"));
            form.AddChild(title);
            var field = new LineEdit { PlaceholderText = hint, Secret = secret, CustomMinimumSize = new Vector2(0, 37) };
            form.AddChild(field);
            return field;
        }
        var id = Field("账号", "3–16 位英文字母、数字或下划线", false);
        id.Text = Controller.Id;
        var password = Field("密码", "8–64 个字符", true);
        var confirm = Field("确认密码", "再次输入密码", true);
        var status = new Label { CustomMinimumSize = new Vector2(0, 45), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        status.AddThemeColorOverride("font_color", new Color("bd3636"));
        form.AddChild(status);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        row.AddThemeConstantOverride("separation", 10);
        form.AddChild(row);
        var back = AccountButton("取消", false);
        var submit = AccountButton("注册账号", true);
        row.AddChild(back);
        row.AddChild(submit);
        bool done = false;
        async void Send()
        {
            if (done) { CloseRegistration(); return; }
            if (registrationRequest != null || Net.LiveSession.Instance is not { } live) return;
            string name = id.Text.Trim(), pw = password.Text;
            if (name.Length is < 3 or > 16 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            { status.Text = "账号须为 3–16 位英文字母、数字或下划线。"; return; }
            if (pw.Length is < 8 or > 64 || pw != pw.Trim() || pw.Any(char.IsControl) || Encoding.UTF8.GetByteCount(pw) > 72)
            { status.Text = "密码需 8–64 个字符，最多 72 字节，首尾不能有空格。"; return; }
            if (pw != confirm.Text) { status.Text = "两次输入的密码不一致。"; return; }
            using var request = registrationRequest = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            submit.Disabled = true;
            id.Editable = password.Editable = confirm.Editable = false;
            status.Text = "正在注册…";
            int result;
            try { result = await live.RegisterAsync(name, pw, request.Token); }
            catch (Exception) { result = -1; }
            if (registration != popup) return;
            registrationRequest = null;
            submit.Disabled = false;
            if (result == 0)
            {
                done = true;
                password.Clear();
                confirm.Clear();
                Controller.UseRegisteredId(name);
                status.AddThemeColorOverride("font_color", new Color("087550"));
                status.Text = "注册成功，请返回登录并输入密码。";
                back.Hide();
                submit.Text = "返回登录";
                return;
            }
            id.Editable = password.Editable = confirm.Editable = true;
            status.Text = result switch {
                1 => "账号已存在，请换一个账号。",
                3 => "操作过于频繁或注册已达上限，请稍后再试。",
                16 => "当前服务器未开放密码注册。",
                -1 => "无法确认注册结果，请检查连接后尝试登录。",
                _ => $"服务器拒绝注册（{result}）。",
            };
        }
        popup.CloseRequested += CloseRegistration;
        popup.WindowInput += e => { if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) CloseRegistration(); };
        back.Pressed += CloseRegistration;
        submit.Pressed += Send;
        id.TextSubmitted += _ => password.GrabFocus();
        password.TextSubmitted += _ => confirm.GrabFocus();
        confirm.TextSubmitted += _ => Send();
        popup.PopupCentered(new Vector2I(408, 372));
        id.GrabFocus();
    }
}
