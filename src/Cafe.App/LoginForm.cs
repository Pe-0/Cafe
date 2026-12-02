using System;
using System.Drawing;
using System.Windows.Forms;
using Cafe.Core;

namespace Cafe.App;

public sealed class LoginForm : Form
{
    readonly CafeService svc;
    readonly TextBox userBox, pwBox;
    readonly Label err;
    public User LoggedIn;

    public LoginForm(CafeService svc)
    {
        this.svc = svc;
        Text = svc.Setting("cafe_name", "Café") + " — " + Lang.T("login_title");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(340, 260);
        RightToLeft = Lang.IsAr ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Lang.IsAr;

        var title = new Label
        {
            Text = svc.Setting("cafe_name", "Café"),
            Font = new Font("Segoe UI", 22F, FontStyle.Bold),
            AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Top, Height = 60,
        };
        var lay = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(24, 8, 24, 16) };
        userBox = new TextBox { Dock = DockStyle.Top };
        pwBox = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true };
        err = new Label { ForeColor = Color.Firebrick, AutoSize = false, Height = 36, Dock = DockStyle.Top };
        var go = new Button { Text = Lang.T("sign_in"), Dock = DockStyle.Top, Height = 36 };
        go.Click += (s, e) => DoLogin();

        lay.Controls.Add(MkLabel(Lang.T("username")));
        lay.Controls.Add(userBox);
        lay.Controls.Add(MkLabel(Lang.T("password")));
        lay.Controls.Add(pwBox);
        lay.Controls.Add(err);
        lay.Controls.Add(go);
        Controls.Add(lay);
        Controls.Add(title);
        AcceptButton = go;
    }

    static Label MkLabel(string t) => new Label { Text = t, AutoSize = false, Height = 22, Dock = DockStyle.Top };

    void DoLogin()
    {
        try
        {
            LoggedIn = svc.Login(userBox.Text, pwBox.Text);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (CafeException ex)
        {
            err.Text = Lang.Err(ex.Message);
            pwBox.SelectAll();
            pwBox.Focus();
        }
    }
}
