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
        ClientSize = new Size(380, 400);
        RightToLeft = Lang.IsAr ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Lang.IsAr;

        BackColor = Color.White;
        var title = new Label
        {
            Text = svc.Setting("cafe_name", "Café"),
            Font = new Font("Segoe UI Semibold", 30F),
            ForeColor = Color.FromArgb(58, 42, 33),
            AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Top, Height = 90,
        };
        var sub = new Label
        {
            Text = Lang.T("login_title"),
            Font = new Font("Segoe UI", 11F),
            ForeColor = Color.FromArgb(141, 110, 99),
            AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Top, Height = 30,
        };
        var lay = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(36, 12, 36, 24), BackColor = Color.White };
        userBox = new TextBox { Dock = DockStyle.Top, Height = 30 };
        pwBox = new TextBox { Dock = DockStyle.Top, UseSystemPasswordChar = true, Height = 30 };
        err = new Label { ForeColor = Color.Firebrick, AutoSize = false, Height = 30, Dock = DockStyle.Top };
        var go = new Button { Text = Lang.T("sign_in"), Dock = DockStyle.Top, Height = 42, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(58, 42, 33), ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 11F) };
        go.FlatAppearance.BorderSize = 0;
        go.Click += (s, e) => DoLogin();

        lay.Controls.Add(MkLabel(Lang.T("username")));
        lay.Controls.Add(userBox);
        lay.Controls.Add(MkLabel(Lang.T("password")));
        lay.Controls.Add(pwBox);
        lay.Controls.Add(err);
        lay.Controls.Add(go);
        Controls.Add(lay);
        Controls.Add(sub);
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
