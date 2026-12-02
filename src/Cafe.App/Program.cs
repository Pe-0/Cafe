using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Cafe.Core;

namespace Cafe.App;

internal static class Program
{
    public static bool Headless;

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length >= 2 && args[0] == "--screenshots") return Shots.Run(args[1], args);

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cafe");
        Directory.CreateDirectory(dir);
        var db = new Db(Path.Combine(dir, "cafe.db"));
        var svc = new CafeService(db);
        // Daily automatic local backup, keep the last 7.
        try
        {
            var bkDir = Path.Combine(dir, "backups");
            Directory.CreateDirectory(bkDir);
            var today = Path.Combine(bkDir, "cafe-" + DateTime.Now.ToString("yyyyMMdd") + ".db");
            if (!File.Exists(today)) svc.Db.BackupTo(today);
            foreach (var old in Directory.GetFiles(bkDir, "cafe-*.db").OrderByDescending(f => f).Skip(7)) File.Delete(old);
        }
        catch { }
        var sync = new SyncService(svc);
        sync.Start();
        Lang.IsAr = svc.Setting("lang", "ar") != "en";

        // Loop: after logout, return to the sign-in screen without closing the app.
        while (true)
        {
            User u;
            using (var login = new LoginForm(svc))
            {
                if (login.ShowDialog() != DialogResult.OK) break;
                u = login.LoggedIn;
            }
            using (var main = new MainForm(svc, sync, u))
                main.ShowDialog();
            try { svc.Logout(u); } catch { }
        }
        return 0;
    }
}

/// <summary>Renders every screen to a PNG without a user, for CI visual checks.</summary>
internal static class Shots
{
    public static int Run(string dir, string[] args)
    {
        Program.Headless = true;
        Directory.CreateDirectory(dir);
        Lang.IsAr = !args.Contains("--en");
        var tmp = Path.Combine(Path.GetTempPath(), "cafe-shots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var svc = new CafeService(new Db(Path.Combine(tmp, "cafe.db")), seedDemo: true);
        var sync = new SyncService(svc);

        var admin = svc.Login("admin", "admin123");
        // A couple of sales so the sales list and dashboard have data.
        var prods = svc.Products(admin);
        if (prods.Rows.Count > 0)
        {
            long pid = Convert.ToInt64(prods.Rows[0]["id"]);
            try { svc.Sale(admin, new() { new SaleLine { ProductId = pid, Qty = 2 } }, 0, "cash", "dine_in", true); } catch { }
            if (prods.Rows.Count > 1)
            {
                long pid2 = Convert.ToInt64(prods.Rows[1]["id"]);
                try { svc.Sale(admin, new() { new SaleLine { ProductId = pid2, Qty = 1 } }, 5, "card", "takeaway", true); } catch { }
            }
        }

        Render(new LoginForm(svc), Path.Combine(dir, "01-login.png"));

        var names = new[] { "pos", "stock", "products", "sales", "expenses", "dashboard", "staff", "audit", "settings" };
        try
        {
            using (var f = new MainForm(svc, sync, admin))
            {
                for (int i = 0; i < f.TabCount && i < names.Length; i++)
                {
                    try { f.ShowTab(i); Render(f, Path.Combine(dir, $"{i + 2:00}-{names[i]}.png"), keep: true); }
                    catch (Exception ex) { File.WriteAllText(Path.Combine(dir, $"err-{names[i]}.txt"), ex.ToString()); }
                }
            }
            var cashier = svc.Login("cashier", "cashier123");
            using (var f = new MainForm(svc, sync, cashier))
            {
                try { f.ShowTab(0); Render(f, Path.Combine(dir, "11-cashier-pos.png"), keep: true); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "err-cashier.txt"), ex.ToString()); }
            }
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "err-main.txt"), ex.ToString()); }
        return 0;
    }

    static void Render(Form f, string path, bool keep = false)
    {
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-32000, -32000);
        if (f.FormBorderStyle != FormBorderStyle.FixedDialog && f.FormBorderStyle != FormBorderStyle.FixedToolWindow && f.Width < 1100)
            f.Size = new Size(1200, 760);
        f.CreateControl();
        f.Show();
        f.Refresh();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
        bmp.Save(path, ImageFormat.Png);
        if (!keep) f.Close();
        else f.Hide();
    }
}
