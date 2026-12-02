using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Cafe.Core;

public sealed class SyncStatus
{
    public bool Configured; public bool? Online; public bool AuthError; public string LastOk; public string LastError; public int Pending; public string LastBackup;
}

/// <summary>
/// Cloud sync to Supabase (free tier). The PC stays the source of truth. Every cycle each synced row is compared with what
/// the cloud last accepted (table sync_state). Changed rows are pushed; if offline nothing is marked sent, so the queue grows
/// and drains when the connection returns. A full re-upload runs once a day (the "backup" the phone shows).
/// </summary>
public sealed class SyncService
{
    public const string DefaultUrl = "https://pzdicdxkrfpqsesdqwqw.supabase.co";
    public const string DefaultKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6InB6ZGljZHhrcmZwcXNlc2Rxd3F3Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3OTYxNjA5OTcsImV4cCI6MjExMTczNjk5N30.DTk78phpfXonr-90zZRAo_q3aoVqmxDQlSJYSP_rJk8";
    public const string DefaultEmail = "device@cafe.example.com";

    static readonly (string table, string sql, string idCol)[] Tables =
    {
        ("ingredients", "SELECT id,name,unit,stock,cost,min_stock,spoon,active FROM ingredients", "id"),
        ("products", "SELECT id,name,category,price,active FROM products", "id"),
        ("recipe", "SELECT product_id,ingredient_id,qty FROM recipe", null),
        ("sales", "SELECT * FROM sales", "id"),
        ("sale_items", "SELECT * FROM sale_items", "id"),
        ("drawer", "SELECT * FROM drawer", "id"),
        ("stock_moves", "SELECT * FROM stock_moves", "id"),
        ("expenses", "SELECT * FROM expenses", "id"),
        ("shifts", "SELECT * FROM shifts", "id"),
        ("logs", "SELECT * FROM logs", "id"),
        ("users", "SELECT id,username,name,role,active FROM users", "id"),
        ("settings", "SELECT rowid AS id,k,v FROM settings WHERE k IN ('cafe_name','currency','tax_pct')", "id"),
    };

    readonly Db db;
    readonly CafeService svc;
    readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    public int IntervalSeconds = 30;
    public readonly SyncStatus Status = new SyncStatus();
    string token; DateTime tokenExp = DateTime.MinValue;
    Thread thread;

    public SyncService(CafeService svc) { this.svc = svc; db = svc.Db; }

    public void Start()
    {
        if (thread != null) return;
        thread = new Thread(() =>
        {
            while (true)
            {
                try { RunOnce(); } catch (Exception e) { Status.LastError = e.Message; }
                wake.WaitOne(TimeSpan.FromSeconds(IntervalSeconds));
            }
        }) { IsBackground = true, Name = "cafe-sync" };
        thread.Start();
    }
    public void Poke() { token = null; wake.Set(); }

    string Cfg(string k, string def) { var v = svc.Private(k, ""); return v.Length > 0 ? v : def; }

    async Task<JsonDocument> Req(HttpMethod m, string url, string key, string bearer, object body, string prefer, bool wantJson)
    {
        var rq = new HttpRequestMessage(m, url);
        rq.Headers.Add("apikey", key);
        rq.Headers.Add("Authorization", "Bearer " + (bearer ?? key));
        if (prefer != null) rq.Headers.Add("Prefer", prefer);
        if (body != null) rq.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var resp = await http.SendAsync(rq).ConfigureAwait(false);
        var txt = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("HTTP " + (int)resp.StatusCode + " " + (txt.Length > 200 ? txt.Substring(0, 200) : txt));
        return wantJson && txt.Length > 0 ? JsonDocument.Parse(txt) : null;
    }

    string Login(string url, string key, string email, string pw)
    {
        if (token != null && DateTime.UtcNow < tokenExp.AddMinutes(-2)) return token;
        try
        {
            using var d = Req(HttpMethod.Post, url + "/auth/v1/token?grant_type=password", key, null, new { email, password = pw }, null, true).GetAwaiter().GetResult();
            token = d.RootElement.GetProperty("access_token").GetString();
            int exp = d.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            tokenExp = DateTime.UtcNow.AddSeconds(exp);
            return token;
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("HTTP 400") || ex.Message.StartsWith("HTTP 401"))
        {
            throw new InvalidOperationException("AUTH " + ex.Message);
        }
    }

