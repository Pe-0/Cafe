using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Cafe.Core;

public class CafeException : Exception { public CafeException(string code) : base(code) { } }

public sealed class User
{
    public long Id; public string Username; public string Name; public string Role; public long Shift;
    public bool IsAdmin => Role == "admin";
}

public sealed class SaleLine { public long ProductId; public int Qty; }
public sealed class SaleResult { public long Id; public double Subtotal, Discount, Tax, Total; }
public sealed class RecipeLine { public long IngredientId; public double Qty; }

public sealed class Report
{
    public int SalesCount; public double Revenue, Cogs, Gross, Expenses, Waste, Net, Discounts, Tax, StockBought, PaidOut, StockValue, AvgTicket;
    public int VoidCount; public double VoidTotal;
    public DataTable ByMethod, ByUser, Top, Daily, Low;
}

/// <summary>All business rules. Roles are enforced here, not in the UI.</summary>
public sealed class CafeService
{
    public readonly Db Db;
    static readonly Dictionary<string, (int n, DateTime t)> Fails = new();

    public CafeService(Db db, bool seedDemo = true)
    {
        Db = db;
        lock (Db.Gate)
        {
            using var c = Db.Open();
            if (Cafe.Core.Db.Scalar<long>(c, null, "SELECT COUNT(*) FROM users") == 0)
            {
                using var t = c.BeginTransaction();
                AddUser(c, t, "admin", "Manager", "admin", "admin123");
                AddUser(c, t, "cashier", "Cashier", "cashier", "cashier123");
                foreach (var kv in new[] { ("cafe_name", "Café"), ("currency", "EGP"), ("tax_pct", "0"), ("lang", "ar") })
                    Cafe.Core.Db.Exec(c, t, "INSERT OR REPLACE INTO settings VALUES(?,?)", kv.Item1, kv.Item2);
                if (seedDemo) Seed(c, t);
                Log(c, t, "system", "init", "database created");
                t.Commit();
            }
        }
    }

