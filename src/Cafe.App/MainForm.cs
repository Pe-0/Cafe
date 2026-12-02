using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Cafe.Core;

namespace Cafe.App;

public sealed class MainForm : Form
{
    readonly CafeService svc;
    readonly SyncService sync;
    readonly User user;
    TabControl tabs;

    // POS
    FlowLayoutPanel prodPanel;
    DataGridView cartGrid;
    TextBox discBox;
    ComboBox methodBox, orderBox;
    Label totLbl;
    readonly List<CartLine> cart = new();
    sealed class CartLine { public long Id; public string Name; public double Price; public int Qty; }

    // grids
    DataGridView ingGrid, moveGrid, prodGrid, salesGrid, expGrid, usersGrid, shiftsGrid, logGrid;
    DataGridView topGrid, dailyGrid, methodGrid, lowGrid;
    DateTimePicker expFrom, expTo, dashFrom, dashTo, shFrom, shTo;
    TableLayoutPanel cards;

    // settings
    TextBox setName, setCurrency, setTax;
    ComboBox setLang;
    Label syncState, syncLast, syncBackup, syncPending, syncErr;
    System.Windows.Forms.Timer syncTimer;

    public int TabCount => tabs.TabPages.Count;
    public void ShowTab(int i) { tabs.SelectedIndex = i; RefreshTab(i); }

    public MainForm(CafeService svc, SyncService sync, User user)
    {
        this.svc = svc; this.sync = sync; this.user = user;
        syncTimer = new System.Windows.Forms.Timer { Interval = 4000 };
        syncTimer.Tick += (s, e) => UpdateSyncCard();
        syncTimer.Start();
        Build();
    }

    void Build()
    {
        Controls.Clear();
        RightToLeft = Lang.IsAr ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Lang.IsAr;
        Width = 1160; Height = 740; MinimumSize = new Size(900, 600);
        Text = svc.Setting("cafe_name", "Café") + "  •  " + user.Name + " (" + Lang.T(user.IsAdmin ? "admin" : "cashier") + ")";

        var top = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Ink };
        var title = new Label
        {
            Text = svc.Setting("cafe_name", "Café"),
            ForeColor = Color.White, Font = new Font("Segoe UI", 15F, FontStyle.Bold),
            AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(14, 0, 0, 0),
        };
        var logoutBtn = new Button { Text = Lang.T("logout"), Width = 110, Dock = DockStyle.Right, Height = 34, Margin = new Padding(6) };
        logoutBtn.Click += (s, e) => Close();
        top.Controls.Add(title); top.Controls.Add(logoutBtn);

        tabs = new TabControl { Dock = DockStyle.Fill, ItemSize = new Size(110, 30), Padding = new Point(10, 4) };
        tabs.SelectedIndexChanged += (s, e) => RefreshTab(tabs.SelectedIndex);

        AddTab("tab_pos", BuildPos());
        AddTab("tab_stock", BuildStock());
        if (user.IsAdmin) AddTab("tab_products", BuildProducts());
        AddTab("tab_sales", BuildSales());
        if (user.IsAdmin)
        {
            AddTab("tab_expenses", BuildExpenses());
            AddTab("tab_dashboard", BuildDashboard());
            AddTab("tab_staff", BuildStaff());
            AddTab("tab_audit", BuildAudit());
        }
        AddTab("tab_settings", BuildSettings());

