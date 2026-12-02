using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Cafe.Core;

/// <summary>One database row, keyed by column name.</summary>
public class Row : Dictionary<string, object>
{
    public string S(string k) => TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
    public double D(string k) => TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0.0;
    public long L(string k) => TryGetValue(k, out var v) && v != null ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : 0L;
}

/// <summary>SQLite access. SQL uses ? placeholders.</summary>
public sealed class Db
{
    public readonly string Path;
    public readonly object Gate = new object();

    const string Schema = @"
CREATE TABLE IF NOT EXISTS settings(k TEXT PRIMARY KEY, v TEXT);
CREATE TABLE IF NOT EXISTS users(id INTEGER PRIMARY KEY, username TEXT UNIQUE, name TEXT, role TEXT, salt TEXT, pw TEXT, active INTEGER DEFAULT 1);
CREATE TABLE IF NOT EXISTS ingredients(id INTEGER PRIMARY KEY, name TEXT UNIQUE, unit TEXT, stock REAL DEFAULT 0, cost REAL DEFAULT 0, min_stock REAL DEFAULT 0, spoon REAL DEFAULT 0, active INTEGER DEFAULT 1);
CREATE TABLE IF NOT EXISTS products(id INTEGER PRIMARY KEY, name TEXT, category TEXT, price REAL, active INTEGER DEFAULT 1);
CREATE TABLE IF NOT EXISTS recipe(product_id INTEGER, ingredient_id INTEGER, qty REAL);
CREATE TABLE IF NOT EXISTS sales(id INTEGER PRIMARY KEY, ts TEXT, user_id INTEGER, user TEXT, subtotal REAL, discount REAL, tax REAL, total REAL, cogs REAL, method TEXT, status TEXT DEFAULT 'done', note TEXT, order_type TEXT DEFAULT 'dinein');
CREATE TABLE IF NOT EXISTS drawer(id INTEGER PRIMARY KEY, shift_id INTEGER, user TEXT, ts TEXT, kind TEXT, amount REAL);
CREATE TABLE IF NOT EXISTS sale_items(id INTEGER PRIMARY KEY, sale_id INTEGER, product_id INTEGER, name TEXT, qty INTEGER, price REAL, unit_cost REAL);
CREATE TABLE IF NOT EXISTS stock_moves(id INTEGER PRIMARY KEY, ts TEXT, ingredient_id INTEGER, qty REAL, kind TEXT, cost_total REAL, user TEXT, ref TEXT, note TEXT);
CREATE TABLE IF NOT EXISTS expenses(id INTEGER PRIMARY KEY, ts TEXT, category TEXT, amount REAL, note TEXT, user TEXT);
CREATE TABLE IF NOT EXISTS shifts(id INTEGER PRIMARY KEY, user TEXT, name TEXT, role TEXT, start TEXT, last TEXT, end TEXT);
CREATE TABLE IF NOT EXISTS logs(id INTEGER PRIMARY KEY, ts TEXT, user TEXT, action TEXT, detail TEXT);
";

    // Append new steps at the end, never edit old ones. The version lives in PRAGMA user_version.
    static readonly string[] Migrations =
    {
        @"CREATE INDEX IF NOT EXISTS ix_sales_ts ON sales(ts);
          CREATE INDEX IF NOT EXISTS ix_sale_items_sale ON sale_items(sale_id);
          CREATE INDEX IF NOT EXISTS ix_moves_ing ON stock_moves(ingredient_id, ts);
          CREATE INDEX IF NOT EXISTS ix_logs_ts ON logs(ts);
          CREATE INDEX IF NOT EXISTS ix_expenses_ts ON expenses(ts);",
    };

    public Db(string path)
    {
        Path = path;
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        Init();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection("Data Source=" + Path + ";Pooling=False");
        c.Open();
        using var p = c.CreateCommand();
        p.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=8000;";
        p.ExecuteNonQuery();
        return c;
    }

    void Init()
    {
        bool fresh = !File.Exists(Path) || new FileInfo(Path).Length == 0;
        using var c = Open();
        Exec(c, null, Schema);
        long ver = Scalar<long>(c, null, "PRAGMA user_version");
        if (ver == 0) ver = 1;
        long target = 1 + Migrations.Length;
        if (ver < target && !fresh)
        {
            try { File.Copy(Path, Path + ".before-v" + target + ".bak", true); } catch { }
        }
        for (long v = ver; v < target; v++)
        {
            Exec(c, null, Migrations[v - 1]);
            Exec(c, null, "PRAGMA user_version=" + (v + 1));
        }
        if (ver == target) Exec(c, null, "PRAGMA user_version=" + target);
    }

    static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction t, string sql, object[] args)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = t;
        var sb = new StringBuilder();
        int n = 0;
        foreach (char ch in sql)
        {
            if (ch == '?') { sb.Append("@p").Append(n++); } else sb.Append(ch);
        }
        cmd.CommandText = sb.ToString();
        for (int i = 0; i < n && i < args.Length; i++)
            cmd.Parameters.AddWithValue("@p" + i, args[i] ?? DBNull.Value);
        return cmd;
    }

    public static int Exec(SqliteConnection c, SqliteTransaction t, string sql, params object[] a)
    {
        using var cmd = Cmd(c, t, sql, a);
        return cmd.ExecuteNonQuery();
    }

    public static long Insert(SqliteConnection c, SqliteTransaction t, string sql, params object[] a)
    {
        Exec(c, t, sql, a);
        return Scalar<long>(c, t, "SELECT last_insert_rowid()");
    }

    public static T Scalar<T>(SqliteConnection c, SqliteTransaction t, string sql, params object[] a)
    {
        using var cmd = Cmd(c, t, sql, a);
        var v = cmd.ExecuteScalar();
        if (v == null || v is DBNull) return default;
        return (T)Convert.ChangeType(v, typeof(T), CultureInfo.InvariantCulture);
    }

    public static List<Row> Rows(SqliteConnection c, SqliteTransaction t, string sql, params object[] a)
    {
        var list = new List<Row>();
        using var cmd = Cmd(c, t, sql, a);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var row = new Row();
            for (int i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(row);
        }
        return list;
    }

    public static Row One(SqliteConnection c, SqliteTransaction t, string sql, params object[] a)
    {
        var l = Rows(c, t, sql, a);
        return l.Count > 0 ? l[0] : null;
    }

    public static DataTable Table(SqliteConnection c, SqliteTransaction t, string sql, params object[] a)
    {
        using var cmd = Cmd(c, t, sql, a);
        using var r = cmd.ExecuteReader();
        var dt = new DataTable();
        dt.Load(r);
        return dt;
    }

    /// <summary>Copy of the whole database as one file (safe while the app is running).</summary>
    public void BackupTo(string file)
    {
        if (File.Exists(file)) File.Delete(file);
        using var c = Open();
        Exec(c, null, "VACUUM INTO '" + file.Replace("'", "''") + "'");
    }
}