    // ---------- helpers ----------
    public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    static string HashPw(string pw, string salt) =>
        Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pw), Convert.FromHexString(salt), 120000, HashAlgorithmName.SHA256, 32)).ToLowerInvariant();
    static string NewSalt() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    static void Log(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction t, string user, string action, string detail = "") =>
        Cafe.Core.Db.Exec(c, t, "INSERT INTO logs(ts,user,action,detail) VALUES(?,?,?,?)", Now(), user, action, detail);
    static void AddUser(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction t, string username, string name, string role, string pw)
    {
        var salt = NewSalt();
        Cafe.Core.Db.Exec(c, t, "INSERT INTO users(username,name,role,salt,pw) VALUES(?,?,?,?,?)", username, name, role, salt, HashPw(pw, salt));
    }
    static void NeedAdmin(User u) { if (u == null || !u.IsAdmin) throw new CafeException("forbidden"); }
    static double Clean(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 0 : v;

    T Run<T>(Func<Microsoft.Data.Sqlite.SqliteConnection, Microsoft.Data.Sqlite.SqliteTransaction, T> f)
    {
        lock (Db.Gate)
        {
            using var c = Db.Open();
            using var t = c.BeginTransaction();
            var r = f(c, t);
            t.Commit();
            return r;
        }
    }

    void Seed(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction t)
    {
        var ing = new (string n, string u, double s, double cost, double min, double spoon)[]
        {
            ("Tea (loose)", "g", 5000, 0.30, 1000, 3), ("Sugar", "g", 20000, 0.04, 3000, 12), ("Milk", "ml", 10000, 0.03, 2000, 0),
            ("Coffee beans", "g", 3000, 0.60, 500, 8), ("Mint", "g", 500, 0.10, 100, 0), ("Paper cup", "pcs", 300, 1.0, 50, 0)
        };
        var ids = new Dictionary<string, long>();
        foreach (var i in ing)
            ids[i.n] = Cafe.Core.Db.Insert(c, t, "INSERT INTO ingredients(name,unit,stock,cost,min_stock,spoon) VALUES(?,?,?,?,?,?)", i.n, i.u, i.s, i.cost, i.min, i.spoon);
        var prods = new (string n, string cat, double price, (string, double)[] rec)[]
        {
            ("Tea", "Hot drinks", 15, new[] { ("Tea (loose)", 3.0), ("Sugar", 12.0) }),
            ("Tea with mint", "Hot drinks", 20, new[] { ("Tea (loose)", 3.0), ("Sugar", 12.0), ("Mint", 2.0) }),
            ("Tea with milk", "Hot drinks", 22, new[] { ("Tea (loose)", 3.0), ("Sugar", 12.0), ("Milk", 80.0) }),
            ("Coffee", "Hot drinks", 25, new[] { ("Coffee beans", 8.0), ("Sugar", 6.0) }),
            ("Takeaway tea", "Takeaway", 18, new[] { ("Tea (loose)", 3.0), ("Sugar", 12.0), ("Paper cup", 1.0) }),
        };
        foreach (var p in prods)
        {
            long pid = Cafe.Core.Db.Insert(c, t, "INSERT INTO products(name,category,price) VALUES(?,?,?)", p.n, p.cat, p.price);
            foreach (var (iname, q) in p.rec)
                Cafe.Core.Db.Exec(c, t, "INSERT INTO recipe VALUES(?,?,?)", pid, ids[iname], q);
        }
    }

    // ---------- settings ----------
    public Dictionary<string, string> Settings()
    {
        lock (Db.Gate)
        {
            using var c = Db.Open();
            var d = new Dictionary<string, string>();
            foreach (var r in Cafe.Core.Db.Rows(c, null, "SELECT k,v FROM settings WHERE substr(k,1,5)<>'sync_'")) d[r.S("k")] = r.S("v");
            return d;
        }
    }
    public string Setting(string k, string def = "") { var s = Settings(); return s.TryGetValue(k, out var v) ? v : def; }
    public void SaveSettings(User u, Dictionary<string, string> kv)
    {
        NeedAdmin(u);
        Run((c, t) =>
        {
            foreach (var k in new[] { "cafe_name", "currency", "tax_pct", "lang" })
                if (kv.TryGetValue(k, out var v)) Cafe.Core.Db.Exec(c, t, "INSERT OR REPLACE INTO settings VALUES(?,?)", k, v);
            Log(c, t, u.Username, "settings", string.Join(",", kv.Keys));
            return 0;
        });
    }
    /// <summary>Private values (sync account), never returned by Settings().</summary>
    public string Private(string k, string def = "")
    {
        lock (Db.Gate) { using var c = Db.Open(); var r = Cafe.Core.Db.One(c, null, "SELECT v FROM settings WHERE k=?", k); return r == null ? def : r.S("v"); }
    }
    public void SetPrivate(User u, string k, string v)
    {
        NeedAdmin(u);
        if (!k.StartsWith("sync_")) throw new CafeException("bad_input");
        Run((c, t) => { Cafe.Core.Db.Exec(c, t, "INSERT OR REPLACE INTO settings VALUES(?,?)", k, v); Log(c, t, u.Username, "sync_settings", k); return 0; });
    }
    public void DeletePrivate(string k) => Run((c, t) => { Cafe.Core.Db.Exec(c, t, "DELETE FROM settings WHERE k=?", k); return 0; });

    // ---------- login ----------
    public User Login(string username, string password)
    {
        username = (username ?? "").Trim().ToLowerInvariant();
        lock (Fails)
        {
            if (Fails.TryGetValue(username, out var f) && f.n >= 5 && (DateTime.Now - f.t).TotalSeconds < 60) throw new CafeException("too_many");
        }
        var u = Run((c, t) =>
        {
            var r = Cafe.Core.Db.One(c, t, "SELECT * FROM users WHERE username=? AND active=1", username);
            if (r == null || HashPw(password ?? "", r.S("salt")) != r.S("pw"))
            {
                Log(c, t, string.IsNullOrEmpty(username) ? "?" : username, "login_failed");
                return null;
            }
            Log(c, t, username, "login");
            long sh = Cafe.Core.Db.Insert(c, t, "INSERT INTO shifts(user,name,role,start,last) VALUES(?,?,?,?,?)", username, r.S("name"), r.S("role"), Now(), Now());
            return new User { Id = r.L("id"), Username = username, Name = r.S("name"), Role = r.S("role"), Shift = sh };
        });
        lock (Fails)
        {
            if (u == null) { Fails.TryGetValue(username, out var f); Fails[username] = (f.n + 1, DateTime.Now); throw new CafeException("bad_login"); }
            Fails.Remove(username);
        }
        return u;
    }
    public void Logout(User u)
    {
        if (u == null) return;
        Run((c, t) => { Log(c, t, u.Username, "logout"); Cafe.Core.Db.Exec(c, t, "UPDATE shifts SET end=?, last=? WHERE id=?", Now(), Now(), u.Shift); return 0; });
    }
    public void Touch(User u)
    {
        if (u == null) return;
        Run((c, t) => { Cafe.Core.Db.Exec(c, t, "UPDATE shifts SET last=? WHERE id=?", Now(), u.Shift); return 0; });
    }

    // ---------- products and ingredients ----------
    static double ProductCost(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction t, long pid) =>
        Clean(Cafe.Core.Db.Scalar<double>(c, t, "SELECT SUM(r.qty*i.cost) FROM recipe r JOIN ingredients i ON i.id=r.ingredient_id WHERE r.product_id=?", pid));

    /// <summary>Menu for the POS. Cost and recipe columns only for the manager.</summary>
    public DataTable Products(User u) => Run((c, t) =>
    {
        var dt = new DataTable();
        dt.Columns.Add("id", typeof(long)); dt.Columns.Add("name"); dt.Columns.Add("category"); dt.Columns.Add("price", typeof(double));
        dt.Columns.Add("can_make", typeof(long));
        if (u.IsAdmin) { dt.Columns.Add("cost", typeof(double)); dt.Columns.Add("recipe"); }
        foreach (var p in Cafe.Core.Db.Rows(c, t, "SELECT * FROM products WHERE active=1 ORDER BY category,name"))
        {
            var rec = Cafe.Core.Db.Rows(c, t, "SELECT r.qty,i.name,i.unit,i.stock,i.cost FROM recipe r JOIN ingredients i ON i.id=r.ingredient_id WHERE r.product_id=?", p.L("id"));
            long can = -1;
            foreach (var r in rec) if (r.D("qty") > 0) { long k = (long)Math.Floor(r.D("stock") / r.D("qty")); if (can < 0 || k < can) can = k; }
            var row = dt.NewRow();
            row["id"] = p.L("id"); row["name"] = p.S("name"); row["category"] = p.S("category"); row["price"] = p.D("price"); row["can_make"] = can;
            if (u.IsAdmin)
            {
                double cost = 0; var parts = new List<string>();
                foreach (var r in rec) { cost += r.D("qty") * r.D("cost"); parts.Add(r.S("name") + " " + r.D("qty").ToString("0.##", CultureInfo.InvariantCulture) + r.S("unit")); }
                row["cost"] = cost; row["recipe"] = string.Join(", ", parts);
            }
            dt.Rows.Add(row);
        }
        return dt;
    });

    public List<RecipeLine> RecipeOf(User u, long productId)
    {
        NeedAdmin(u);
        return Run((c, t) => Cafe.Core.Db.Rows(c, t, "SELECT ingredient_id,qty FROM recipe WHERE product_id=?", productId)
            .Select(r => new RecipeLine { IngredientId = r.L("ingredient_id"), Qty = r.D("qty") }).ToList());
    }

    public long SaveProduct(User u, long id, string name, string category, double price, List<RecipeLine> recipe)
    {
        NeedAdmin(u);
        name = (name ?? "").Trim();
        if (name.Length == 0 || price < 0 || double.IsNaN(price)) throw new CafeException("name_price");
        return Run((c, t) =>
        {
            long pid = id;
            if (id > 0)
            {
                Cafe.Core.Db.Exec(c, t, "UPDATE products SET name=?,category=?,price=? WHERE id=?", name, string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(), price, id);
                Cafe.Core.Db.Exec(c, t, "DELETE FROM recipe WHERE product_id=?", id);
            }
            else pid = Cafe.Core.Db.Insert(c, t, "INSERT INTO products(name,category,price) VALUES(?,?,?)", name, string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(), price);
            foreach (var r in recipe ?? new List<RecipeLine>())
                if (r.Qty > 0) Cafe.Core.Db.Exec(c, t, "INSERT INTO recipe VALUES(?,?,?)", pid, r.IngredientId, r.Qty);
            Log(c, t, u.Username, "product_save", name + " price=" + price.ToString(CultureInfo.InvariantCulture));
            return pid;
        });
    }
    public void DeleteProduct(User u, long id)
    {
        NeedAdmin(u);
        Run((c, t) => { Cafe.Core.Db.Exec(c, t, "UPDATE products SET active=0 WHERE id=?", id); Log(c, t, u.Username, "product_delete", id.ToString()); return 0; });
    }

    /// <summary>Stock list with cups-left and days-left estimates. Cost only for the manager.</summary>
    public DataTable Ingredients(User u) => Run((c, t) =>
    {
        var dt = new DataTable();
        dt.Columns.Add("id", typeof(long)); dt.Columns.Add("name"); dt.Columns.Add("unit"); dt.Columns.Add("stock", typeof(double));
        if (u.IsAdmin) dt.Columns.Add("cost", typeof(double));
        dt.Columns.Add("min_stock", typeof(double)); dt.Columns.Add("spoon", typeof(double)); dt.Columns.Add("low", typeof(bool));
        dt.Columns.Add("days_left", typeof(double)); dt.Columns.Add("cups");
        var since = DateTime.Now.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var used7 = Cafe.Core.Db.Rows(c, t, "SELECT ingredient_id i, SUM(qty) q FROM stock_moves WHERE kind='sale' AND ts>=? GROUP BY ingredient_id", since)
            .ToDictionary(r => r.L("i"), r => -r.D("q"));
        var use = Cafe.Core.Db.Rows(c, t, "SELECT r.ingredient_id i, r.qty q, p.name pn FROM recipe r JOIN products p ON p.id=r.product_id WHERE p.active=1");
        foreach (var r in Cafe.Core.Db.Rows(c, t, "SELECT * FROM ingredients WHERE active=1 ORDER BY name"))
        {
            long id = r.L("id");
            var row = dt.NewRow();
            row["id"] = id; row["name"] = r.S("name"); row["unit"] = r.S("unit"); row["stock"] = r.D("stock");
            if (u.IsAdmin) row["cost"] = r.D("cost");
            row["min_stock"] = r.D("min_stock"); row["spoon"] = r.D("spoon"); row["low"] = r.D("stock") <= r.D("min_stock");
            double daily = (used7.TryGetValue(id, out var q7) ? q7 : 0) / 7.0;
            row["days_left"] = daily > 0 ? Math.Round(r.D("stock") / daily, 1) : DBNull.Value;
            row["cups"] = string.Join(" | ", use.Where(x => x.L("i") == id && x.D("q") > 0)
                .Select(x => x.S("pn") + ": " + Math.Floor(r.D("stock") / x.D("q")).ToString("0", CultureInfo.InvariantCulture)));
            dt.Rows.Add(row);
        }
        return dt;
    });

    public void SaveIngredient(User u, long id, string name, string unit, double cost, double minStock, double spoon)
    {
        NeedAdmin(u);
        name = (name ?? "").Trim();
        if (name.Length == 0 || (unit != "g" && unit != "ml" && unit != "pcs")) throw new CafeException("bad_input");
        Run((c, t) =>
        {
            try
            {
                if (id > 0) Cafe.Core.Db.Exec(c, t, "UPDATE ingredients SET name=?,unit=?,cost=?,min_stock=?,spoon=? WHERE id=?", name, unit, cost, minStock, spoon, id);
                else Cafe.Core.Db.Exec(c, t, "INSERT INTO ingredients(name,unit,cost,min_stock,spoon,stock) VALUES(?,?,?,?,?,0)", name, unit, cost, minStock, spoon);
            }
            catch (Microsoft.Data.Sqlite.SqliteException) { throw new CafeException("exists"); }
            Log(c, t, u.Username, "ingredient_save", name);
            return 0;
        });
    }
    public void DeleteIngredient(User u, long id)
    {
        NeedAdmin(u);
        Run((c, t) =>
        {
            Cafe.Core.Db.Exec(c, t, "UPDATE ingredients SET active=0, name=name||'#'||id WHERE id=?", id);
            Cafe.Core.Db.Exec(c, t, "DELETE FROM recipe WHERE ingredient_id=?", id);
            Log(c, t, u.Username, "ingredient_delete", id.ToString());
            return 0;
        });
    }

    /// <summary>Receive stock (base units). Total cost paid is manager-only; average cost is updated.</summary>
    public void StockIn(User u, long ingredientId, double qty, double costTotal, string note)
    {
        if (qty <= 0) throw new CafeException("bad_input");
        Run((c, t) =>
        {
            var i = Cafe.Core.Db.One(c, t, "SELECT * FROM ingredients WHERE id=?", ingredientId);
            if (i == null) throw new CafeException("bad_input");
            double total = u.IsAdmin ? costTotal : 0;
            double newcost = i.D("cost");
            if (total > 0) newcost = (i.D("stock") * i.D("cost") + total) / (Math.Max(i.D("stock"), 0) + qty);
            Cafe.Core.Db.Exec(c, t, "UPDATE ingredients SET stock=stock+?, cost=? WHERE id=?", qty, newcost, ingredientId);
            Cafe.Core.Db.Exec(c, t, "INSERT INTO stock_moves(ts,ingredient_id,qty,kind,cost_total,user,note) VALUES(?,?,?,?,?,?,?)", Now(), ingredientId, qty, "purchase", total, u.Username, note ?? "");
            Log(c, t, u.Username, "stock_in", i.S("name") + " +" + qty.ToString(CultureInfo.InvariantCulture) + " cost=" + total.ToString(CultureInfo.InvariantCulture));
            return 0;
        });
    }
    /// <summary>Waste or count correction. qty is the amount removed.</summary>
    public void StockOut(User u, long ingredientId, double qty, string kind, string note)
    {
        if (qty <= 0 || (kind != "waste" && kind != "adjust")) throw new CafeException("bad_input");
        Run((c, t) =>
        {
            var i = Cafe.Core.Db.One(c, t, "SELECT * FROM ingredients WHERE id=?", ingredientId);
            if (i == null) throw new CafeException("bad_input");
            Cafe.Core.Db.Exec(c, t, "UPDATE ingredients SET stock=MAX(stock-?,0) WHERE id=?", qty, ingredientId);
            Cafe.Core.Db.Exec(c, t, "INSERT INTO stock_moves(ts,ingredient_id,qty,kind,cost_total,user,note) VALUES(?,?,?,?,?,?,?)", Now(), ingredientId, -qty, kind, qty * i.D("cost"), u.Username, note ?? "");
            Log(c, t, u.Username, "stock_" + kind, i.S("name") + " -" + qty.ToString(CultureInfo.InvariantCulture));
            return 0;
        });
    }
    public DataTable StockMoves(User u) => Run((c, t) =>
        Cafe.Core.Db.Table(c, t, u.IsAdmin
            ? "SELECT m.id, m.ts, i.name, i.unit, m.qty, m.kind, m.cost_total, m.user, m.note FROM stock_moves m JOIN ingredients i ON i.id=m.ingredient_id ORDER BY m.id DESC LIMIT 200"
            : "SELECT m.id, m.ts, i.name, i.unit, m.qty, m.kind, m.user, m.note FROM stock_moves m JOIN ingredients i ON i.id=m.ingredient_id ORDER BY m.id DESC LIMIT 200"));

    // ---------- sales ----------
    public SaleResult Sale(User u, List<SaleLine> items, double discount, string method, string orderType, bool force)
    {
        if (items == null || items.Count == 0) throw new CafeException("empty_cart");
        if (method != "cash" && method != "card" && method != "wallet") method = "cash";
        return Run((c, t) =>
        {
            double taxPct = 0;
            var tp = Cafe.Core.Db.One(c, t, "SELECT v FROM settings WHERE k='tax_pct'");
            if (tp != null) double.TryParse(tp.S("v"), NumberStyles.Float, CultureInfo.InvariantCulture, out taxPct);
            double subtotal = 0, cogs = 0;
            var lines = new List<(Row p, int n, double uc)>();
            var need = new Dictionary<long, double>();
            foreach (var it in items)
            {
                var p = Cafe.Core.Db.One(c, t, "SELECT * FROM products WHERE id=? AND active=1", it.ProductId);
                if (p == null || it.Qty <= 0) throw new CafeException("bad_input");
                double uc = ProductCost(c, t, p.L("id"));
                subtotal += p.D("price") * it.Qty; cogs += uc * it.Qty;
                lines.Add((p, it.Qty, uc));
                foreach (var r in Cafe.Core.Db.Rows(c, t, "SELECT ingredient_id,qty FROM recipe WHERE product_id=?", p.L("id")))
                    need[r.L("ingredient_id")] = (need.TryGetValue(r.L("ingredient_id"), out var o) ? o : 0) + r.D("qty") * it.Qty;
            }
            var short1 = new List<string>();
            foreach (var kv in need)
            {
                var i = Cafe.Core.Db.One(c, t, "SELECT name,stock FROM ingredients WHERE id=?", kv.Key);
                if (i.D("stock") < kv.Value) short1.Add(i.S("name"));
            }
            if (short1.Count > 0 && !force) throw new CafeException("short:" + string.Join(", ", short1));
            discount = Math.Min(Math.Max(Clean(discount), 0), subtotal);
            double tax = Math.Round((subtotal - discount) * taxPct / 100.0, 2);
            double total = Math.Round(subtotal - discount + tax, 2);
            long sid = Cafe.Core.Db.Insert(c, t, "INSERT INTO sales(ts,user_id,user,subtotal,discount,tax,total,cogs,method,note,order_type) VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                Now(), u.Id, u.Username, subtotal, discount, tax, total, cogs, method, "", orderType == "takeaway" ? "takeaway" : "dinein");
            foreach (var (p, n, uc) in lines)
                Cafe.Core.Db.Exec(c, t, "INSERT INTO sale_items(sale_id,product_id,name,qty,price,unit_cost) VALUES(?,?,?,?,?,?)", sid, p.L("id"), p.S("name"), n, p.D("price"), uc);
            foreach (var kv in need)
            {
                Cafe.Core.Db.Exec(c, t, "UPDATE ingredients SET stock=MAX(stock-?,0) WHERE id=?", kv.Value, kv.Key);
                Cafe.Core.Db.Exec(c, t, "INSERT INTO stock_moves(ts,ingredient_id,qty,kind,cost_total,user,ref) VALUES(?,?,?,?,?,?,?)", Now(), kv.Key, -kv.Value, "sale", 0.0, u.Username, sid.ToString());
            }
            Log(c, t, u.Username, "sale", "#" + sid + " total=" + total.ToString(CultureInfo.InvariantCulture));
            return new SaleResult { Id = sid, Subtotal = subtotal, Discount = discount, Tax = tax, Total = total };
        });
    }

    public DataTable Sales(User u) => Run((c, t) =>
    {
        string cols = u.IsAdmin ? "id,ts,user,method,order_type,subtotal,discount,tax,total,cogs,status" : "id,ts,user,method,order_type,subtotal,discount,tax,total,status";
        return u.IsAdmin
            ? Cafe.Core.Db.Table(c, t, "SELECT " + cols + " FROM sales ORDER BY id DESC LIMIT 300")
            : Cafe.Core.Db.Table(c, t, "SELECT " + cols + " FROM sales WHERE user_id=? AND ts>=? ORDER BY id DESC LIMIT 300", u.Id, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    });

    public void VoidSale(User u, long id)
    {
        NeedAdmin(u);
        Run((c, t) =>
        {
            var s = Cafe.Core.Db.One(c, t, "SELECT * FROM sales WHERE id=? AND status='done'", id);
            if (s == null) throw new CafeException("bad_input");
            foreach (var m in Cafe.Core.Db.Rows(c, t, "SELECT * FROM stock_moves WHERE kind='sale' AND ref=?", id.ToString()))
                Cafe.Core.Db.Exec(c, t, "UPDATE ingredients SET stock=stock-? WHERE id=?", m.D("qty"), m.L("ingredient_id"));
            Cafe.Core.Db.Exec(c, t, "DELETE FROM stock_moves WHERE kind='sale' AND ref=?", id.ToString());
            Cafe.Core.Db.Exec(c, t, "UPDATE sales SET status='void' WHERE id=?", id);
            Log(c, t, u.Username, "sale_void", "#" + id + " total=" + s.D("total").ToString(CultureInfo.InvariantCulture));
            return 0;
        });
    }

    // ---------- expenses ----------
    static (string a, string b) Range(DateTime from, DateTime to) =>
        (from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), to.Date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public void AddExpense(User u, string category, double amount, string note)
    {
        NeedAdmin(u);
        if (amount <= 0 || double.IsNaN(amount)) throw new CafeException("bad_input");
        Run((c, t) =>
        {
            Cafe.Core.Db.Exec(c, t, "INSERT INTO expenses(ts,category,amount,note,user) VALUES(?,?,?,?,?)", Now(), string.IsNullOrWhiteSpace(category) ? "Other" : category.Trim(), amount, note ?? "", u.Username);
            Log(c, t, u.Username, "expense", category + " " + amount.ToString(CultureInfo.InvariantCulture));
            return 0;
        });
    }
    public void DeleteExpense(User u, long id)
    {
        NeedAdmin(u);
        Run((c, t) => { Cafe.Core.Db.Exec(c, t, "DELETE FROM expenses WHERE id=?", id); Log(c, t, u.Username, "expense_delete", id.ToString()); return 0; });
    }
    public DataTable Expenses(User u, DateTime from, DateTime to)
    {
        NeedAdmin(u);
        var (a, b) = Range(from, to);
        return Run((c, t) => Cafe.Core.Db.Table(c, t, "SELECT id,ts,category,amount,note,user FROM expenses WHERE ts>=? AND ts<? ORDER BY id DESC", a, b));
    }

    // ---------- report ----------
    public Report GetReport(User u, DateTime from, DateTime to)
    {
        NeedAdmin(u);
        var (a, b) = Range(from, to);
        return Run((c, t) =>
        {
            var s = Cafe.Core.Db.One(c, t, "SELECT COUNT(*) n, COALESCE(SUM(total),0) rev, COALESCE(SUM(cogs),0) cogs, COALESCE(SUM(discount),0) disc, COALESCE(SUM(tax),0) tax FROM sales WHERE status='done' AND ts>=? AND ts<?", a, b);
            double exp = Cafe.Core.Db.Scalar<double>(c, t, "SELECT COALESCE(SUM(amount),0) FROM expenses WHERE ts>=? AND ts<?", a, b);
            double waste = Cafe.Core.Db.Scalar<double>(c, t, "SELECT COALESCE(SUM(cost_total),0) FROM stock_moves WHERE kind='waste' AND ts>=? AND ts<?", a, b);
            double bought = Cafe.Core.Db.Scalar<double>(c, t, "SELECT COALESCE(SUM(cost_total),0) FROM stock_moves WHERE kind='purchase' AND ts>=? AND ts<?", a, b);
            var v = Cafe.Core.Db.One(c, t, "SELECT COUNT(*) n, COALESCE(SUM(total),0) v FROM sales WHERE status='void' AND ts>=? AND ts<?", a, b);
            double gross = s.D("rev") - s.D("cogs");
            return new Report
            {
                SalesCount = (int)s.L("n"), Revenue = s.D("rev"), Cogs = s.D("cogs"), Gross = gross, Expenses = exp, Waste = waste, Net = gross - exp - waste,
                Discounts = s.D("disc"), Tax = s.D("tax"), StockBought = bought, PaidOut = bought + exp, VoidCount = (int)v.L("n"), VoidTotal = v.D("v"),
                StockValue = Cafe.Core.Db.Scalar<double>(c, t, "SELECT COALESCE(SUM(stock*cost),0) FROM ingredients WHERE active=1"),
                AvgTicket = s.L("n") > 0 ? s.D("rev") / s.L("n") : 0,
                ByMethod = Cafe.Core.Db.Table(c, t, "SELECT method, COUNT(*) n, SUM(total) total FROM sales WHERE status='done' AND ts>=? AND ts<? GROUP BY method", a, b),
                ByUser = Cafe.Core.Db.Table(c, t, "SELECT user, COUNT(*) n, SUM(total) total FROM sales WHERE status='done' AND ts>=? AND ts<? GROUP BY user", a, b),
                Top = Cafe.Core.Db.Table(c, t, "SELECT i.name, SUM(i.qty) qty, SUM(i.qty*i.price) revenue, SUM(i.qty*(i.price-i.unit_cost)) profit FROM sale_items i JOIN sales s ON s.id=i.sale_id WHERE s.status='done' AND s.ts>=? AND s.ts<? GROUP BY i.name ORDER BY qty DESC", a, b),
                Daily = Cafe.Core.Db.Table(c, t, "SELECT substr(ts,1,10) day, SUM(total) revenue, SUM(total-cogs) gross FROM sales WHERE status='done' AND ts>=? AND ts<? GROUP BY day ORDER BY day", a, b),
                Low = Cafe.Core.Db.Table(c, t, "SELECT name,unit,stock,min_stock FROM ingredients WHERE active=1 AND stock<=min_stock"),
            };
        });
    }

    // ---------- staff ----------
    public DataTable Users(User u)
    {
        NeedAdmin(u);
        return Run((c, t) => Cafe.Core.Db.Table(c, t, "SELECT id,username,name,role,active FROM users ORDER BY id"));
    }
    public void SaveUser(User u, long id, string username, string name, string role, bool active, string password)
    {
        NeedAdmin(u);
        username = (username ?? "").Trim().ToLowerInvariant();
        if (role != "admin" && role != "cashier") role = "cashier";
        Run((c, t) =>
        {
            if (id > 0)
            {
                var row = Cafe.Core.Db.One(c, t, "SELECT * FROM users WHERE id=?", id);
                if (row == null) throw new CafeException("bad_input");
                if (row.S("role") == "admin" && (role != "admin" || !active) &&
                    Cafe.Core.Db.Scalar<long>(c, t, "SELECT COUNT(*) FROM users WHERE role='admin' AND active=1 AND id<>?", id) == 0)
                    throw new CafeException("last_admin");
                Cafe.Core.Db.Exec(c, t, "UPDATE users SET name=?,role=?,active=? WHERE id=?", name ?? "", role, active ? 1 : 0, id);
                if (!string.IsNullOrEmpty(password))
                {
                    if (password.Length < 6) throw new CafeException("bad_password");
                    var salt = NewSalt();
                    Cafe.Core.Db.Exec(c, t, "UPDATE users SET salt=?,pw=? WHERE id=?", salt, HashPw(password, salt), id);
                }
            }
            else
            {
                if (username.Length == 0 || (password ?? "").Length < 6) throw new CafeException("bad_input");
                try { AddUser(c, t, username, string.IsNullOrWhiteSpace(name) ? username : name, role, password); }
                catch (Microsoft.Data.Sqlite.SqliteException) { throw new CafeException("exists"); }
            }
            Log(c, t, u.Username, "user_save", username.Length > 0 ? username : id.ToString());
            return 0;
        });
    }
    public void ChangePassword(User u, string oldPw, string newPw)
    {
        Run((c, t) =>
        {
            var row = Cafe.Core.Db.One(c, t, "SELECT * FROM users WHERE id=?", u.Id);
            if (row == null || HashPw(oldPw ?? "", row.S("salt")) != row.S("pw") || (newPw ?? "").Length < 6) throw new CafeException("bad_password");
            var salt = NewSalt();
            Cafe.Core.Db.Exec(c, t, "UPDATE users SET salt=?,pw=? WHERE id=?", salt, HashPw(newPw, salt), u.Id);
            Log(c, t, u.Username, "password_change");
            return 0;
        });
    }

    public DataTable Logs(User u)
    {
        NeedAdmin(u);
        return Run((c, t) => Cafe.Core.Db.Table(c, t, "SELECT id,ts,user,action,detail FROM logs ORDER BY id DESC LIMIT 500"));
    }

    /// <summary>Sign-in sessions: hours worked, actions, sales and drawer difference.</summary>
    public DataTable Shifts(User u, DateTime from, DateTime to)
    {
        NeedAdmin(u);
        var (a, b) = Range(from, to);
        return Run((c, t) =>
        {
            var dt = new DataTable();
            foreach (var n in new[] { "id", "user", "name", "role", "start", "end" }) dt.Columns.Add(n);
            foreach (var n in new[] { "minutes", "actions", "sales", "sales_total", "drawer_open", "drawer_close", "drawer_expected", "drawer_diff" }) dt.Columns.Add(n, typeof(double));
            foreach (var r in Cafe.Core.Db.Rows(c, t, "SELECT * FROM shifts WHERE start>=? AND start<? ORDER BY id DESC", a, b))
            {
                string end = r.S("end").Length > 0 ? r.S("end") : r.S("last");
                double mins = Math.Round((DateTime.ParseExact(end, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) - DateTime.ParseExact(r.S("start"), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).TotalMinutes);
                long acts = Cafe.Core.Db.Scalar<long>(c, t, "SELECT COUNT(*) FROM logs WHERE user=? AND ts>=? AND ts<=? AND action NOT IN ('login','logout')", r.S("user"), r.S("start"), end + "z");
                var sl = Cafe.Core.Db.One(c, t, "SELECT COUNT(*) n, COALESCE(SUM(total),0) t FROM sales WHERE user=? AND status='done' AND ts>=? AND ts<=?", r.S("user"), r.S("start"), end + "z");
                double cash = Cafe.Core.Db.Scalar<double>(c, t, "SELECT COALESCE(SUM(total),0) FROM sales WHERE user=? AND status='done' AND method='cash' AND ts>=? AND ts<=?", r.S("user"), r.S("start"), end + "z");
                var dr = Cafe.Core.Db.Rows(c, t, "SELECT kind,amount FROM drawer WHERE shift_id=?", r.L("id")).ToDictionary(x => x.S("kind"), x => x.D("amount"));
                var row = dt.NewRow();
                row["id"] = r.L("id"); row["user"] = r.S("user"); row["name"] = r.S("name"); row["role"] = r.S("role"); row["start"] = r.S("start"); row["end"] = r.S("end");
                row["minutes"] = mins; row["actions"] = (double)acts; row["sales"] = (double)sl.L("n"); row["sales_total"] = sl.D("t");
                if (dr.ContainsKey("open")) { row["drawer_open"] = dr["open"]; row["drawer_expected"] = dr["open"] + cash; }
                if (dr.ContainsKey("close")) row["drawer_close"] = dr["close"];
                if (dr.ContainsKey("open") && dr.ContainsKey("close")) row["drawer_diff"] = dr["close"] - (dr["open"] + cash);
                dt.Rows.Add(row);
            }
            return dt;
        });
    }

    public void SetDrawer(User u, string kind, double amount)
    {
        if ((kind != "open" && kind != "close") || amount < 0 || double.IsNaN(amount)) throw new CafeException("bad_input");
        Run((c, t) =>
        {
            Cafe.Core.Db.Exec(c, t, "DELETE FROM drawer WHERE shift_id=? AND kind=?", u.Shift, kind);
            Cafe.Core.Db.Exec(c, t, "INSERT INTO drawer(shift_id,user,ts,kind,amount) VALUES(?,?,?,?,?)", u.Shift, u.Username, Now(), kind, amount);
            Log(c, t, u.Username, "drawer_" + kind, amount.ToString(CultureInfo.InvariantCulture));
            return 0;
        });
    }
    public Dictionary<string, double> GetDrawer(User u) => Run((c, t) =>
        Cafe.Core.Db.Rows(c, t, "SELECT kind,amount FROM drawer WHERE shift_id=?", u.Shift).ToDictionary(x => x.S("kind"), x => x.D("amount")));

    // ---------- export ----------
    public static string ToCsv(DataTable dt)
    {
        var sb = new StringBuilder();
        sb.Append('\uFEFF');
        sb.AppendLine(string.Join(",", dt.Columns.Cast<DataColumn>().Select(c => Esc(c.ColumnName))));
        foreach (DataRow r in dt.Rows)
            sb.AppendLine(string.Join(",", r.ItemArray.Select(v => Esc(v is double d ? d.ToString(CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture)))));
        return sb.ToString();
        static string Esc(string s) { s ??= ""; return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }
    }
}
