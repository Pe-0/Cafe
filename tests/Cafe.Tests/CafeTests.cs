using System.Data;
using Cafe.Core;
using Xunit;

public class CafeTests
{
    static CafeService New(out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "cafe-test-" + Guid.NewGuid().ToString("N"));
        return new CafeService(new Db(Path.Combine(dir, "cafe.db")));
    }

    [Fact]
    public void LoginRolesAndLockout()
    {
        var s = New(out _);
        Assert.Throws<CafeException>(() => s.Login("admin", "wrong"));
        var a = s.Login("admin", "admin123");
        Assert.True(a.IsAdmin);
        var c = s.Login("cashier", "cashier123");
        Assert.False(c.IsAdmin);
        for (int i = 0; i < 5; i++) Assert.Throws<CafeException>(() => s.Login("ghost", "x"));
        Assert.Equal("too_many", Assert.Throws<CafeException>(() => s.Login("ghost", "x")).Message);
    }

    [Fact]
    public void SaleDeductsStockFromRecipeAndVoidRestores()
    {
        var s = New(out _);
        var a = s.Login("admin", "admin123"); var c = s.Login("cashier", "cashier123");
        long tea = s.Products(c).Rows.Cast<DataRow>().First(r => (string)r["name"] == "Tea")["id"] is long l ? l : 0;
        var r = s.Sale(c, new List<SaleLine> { new SaleLine { ProductId = tea, Qty = 3 } }, 0, "cash", "dinein", false);
        Assert.Equal(45, r.Total);
        double Stock(string n) => s.Ingredients(a).Rows.Cast<DataRow>().Where(x => (string)x["name"] == n).Select(x => (double)x["stock"]).First();
        Assert.Equal(4991, Stock("Tea (loose)"));   // 5000 - 3*3
        Assert.Equal(19964, Stock("Sugar"));        // 20000 - 3*12
        s.VoidSale(a, r.Id);
        Assert.Equal(5000, Stock("Tea (loose)"));
        Assert.Equal(20000, Stock("Sugar"));
        Assert.Throws<CafeException>(() => s.VoidSale(c, r.Id));
    }

    [Fact]
    public void OversellNeedsForce()
    {
        var s = New(out _);
        var c = s.Login("cashier", "cashier123");
        long tea = (long)s.Products(c).Rows.Cast<DataRow>().First(r => (string)r["name"] == "Tea")["id"];
        var ex = Assert.Throws<CafeException>(() => s.Sale(c, new List<SaleLine> { new SaleLine { ProductId = tea, Qty = 9999 } }, 0, "cash", "dinein", false));
        Assert.StartsWith("short:", ex.Message);
        Assert.True(s.Sale(c, new List<SaleLine> { new SaleLine { ProductId = tea, Qty = 9999 } }, 0, "cash", "dinein", true).Id > 0);
    }

    [Fact]
    public void CashierCannotSeeCostsProfitOrAdminActions()
    {
        var s = New(out _);
        var c = s.Login("cashier", "cashier123");
        Assert.False(s.Products(c).Columns.Contains("cost"));
        Assert.False(s.Ingredients(c).Columns.Contains("cost"));
        Assert.False(s.Sales(c).Columns.Contains("cogs"));
        Assert.False(s.StockMoves(c).Columns.Contains("cost_total"));
        Assert.Throws<CafeException>(() => s.GetReport(c, DateTime.Today, DateTime.Today));
        Assert.Throws<CafeException>(() => s.Logs(c));
        Assert.Throws<CafeException>(() => s.Users(c));
        Assert.Throws<CafeException>(() => s.AddExpense(c, "Rent", 10, ""));
        Assert.Throws<CafeException>(() => s.SaveProduct(c, 0, "x", "y", 1, null));
        Assert.Throws<CafeException>(() => s.SetPrivate(c, "sync_pw", "x"));
        Assert.DoesNotContain("sync_pw", s.Settings().Keys);
    }

    [Fact]
    public void ReportProfitAndLoss()
    {
        var s = New(out _);
        var a = s.Login("admin", "admin123"); var c = s.Login("cashier", "cashier123");
        long tea = (long)s.Products(c).Rows.Cast<DataRow>().First(r => (string)r["name"] == "Tea")["id"];
        s.Sale(c, new List<SaleLine> { new SaleLine { ProductId = tea, Qty = 3 } }, 0, "cash", "dinein", false);
        long sugar = (long)s.Ingredients(a).Rows.Cast<DataRow>().First(r => (string)r["name"] == "Sugar")["id"];
        s.StockIn(a, sugar, 1000, 40, "");
        s.StockOut(a, sugar, 500, "waste", "");
        s.AddExpense(a, "Rent", 10, "");
        var r = s.GetReport(a, DateTime.Today, DateTime.Today);
        Assert.Equal(45, r.Revenue, 3);
        Assert.Equal(3 * (3 * 0.30 + 12 * 0.04), r.Cogs, 3);
        Assert.Equal(10, r.Expenses, 3);
        Assert.Equal(40, r.StockBought, 3);
        Assert.Equal(50, r.PaidOut, 3);
        Assert.Equal(r.Gross - r.Expenses - r.Waste, r.Net, 3);
        Assert.True(r.Waste > 0);
    }

    [Fact]
    public void UsersPasswordsAndLastAdmin()
    {
        var s = New(out _);
        var a = s.Login("admin", "admin123");
        Assert.Throws<CafeException>(() => s.SaveUser(a, 0, "bob", "Bob", "cashier", true, "123"));
        s.SaveUser(a, 0, "bob", "Bob", "cashier", true, "secret1");
        Assert.Equal("exists", Assert.Throws<CafeException>(() => s.SaveUser(a, 0, "bob", "Bob", "cashier", true, "secret1")).Message);
        Assert.Equal("last_admin", Assert.Throws<CafeException>(() => s.SaveUser(a, a.Id, "admin", "M", "cashier", true, null)).Message);
        s.ChangePassword(a, "admin123", "newpass1");
        Assert.Throws<CafeException>(() => s.Login("admin", "admin123"));
        Assert.True(s.Login("admin", "newpass1").IsAdmin);
    }

    [Fact]
    public void ShiftsAuditDrawerAndMigrations()
    {
        var s = New(out var dir);
        var c = s.Login("cashier", "cashier123");
        s.SetDrawer(c, "open", 100);
        long tea = (long)s.Products(c).Rows.Cast<DataRow>().First(r => (string)r["name"] == "Tea")["id"];
        s.Sale(c, new List<SaleLine> { new SaleLine { ProductId = tea, Qty = 1 } }, 0, "cash", "takeaway", false);
        s.SetDrawer(c, "close", 120);
        s.Logout(c);
        var a = s.Login("admin", "admin123");
        var sh = s.Shifts(a, DateTime.Today, DateTime.Today).Rows.Cast<DataRow>().First(r => (string)r["user"] == "cashier");
        Assert.Equal(115.0, (double)sh["drawer_expected"], 3);
        Assert.Equal(5.0, (double)sh["drawer_diff"], 3);
        Assert.True(s.Logs(a).Rows.Cast<DataRow>().Any(r => (string)r["action"] == "sale"));
        using var con = s.Db.Open();
        Assert.Equal(2L, Db.Scalar<long>(con, null, "PRAGMA user_version"));
        s.Db.BackupTo(Path.Combine(dir, "b.db"));
        Assert.True(new FileInfo(Path.Combine(dir, "b.db")).Length > 1000);
        Assert.Contains("name", CafeService.ToCsv(s.Products(a)));
    }
}