    static string Hash(string s) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    Dictionary<(string, long), (SortedDictionary<string, object> data, string h)> Snapshot(Microsoft.Data.Sqlite.SqliteConnection c)
    {
        var snap = new Dictionary<(string, long), (SortedDictionary<string, object>, string)>();
        foreach (var (table, sql, idCol) in Tables)
            foreach (var r in Db.Rows(c, null, sql))
            {
                long id = idCol != null ? r.L(idCol) : r.L("product_id") * 1000000 + r.L("ingredient_id");
                var d = new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (var kv in r) d[kv.Key] = kv.Value;
                snap[(table, id)] = (d, Hash(JsonSerializer.Serialize(d)));
            }
        return snap;
    }

    public void RunOnce()
    {
        string url = Cfg("sync_url", DefaultUrl).TrimEnd('/'), key = Cfg("sync_key", DefaultKey), email = Cfg("sync_email", DefaultEmail), pw = svc.Private("sync_pw");
        bool on = svc.Private("sync_on", "1") == "1";
        Status.Configured = pw.Length > 0 && on;
        if (!Status.Configured) return;
        Dictionary<(string, long), (SortedDictionary<string, object> data, string h)> snap;
        Dictionary<(string, long), string> state = new();
        string lastBackup;
        lock (db.Gate)
        {
            using var c = db.Open();
            Db.Exec(c, null, "CREATE TABLE IF NOT EXISTS sync_state(tbl TEXT, id INTEGER, h TEXT, PRIMARY KEY(tbl,id))");
            snap = Snapshot(c);
            foreach (var r in Db.Rows(c, null, "SELECT tbl,id,h FROM sync_state")) state[(r.S("tbl"), r.L("id"))] = r.S("h");
            lastBackup = svc.Private("sync_last_backup", "");
        }
        bool full = lastBackup.Length == 0 || (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - double.Parse(lastBackup, CultureInfo.InvariantCulture)) > 86400;
        var todo = snap.Where(kv => full || !state.TryGetValue(kv.Key, out var h) || h != kv.Value.h).Select(kv => kv.Key).ToList();
        var gone = state.Keys.Where(k => !snap.ContainsKey(k)).ToList();
        Status.Pending = todo.Count + gone.Count;
        try
        {
            var tok = Login(url, key, email, pw);
            string rest = url + "/rest/v1/";
            for (int i = 0; i < todo.Count; i += 300)
            {
                var part = todo.Skip(i).Take(300).ToList();
                var body = part.Select(k => new Dictionary<string, object> { ["tbl"] = k.Item1, ["id"] = k.Item2, ["data"] = snap[k].data, ["updated_at"] = DateTime.UtcNow.ToString("o") }).ToList();
                Req(HttpMethod.Post, rest + "records?on_conflict=tbl,id", key, tok, body, "resolution=merge-duplicates,return=minimal", false).GetAwaiter().GetResult();
                lock (db.Gate)
                {
                    using var c = db.Open(); using var t = c.BeginTransaction();
                    foreach (var k in part) Db.Exec(c, t, "INSERT OR REPLACE INTO sync_state VALUES(?,?,?)", k.Item1, k.Item2, snap[k].h);
                    t.Commit();
                }
                Status.Pending -= part.Count;
            }
            foreach (var k in gone)
            {
                Req(HttpMethod.Delete, rest + "records?tbl=eq." + k.Item1 + "&id=eq." + k.Item2, key, tok, null, "return=minimal", false).GetAwaiter().GetResult();
                lock (db.Gate) { using var c = db.Open(); Db.Exec(c, null, "DELETE FROM sync_state WHERE tbl=? AND id=?", k.Item1, k.Item2); }
            }
            var now = DateTime.UtcNow.ToString("o");
            var patch = new Dictionary<string, object> { ["last_sync"] = now, ["app_version"] = "Cafe-dotnet-1", ["note"] = "ok" };
            if (full) patch["last_backup"] = now;
            Req(HttpMethod.Patch, rest + "sync_status?id=eq.1", key, tok, patch, "return=minimal", false).GetAwaiter().GetResult();
            if (full)
                lock (db.Gate)
                {
                    using var c = db.Open();
                    Db.Exec(c, null, "INSERT OR REPLACE INTO settings VALUES('sync_last_backup',?)", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                }
            Status.Online = true; Status.AuthError = false; Status.LastError = null; Status.Pending = 0;
            Status.LastOk = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (full) Status.LastBackup = Status.LastOk;
        }
        catch (Exception e)
        {
            token = null;
            Status.Online = false; Status.AuthError = e.Message.StartsWith("AUTH ");
            Status.LastError = e.Message.Length > 200 ? e.Message.Substring(0, 200) : e.Message;
        }
    }
}