        Controls.Add(tabs);
        Controls.Add(top);
        RefreshAll();
    }

    void AddTab(string key, Control body)
    {
        var page = new TabPage(Lang.T(key)) { Padding = new Padding(6), Tag = body.Tag };
        body.Dock = DockStyle.Fill;
        page.Controls.Add(body);
        tabs.TabPages.Add(page);
    }

    /// <summary>Set the splitter once the container is big enough (ctor sizes are ~0).</summary>
    static void DeferSplit(SplitContainer sc, int dist, int min2 = 0)
    {
        bool done = false;
        sc.Layout += (s2, e2) =>
        {
            if (done) return;
            int size = sc.Orientation == Orientation.Vertical ? sc.Width : sc.Height;
            if (size > dist + Math.Max(120, min2 + 50))
            {
                try { sc.SplitterDistance = dist; if (min2 > 0) sc.Panel2MinSize = min2; } catch { }
                done = true;
            }
        };
    }

    // ---------- shared helpers ----------
    static readonly Color Ink = Color.FromArgb(58, 42, 33);
    static readonly Color Accent = Color.FromArgb(141, 110, 99);

    static DataGridView MkGrid()
    {
        var g = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            GridColor = Color.FromArgb(231, 226, 220),
            EnableHeadersVisualStyles = false,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        };
        g.ColumnHeadersDefaultCellStyle.BackColor = Ink;
        g.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5F);
        g.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Ink;
        g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.White;
        g.ColumnHeadersDefaultCellStyle.Padding = new Padding(4);
        g.DefaultCellStyle.Padding = new Padding(4, 2, 4, 2);
        g.DefaultCellStyle.SelectionBackColor = Accent;
        g.DefaultCellStyle.SelectionForeColor = Color.White;
        g.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 246, 242);
        g.RowTemplate.Height = 30;
        return g;
    }

    static FlowLayoutPanel Toolbar()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 4, 0, 4) };
    }

    static Button MkBtn(string key, int w = 120)
    {
        var b = new Button { Text = Lang.T(key), Width = w, Height = 34, Margin = new Padding(4, 2, 4, 2), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Ink };
        b.FlatAppearance.BorderColor = Color.FromArgb(216, 210, 204);
        return b;
    }

    static void Headers(DataGridView g, params string[] keys)
    {
        for (int i = 0; i < keys.Length && i < g.Columns.Count; i++) g.Columns[i].HeaderText = Lang.T(keys[i]);
        foreach (DataGridViewColumn c in g.Columns)
            if (c.ValueType == typeof(double) || c.ValueType == typeof(decimal) || c.ValueType == typeof(float))
                c.DefaultCellStyle.Format = "0.##";
    }

    static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    long SelId(DataGridView g)
    {
        if (g.SelectedRows.Count == 0) return 0;
        try { return Convert.ToInt64(g.SelectedRows[0].Cells["id"].Value); } catch { return 0; }
    }

    void Run(Action a, Action after = null)
    {
        try { a(); after?.Invoke(); }
        catch (CafeException ex) { Report(Lang.Err(ex.Message)); }
        catch (Exception ex) { Report(ex.ToString()); }
    }

    void Report(string msg)
    {
        if (Program.Headless) { try { Console.Error.WriteLine("UI-ERR: " + msg); } catch { } return; }
        MessageBox.Show(this, msg, Lang.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    bool Confirm(string msg) => MessageBox.Show(this, msg, "Café", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    void RefreshTab(int i)
    {
        Run(() =>
        {
            if (tabs.TabPages[i].Controls.Count == 0) return;
            var tag = tabs.TabPages[i].Tag as string;
            switch (tag)
            {
                case "pos": LoadProducts(); RefreshCart(); break;
                case "stock": LoadStock(); break;
                case "products": LoadProdGrid(); break;
                case "sales": LoadSales(); break;
                case "expenses": LoadExpenses(); break;
                case "dashboard": LoadDash(); break;
                case "staff": LoadStaff(); break;
                case "audit": logGrid.DataSource = svc.Logs(user); Headers(logGrid, "num", "when", "user", "action", "detail"); break;
                case "settings": LoadSettings(); break;
            }
        });
    }

    void RefreshAll() { for (int i = 0; i < tabs.TabPages.Count; i++) RefreshTab(i); }

    // ---------- POS ----------
    Control BuildPos()
    {
        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 6 };
        DeferSplit(split, 700, 320);
        prodPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(4) };
        split.Panel1.Controls.Add(prodPanel);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

        cartGrid = MkGrid();
        cartGrid.Columns.Add("name", Lang.T("product"));
        cartGrid.Columns.Add("qty", Lang.T("qty"));
        cartGrid.Columns.Add("price", Lang.T("price"));
        cartGrid.Columns.Add("total", Lang.T("total"));
        cartGrid.Columns["qty"].Width = 50; cartGrid.Columns["price"].Width = 70; cartGrid.Columns["total"].Width = 80;
        cartGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        cartGrid.Columns["name"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

        var cartBar = Toolbar();
        var plus = MkBtn("+", 46); var minus = MkBtn("−", 46); var rm = MkBtn("remove", 90); var clr = MkBtn("clear", 100);
        plus.Click += (s, e) => Bump(1); minus.Click += (s, e) => Bump(-1);
        rm.Click += (s, e) => { if (cartGrid.SelectedRows.Count > 0) { cart.RemoveAt(cartGrid.SelectedRows[0].Index); RefreshCart(); } };
        clr.Click += (s, e) => { cart.Clear(); RefreshCart(); };
        cartBar.Controls.Add(plus); cartBar.Controls.Add(minus); cartBar.Controls.Add(rm); cartBar.Controls.Add(clr);

        var opts = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        methodBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        methodBox.Items.AddRange(new object[] { Lang.T("cash"), Lang.T("card"), Lang.T("wallet") }); methodBox.SelectedIndex = 0;
        orderBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
        orderBox.Items.AddRange(new object[] { Lang.T("dine_in"), Lang.T("takeaway"), Lang.T("delivery") }); orderBox.SelectedIndex = 0;
        discBox = new TextBox { Width = 70, Text = "0" };
        discBox.TextChanged += (s, e) => UpdateTotal();
        opts.Controls.Add(new Label { Text = Lang.T("payment"), AutoSize = true, Padding = new Padding(4, 8, 4, 0) });
        opts.Controls.Add(methodBox);
        opts.Controls.Add(new Label { Text = Lang.T("order_type"), AutoSize = true, Padding = new Padding(4, 8, 4, 0) });
        opts.Controls.Add(orderBox);
        opts.Controls.Add(new Label { Text = Lang.T("discount"), AutoSize = true, Padding = new Padding(4, 8, 4, 0) });
        opts.Controls.Add(discBox);

        totLbl = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 16F, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter, Text = "0" };
        var pay = new Button { Text = Lang.T("pay"), Dock = DockStyle.Fill, Font = new Font("Segoe UI", 14F, FontStyle.Bold), BackColor = Color.FromArgb(46, 125, 50), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        pay.Click += (s, e) => Pay();

        right.Controls.Add(cartGrid, 0, 0);
        right.Controls.Add(cartBar, 0, 1);
        right.Controls.Add(opts, 0, 2);
        right.Controls.Add(totLbl, 0, 3);
        right.Controls.Add(pay, 0, 4);
        split.Panel2.Controls.Add(right);
        return Wrap("pos", split);
    }

    Control Wrap(string tag, Control c)
    {
        // Tag lives on the TabPage; attach via a host panel so AddTab can stay generic.
        var host = new Panel { Dock = DockStyle.Fill, Tag = tag };
        c.Dock = DockStyle.Fill;
        host.Controls.Add(c);
        host.Tag = tag;
        return host;
    }

    void LoadProducts()
    {
        prodPanel.Controls.Clear();
        var dt = svc.Products(user);
        string cat = null;
        foreach (DataRow r in dt.Rows)
        {
            if (cat != Convert.ToString(r["category"]))
            {
                cat = Convert.ToString(r["category"]);
                if (!string.IsNullOrEmpty(cat))
                {
                    var h = new Label { Text = cat, AutoSize = true, Font = new Font("Segoe UI Semibold", 11F), ForeColor = Accent, Margin = new Padding(6, 12, 4, 2) };
                    prodPanel.Controls.Add(h);
                    prodPanel.SetFlowBreak(h, true);
                }
            }
            var b = new Button { Width = 152, Height = 68, Tag = r, Margin = new Padding(5), FlatStyle = FlatStyle.Flat, BackColor = Color.White, ForeColor = Ink, Font = new Font("Segoe UI Semibold", 9.5F) };
            b.FlatAppearance.BorderSize = 0;
            long can = r["can_make"] == DBNull.Value ? -1 : Convert.ToInt64(r["can_make"]);
            b.Text = r["name"] + "\n" + Fmt(Convert.ToDouble(r["price"])) + (can >= 0 ? " (" + can + ")" : "");
            if (can == 0) { b.Enabled = false; b.BackColor = Color.Gainsboro; }
            b.Click += (s, e) => AddToCart((DataRow)((Button)s).Tag);
            prodPanel.Controls.Add(b);
        }
    }

    void AddToCart(DataRow r)
    {
        long id = Convert.ToInt64(r["id"]);
        var line = cart.FirstOrDefault(c => c.Id == id);
        if (line != null) line.Qty++;
        else cart.Add(new CartLine { Id = id, Name = Convert.ToString(r["name"]), Price = Convert.ToDouble(r["price"]), Qty = 1 });
        RefreshCart();
    }

    void Bump(int d)
    {
        if (cartGrid.SelectedRows.Count == 0) return;
        var line = cart[cartGrid.SelectedRows[0].Index];
        line.Qty += d;
        if (line.Qty <= 0) cart.Remove(line);
        RefreshCart();
    }

    void RefreshCart()
    {
        cartGrid.Rows.Clear();
        foreach (var c in cart) cartGrid.Rows.Add(c.Name, c.Qty, Fmt(c.Price), Fmt(c.Price * c.Qty));
        UpdateTotal();
    }

    void UpdateTotal()
    {
        double sub = cart.Sum(c => c.Price * c.Qty);
        InputForm.Num(discBox?.Text ?? "0", out double disc);
        double taxPct = 0; double.TryParse(svc.Setting("tax_pct", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out taxPct);
        double total = Math.Max(0, sub - disc) * (1 + taxPct / 100.0);
        totLbl.Text = Lang.T("total") + ": " + Fmt(total) + " " + svc.Setting("currency", "");
    }

    void Pay()
    {
        if (cart.Count == 0) { MessageBox.Show(this, Lang.T("empty_cart")); return; }
        InputForm.Num(discBox.Text, out double disc);
        string method = new[] { "cash", "card", "wallet" }[methodBox.SelectedIndex];
        string orderType = new[] { "dine_in", "takeaway", "delivery" }[orderBox.SelectedIndex];
        var items = cart.Select(c => new SaleLine { ProductId = c.Id, Qty = c.Qty }).ToList();
        try
        {
            var res = svc.Sale(user, items, disc, method, orderType, false);
            AfterSale(res);
        }
        catch (CafeException ex) when (ex.Message.StartsWith("short:"))
        {
            if (Confirm(Lang.Err(ex.Message) + "\n" + Lang.T("force_q")))
            {
                try { AfterSale(svc.Sale(user, items, disc, method, orderType, true)); }
                catch (Exception ex2) { MessageBox.Show(this, ex2 is CafeException ? Lang.Err(ex2.Message) : ex2.Message, Lang.T("error")); }
            }
        }
        catch (CafeException ex) { MessageBox.Show(this, Lang.Err(ex.Message), Lang.T("error"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void AfterSale(SaleResult res)
    {
        cart.Clear(); discBox.Text = "0"; RefreshCart(); LoadProducts();
        MessageBox.Show(this, Lang.T("sale_done") + " " + res.Id + " — " + Fmt(res.Total) + " " + svc.Setting("currency", ""), "Café");
    }

    // ---------- Stock ----------
    Control BuildStock()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        var inB = MkBtn("stock_in", 130); var wasteB = MkBtn("waste", 100); var adjB = MkBtn("adjust", 110); var refB = MkBtn("refresh", 90);
        inB.Click += (s, e) => StockIn();
        wasteB.Click += (s, e) => StockOut("waste");
        adjB.Click += (s, e) => StockOut("adjust");
        refB.Click += (s, e) => Run(LoadStock);
        bar.Controls.Add(inB); bar.Controls.Add(wasteB); bar.Controls.Add(adjB); bar.Controls.Add(refB);
        ingGrid = MkGrid();
        if (user.IsAdmin)
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
            DeferSplit(split, 320);
            split.Panel1.Controls.Add(ingGrid);
            var grp = new GroupBox { Text = Lang.T("moves"), Dock = DockStyle.Fill };
            moveGrid = MkGrid();
            grp.Controls.Add(moveGrid);
            split.Panel2.Controls.Add(grp);
            host.Controls.Add(split, 0, 1);
        }
        else host.Controls.Add(ingGrid, 0, 1);
        host.Controls.Add(bar, 0, 0);
        return Wrap("stock", host);
    }

    void LoadStock()
    {
        ingGrid.DataSource = svc.Ingredients(user);
        if (ingGrid.Columns["id"] != null) ingGrid.Columns["id"].Visible = false;
        if (ingGrid.Columns["low"] != null) ingGrid.Columns["low"].Visible = false;
        Headers(ingGrid, "num", "ingredient", "unit", "in_stock", "cost", "min_stock", "spoon", "low", "days_left", "cups");
        if (ingGrid.Columns["cups"] != null) ingGrid.Columns["cups"].FillWeight = 170;
        foreach (DataGridViewRow row in ingGrid.Rows)
            if (row.Cells["low"]?.Value is bool b && b) row.DefaultCellStyle.BackColor = Color.MistyRose;
        if (moveGrid != null) { moveGrid.DataSource = svc.StockMoves(user); Headers(moveGrid, "num", "when", "ingredient", "unit", "qty", "kind", "cost_total", "user", "note"); }
    }

    void StockIn()
    {
        long id = SelId(ingGrid); if (id == 0) return;
        var v = InputForm.Ask(this, Lang.T("stock_in"),
            new Field("qty", Lang.T("qty"), "", "number"),
            new Field("cost", Lang.T("cost_total"), "0", "number"),
            new Field("note", Lang.T("note")));
        if (v == null) return;
        InputForm.Num(v["qty"], out double q); InputForm.Num(v["cost"], out double cst);
        Run(() => svc.StockIn(user, id, q, cst, v["note"]), LoadStock);
    }

    void StockOut(string kind)
    {
        long id = SelId(ingGrid); if (id == 0) return;
        var v = InputForm.Ask(this, Lang.T(kind),
            new Field("qty", Lang.T("qty"), "", "number"),
            new Field("note", Lang.T("note")));
        if (v == null) return;
        InputForm.Num(v["qty"], out double q);
        Run(() => svc.StockOut(user, id, q, kind, v["note"]), LoadStock);
    }

    // ---------- Products ----------
    Control BuildProducts()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        var addP = MkBtn("add", 110); var editP = MkBtn("edit", 110); var delP = MkBtn("delete", 110);
        var addI = new Button { Text = Lang.T("ingredient") + " +", Width = 120, Height = 32, Margin = new Padding(12, 2, 4, 2) };
        addP.Click += (s, e) => EditProduct(0);
        editP.Click += (s, e) => { long id = SelId(prodGrid); if (id > 0) EditProduct(id); };
        delP.Click += (s, e) => { long id = SelId(prodGrid); if (id > 0 && Confirm(Lang.T("confirm_delete"))) Run(() => svc.DeleteProduct(user, id), LoadProdGrid); };
        addI.Click += (s, e) => EditIngredient(0);
        bar.Controls.Add(addP); bar.Controls.Add(editP); bar.Controls.Add(delP); bar.Controls.Add(addI);
        prodGrid = MkGrid();
        host.Controls.Add(bar, 0, 0); host.Controls.Add(prodGrid, 0, 1);
        return Wrap("products", host);
    }

    void LoadProdGrid()
    {
        prodGrid.DataSource = svc.Products(user);
        if (prodGrid.Columns["id"] != null) prodGrid.Columns["id"].Visible = false;
        Headers(prodGrid, "product", "category", "price", "can_make", "cost", "recipe");
    }

    void EditProduct(long id)
    {
        string nm = "", cat = "", pr = "0";
        List<RecipeLine> recipe = new();
        if (id > 0)
        {
            var dt = (DataTable)prodGrid.DataSource;
            foreach (DataRow r in dt.Rows) if (Convert.ToInt64(r["id"]) == id) { nm = Convert.ToString(r["name"]); cat = Convert.ToString(r["category"]); pr = Fmt(Convert.ToDouble(r["price"])); break; }
            recipe = svc.RecipeOf(user, id);
        }
        var v = InputForm.Ask(this, id > 0 ? Lang.T("edit") : Lang.T("add"),
            new Field("name", Lang.T("name"), nm),
            new Field("cat", Lang.T("category"), cat),
            new Field("price", Lang.T("price"), pr, "number"));
        if (v == null) return;
        long pid = id;
        Run(() =>
        {
            InputForm.Num(v["price"], out double price);
            pid = svc.SaveProduct(user, id, v["name"], v["cat"], price, recipe);
        });
        if (pid == 0) return;
        using var ed = new RecipeEditor(svc, user, pid);
        if (ed.ShowDialog(this) == DialogResult.OK)
            Run(() => svc.SaveProduct(user, pid, v["name"], v["cat"], InputForm.Num(v["price"], out double p2) ? p2 : 0, ed.Lines), LoadProdGrid);
        else LoadProdGrid();
    }

    void EditIngredient(long id)
    {
        var v = InputForm.Ask(this, Lang.T("ingredient"),
            new Field("name", Lang.T("name")),
            new Field("unit", Lang.T("unit"), "جم"),
            new Field("cost", Lang.T("cost"), "0", "number"),
            new Field("min", Lang.T("min_stock"), "0", "number"),
            new Field("spoon", Lang.T("spoon"), "0", "number"));
        if (v == null) return;
        Run(() =>
        {
            InputForm.Num(v["cost"], out double c); InputForm.Num(v["min"], out double m); InputForm.Num(v["spoon"], out double sp);
            svc.SaveIngredient(user, id, v["name"], v["unit"], c, m, sp);
        }, LoadProdGrid);
    }

    // ---------- Sales ----------
    Control BuildSales()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        var refB = MkBtn("refresh", 90);
        refB.Click += (s, e) => Run(LoadSales);
        bar.Controls.Add(refB);
        if (user.IsAdmin)
        {
            var voidB = MkBtn("void_sale", 120);
            voidB.Click += (s, e) =>
            {
                long id = SelId(salesGrid);
                if (id > 0 && Confirm(Lang.T("confirm_void"))) Run(() => svc.VoidSale(user, id), LoadSales);
            };
            bar.Controls.Add(voidB);
        }
        var openB = MkBtn("open_drawer", 110); var closeB = MkBtn("close_drawer", 110);
        openB.Click += (s, e) => Drawer("open");
        closeB.Click += (s, e) => Drawer("close");
        bar.Controls.Add(openB); bar.Controls.Add(closeB);
        salesGrid = MkGrid();
        host.Controls.Add(bar, 0, 0); host.Controls.Add(salesGrid, 0, 1);
        return Wrap("sales", host);
    }

    void Drawer(string kind)
    {
        var v = InputForm.Ask(this, Lang.T(kind == "open" ? "open_drawer" : "close_drawer"), new Field("amount", Lang.T("amount"), "0", "number"));
        if (v == null) return;
        InputForm.Num(v["amount"], out double a);
        Run(() => svc.SetDrawer(user, kind, a), () => MessageBox.Show(this, Lang.T("drawer_set"), "Café"));
    }

    void LoadSales()
    {
        salesGrid.DataSource = svc.Sales(user);
        var keys = user.IsAdmin
            ? new[] { "num", "when", "user", "method", "order_type", "subtotal", "discount", "tax", "total", "cogs", "status" }
            : new[] { "num", "when", "user", "method", "order_type", "subtotal", "discount", "tax", "total", "status" };
        Headers(salesGrid, keys);
        if (salesGrid.Columns["ts"] != null) salesGrid.Columns["ts"].FillWeight = 150;
    }

    // ---------- Expenses ----------
    Control BuildExpenses()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        expFrom = new DateTimePicker { Width = 110, Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = DateTime.Today.AddDays(-30) };
        expTo = new DateTimePicker { Width = 110, Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = DateTime.Today };
        var go = MkBtn("refresh", 90); go.Click += (s, e) => Run(LoadExpenses);
        var addB = MkBtn("add_expense", 130);
        addB.Click += (s, e) =>
        {
            var v = InputForm.Ask(this, Lang.T("add_expense"),
                new Field("cat", Lang.T("category")), new Field("amount", Lang.T("amount"), "", "number"), new Field("note", Lang.T("note")));
            if (v == null) return;
            InputForm.Num(v["amount"], out double a);
            Run(() => svc.AddExpense(user, v["cat"], a, v["note"]), LoadExpenses);
        };
        var delB = MkBtn("delete", 90);
        delB.Click += (s, e) => { long id = SelId(expGrid); if (id > 0 && Confirm(Lang.T("confirm_delete"))) Run(() => svc.DeleteExpense(user, id), LoadExpenses); };
        bar.Controls.Add(expFrom); bar.Controls.Add(expTo); bar.Controls.Add(go); bar.Controls.Add(addB); bar.Controls.Add(delB);
        expGrid = MkGrid();
        host.Controls.Add(bar, 0, 0); host.Controls.Add(expGrid, 0, 1);
        return Wrap("expenses", host);
    }

    void LoadExpenses()
    {
        expGrid.DataSource = svc.Expenses(user, expFrom.Value, expTo.Value);
        Headers(expGrid, "num", "when", "category", "amount", "note", "user");
    }

    // ---------- Dashboard ----------
    Control BuildDashboard()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        dashFrom = new DateTimePicker { Width = 110, Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = DateTime.Today.AddDays(-30) };
        dashTo = new DateTimePicker { Width = 110, Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = DateTime.Today };
        var go = MkBtn("refresh", 90); go.Click += (s, e) => Run(LoadDash);
        var csv = MkBtn("export_csv", 110);
        csv.Click += (s, e) => ExportCsv();
        bar.Controls.Add(dashFrom); bar.Controls.Add(dashTo); bar.Controls.Add(go); bar.Controls.Add(csv);

        cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 1 };
        for (int i = 0; i < 7; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7));

        var grids = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        grids.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); grids.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grids.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); grids.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        topGrid = MkGrid(); dailyGrid = MkGrid(); methodGrid = MkGrid(); lowGrid = MkGrid();
        grids.Controls.Add(Group(Lang.T("top_products"), topGrid), 0, 0);
        grids.Controls.Add(Group(Lang.T("daily"), dailyGrid), 1, 0);
        grids.Controls.Add(Group(Lang.T("by_method"), methodGrid), 0, 1);
        grids.Controls.Add(Group(Lang.T("low_stock"), lowGrid), 1, 1);

        host.Controls.Add(bar, 0, 0); host.Controls.Add(cards, 0, 1); host.Controls.Add(grids, 0, 2);
        return Wrap("dashboard", host);
    }

    static GroupBox Group(string title, Control c)
    {
        var g = new GroupBox { Text = title, Dock = DockStyle.Fill };
        c.Dock = DockStyle.Fill;
        g.Controls.Add(c);
        return g;
    }

    Report lastReport;

    void LoadDash()
    {
        lastReport = svc.GetReport(user, dashFrom.Value, dashTo.Value);
        cards.Controls.Clear();
        void Card(string label, string val, Color? col = null)
        {
            var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(4), BackColor = col ?? Color.White, BorderStyle = BorderStyle.FixedSingle };
            var l = new Label { Text = label, Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray };
            var v = new Label { Text = val, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 13F, FontStyle.Bold) };
            p.Controls.Add(v); p.Controls.Add(l);
            cards.Controls.Add(p);
        }
        Card(Lang.T("revenue"), Fmt(lastReport.Revenue));
        Card(Lang.T("gross"), Fmt(lastReport.Gross));
        Card(Lang.T("net"), Fmt(lastReport.Net), lastReport.Net < 0 ? Color.MistyRose : Color.Honeydew);
        Card(Lang.T("expenses_l"), Fmt(lastReport.Expenses + lastReport.Waste));
        Card(Lang.T("sales_count"), lastReport.SalesCount.ToString(CultureInfo.InvariantCulture));
        Card(Lang.T("avg_ticket"), Fmt(lastReport.AvgTicket));
        Card(Lang.T("stock_value"), Fmt(lastReport.StockValue));
        topGrid.DataSource = lastReport.Top; Headers(topGrid, "product", "qty", "revenue", "gross");
        dailyGrid.DataSource = lastReport.Daily; Headers(dailyGrid, "when", "revenue", "gross");
        methodGrid.DataSource = lastReport.ByMethod; Headers(methodGrid, "method", "qty", "total");
        lowGrid.DataSource = lastReport.Low; Headers(lowGrid, "ingredient", "unit", "in_stock", "min_stock");
    }

    void ExportCsv()
    {
        if (lastReport == null) return;
        using var dlg = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "cafe-report.csv" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var sb = new StringBuilder();
        sb.AppendLine("metric,value");
        sb.AppendLine("revenue," + Fmt(lastReport.Revenue));
        sb.AppendLine("cogs," + Fmt(lastReport.Cogs));
        sb.AppendLine("gross," + Fmt(lastReport.Gross));
        sb.AppendLine("expenses," + Fmt(lastReport.Expenses));
        sb.AppendLine("waste," + Fmt(lastReport.Waste));
        sb.AppendLine("net," + Fmt(lastReport.Net));
        sb.AppendLine();
        sb.AppendLine(CafeService.ToCsv(lastReport.Top));
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
        MessageBox.Show(this, Lang.T("saved"), "Café");
    }

    // ---------- Staff ----------
    Control BuildStaff()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        var addB = MkBtn("add_user", 120); var editB = MkBtn("edit", 90);
        shFrom = new DateTimePicker { Width = 110, Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = DateTime.Today.AddDays(-30) };
        shTo = new DateTimePicker { Width = 110, Format = DateTimePickerFormat.Custom, CustomFormat = "dd/MM/yyyy", Value = DateTime.Today };
        var go = MkBtn("refresh", 90); go.Click += (s, e) => Run(LoadStaff);
        addB.Click += (s, e) => EditUser(0);
        editB.Click += (s, e) => { long id = SelId(usersGrid); if (id > 0) EditUser(id); };
        bar.Controls.Add(addB); bar.Controls.Add(editB); bar.Controls.Add(shFrom); bar.Controls.Add(shTo); bar.Controls.Add(go);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6 };
        DeferSplit(split, 260);
        usersGrid = MkGrid(); shiftsGrid = MkGrid();
        split.Panel1.Controls.Add(usersGrid);
        split.Panel2.Controls.Add(Group(Lang.T("shifts"), shiftsGrid));
        host.Controls.Add(bar, 0, 0); host.Controls.Add(split, 0, 1);
        return Wrap("staff", host);
    }

    void LoadStaff()
    {
        usersGrid.DataSource = svc.Users(user);
        if (usersGrid.Columns["id"] != null) usersGrid.Columns["id"].Visible = false;
        Headers(usersGrid, "username", "username", "name", "role", "active");
        shiftsGrid.DataSource = svc.Shifts(user, shFrom.Value, shTo.Value);
        Headers(shiftsGrid, "num", "user", "name", "role", "start", "end", "minutes", "actions", "sales_count", "sales_total", "open_drawer", "close_drawer", "total", "drawer_diff");
    }

    void EditUser(long id)
    {
        string un = "", nm = "", role = Lang.T("cashier"), act = Lang.T("yes");
        if (id > 0)
        {
            var dt = (DataTable)usersGrid.DataSource;
            foreach (DataRow r in dt.Rows)
                if (Convert.ToInt64(r["id"]) == id)
                {
                    un = Convert.ToString(r["username"]); nm = Convert.ToString(r["name"]);
                    role = Convert.ToString(r["role"]) == "admin" ? Lang.T("admin") : Lang.T("cashier");
                    act = Convert.ToInt64(r["active"]) == 1 ? Lang.T("yes") : Lang.T("no");
                    break;
                }
        }
        var fields = new List<Field>();
        if (id == 0) fields.Add(new Field("username", Lang.T("username_hint"), un));
        fields.Add(new Field("name", Lang.T("name"), nm));
        fields.Add(new Field("role", Lang.T("role"), role, "combo", Lang.T("admin"), Lang.T("cashier")));
        fields.Add(new Field("active", Lang.T("active"), act, "combo", Lang.T("yes"), Lang.T("no")));
        fields.Add(new Field("pw", Lang.T("new_password"), "", "password"));
        var v = InputForm.Ask(this, id > 0 ? Lang.T("edit") : Lang.T("add_user"), fields.ToArray());
        if (v == null) return;
        Run(() => svc.SaveUser(user, id, v.ContainsKey("username") ? v["username"] : "", v["name"],
            v["role"] == Lang.T("admin") ? "admin" : "cashier", v["active"] == Lang.T("yes"), v["pw"]), LoadStaff);
    }

    // ---------- Audit ----------
    Control BuildAudit()
    {
        var host = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        host.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        host.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var bar = Toolbar();
        var refB = MkBtn("refresh", 90); refB.Click += (s, e) => Run(() => { logGrid.DataSource = svc.Logs(user); });
        bar.Controls.Add(refB);
        logGrid = MkGrid();
        host.Controls.Add(bar, 0, 0); host.Controls.Add(logGrid, 0, 1);
        return Wrap("audit", host);
    }

    // ---------- Settings ----------
    Control BuildSettings()
    {
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var lay = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(12) };
        lay.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        lay.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320));

        var s = svc.Settings();
        setName = new TextBox { Text = s.TryGetValue("cafe_name", out var cn) ? cn : "Café", Width = 300 };
        setCurrency = new TextBox { Text = s.TryGetValue("currency", out var cu) ? cu : "EGP", Width = 300 };
        setTax = new TextBox { Text = s.TryGetValue("tax_pct", out var tx) ? tx : "0", Width = 300 };
        setLang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        setLang.Items.AddRange(new object[] { Lang.T("arabic"), Lang.T("english") });
        setLang.SelectedIndex = Lang.IsAr ? 0 : 1;

        void Row(string key, Control c)
        {
            lay.Controls.Add(new Label { Text = Lang.T(key), AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
            lay.Controls.Add(c);
        }
        Row("cafe_name", setName); Row("currency", setCurrency); Row("tax_pct", setTax); Row("language", setLang);

        var saveB = MkBtn("save_settings", 150);
        saveB.Click += (s2, e) => Run(() =>
        {
            svc.SaveSettings(user, new Dictionary<string, string> { ["cafe_name"] = setName.Text, ["currency"] = setCurrency.Text, ["tax_pct"] = setTax.Text, ["lang"] = setLang.SelectedIndex == 0 ? "ar" : "en" });
            bool nowAr = setLang.SelectedIndex == 0;
            if (nowAr != Lang.IsAr) { Lang.IsAr = nowAr; Build(); return; }
            Text = svc.Setting("cafe_name", "Café") + "  •  " + user.Name;
            MessageBox.Show(this, Lang.T("saved"), "Café");
        });
        var pwB = MkBtn("change_password", 170);
        pwB.Click += (s2, e) =>
        {
            var v = InputForm.Ask(this, Lang.T("change_password"),
                new Field("old", Lang.T("old_password"), "", "password"),
                new Field("new", Lang.T("new_password"), "", "password"));
            if (v == null) return;
            Run(() => svc.ChangePassword(user, v["old"], v["new"]), () => MessageBox.Show(this, Lang.T("saved"), "Café"));
        };
        var bkB = MkBtn("backup", 150);
        bkB.Click += (s2, e) =>
        {
            using var dlg = new SaveFileDialog { Filter = "SQLite|*.db", FileName = "cafe-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".db" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            Run(() => svc.Db.BackupTo(dlg.FileName), () => MessageBox.Show(this, Lang.T("backup_done"), "Café"));
        };
        var btnRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        btnRow.Controls.Add(saveB); btnRow.Controls.Add(pwB); btnRow.Controls.Add(bkB);
        lay.Controls.Add(new Label()); lay.Controls.Add(btnRow);

        // phone sync card
        var syncBox = new GroupBox { Text = Lang.T("phone_sync"), Width = 540, Height = 210, Padding = new Padding(10) };
        syncState = new Label { Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI", 10F, FontStyle.Bold) };
        syncLast = new Label { Dock = DockStyle.Top, Height = 24 };
        syncBackup = new Label { Dock = DockStyle.Top, Height = 24 };
        syncPending = new Label { Dock = DockStyle.Top, Height = 24 };
        syncErr = new Label { Dock = DockStyle.Top, Height = 26, ForeColor = Color.Firebrick };
        var syncBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.LeftToRight };
        var setPw = MkBtn("set_sync_password", 200);
        setPw.Click += (s2, e) =>
        {
            var v = InputForm.Ask(this, Lang.T("set_sync_password"), new Field("pw", Lang.T("password"), "", "password"));
            if (v == null || v["pw"].Length == 0) return;
            Run(() => { svc.SetPrivate(user, "sync_pw", v["pw"]); sync.Poke(); UpdateSyncCard(); });
        };
        var nowB = MkBtn("sync_now", 130);
        nowB.Click += (s2, e) => { sync.Poke(); UpdateSyncCard(); };
        syncBar.Controls.Add(setPw); syncBar.Controls.Add(nowB);
        var syncInner = new Panel { Dock = DockStyle.Fill };
        syncInner.Controls.Add(syncErr); syncInner.Controls.Add(syncPending); syncInner.Controls.Add(syncBackup);
        syncInner.Controls.Add(syncLast); syncInner.Controls.Add(syncState);
        syncBox.Controls.Add(syncInner); syncBox.Controls.Add(syncBar);
        lay.Controls.Add(new Label()); lay.Controls.Add(syncBox);

        scroll.Controls.Add(lay);
        UpdateSyncCard();
        return Wrap("settings", scroll);
    }

    void LoadSettings()
    {
        UpdateTotal();
        UpdateSyncCard();
    }

    void UpdateSyncCard()
    {
        if (syncState == null || syncState.IsDisposed) return;
        var st = sync.Status;
        bool configured = svc.Private("sync_pw", "").Length > 0;
        if (!configured)
        {
            syncState.Text = Lang.T("not_configured");
            syncState.ForeColor = Color.DimGray;
        }
        else if (st.AuthError)
        {
            syncState.Text = Lang.T("wrong_sync_password");
            syncState.ForeColor = Color.Firebrick;
        }
        else
        {
            syncState.Text = st.Online == true ? Lang.T("online") : Lang.T("offline");
            syncState.ForeColor = st.Online == true ? Color.ForestGreen : Color.Firebrick;
        }
        string Ts(string iso) => string.IsNullOrEmpty(iso) ? "—" : iso;
        syncLast.Text = Lang.T("last_sync") + ": " + Ts(st.LastOk);
        syncBackup.Text = Lang.T("last_backup") + ": " + Ts(st.LastBackup);
        syncPending.Text = Lang.T("pending") + ": " + st.Pending.ToString(CultureInfo.InvariantCulture);
        syncErr.Text = st.AuthError || st.Online != false || string.IsNullOrEmpty(st.LastError) ? "" : st.LastError;
    }
}
