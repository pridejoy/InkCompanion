using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace InkCompanion;

internal enum Scene { Day, Focus, Night }
internal sealed class Options
{
    public string Goal { get; set; } = "完成今天最重要的一件事";
    public string Tomorrow { get; set; } = "先跑一次单元测试";
    public string Repo { get; set; } = "";
    public string Id { get; set; } = "";
    public string Binding { get; set; } = "";
    public bool Schedule { get; set; }
    public bool Yellow { get; set; }
    public int StartHour { get; set; } = 9;
    public int EndHour { get; set; } = 18;
}

internal record Quest(string Key, string Label, int Points, bool Repeat = false);
internal record Stats(int Total, int Today, int Commits, int Days, string Last, string[] Done)
{
    public int Level => 1 + Total / 100;
    public int Progress => Total % 100;
    public string Title => Level switch
    {
        1 => "实习猫", 2 => "见习骑士", 3 => "森林游侠", 4 => "小屋主人", _ => "星夜领主"
    };
}
internal sealed class Journal : IDisposable
{
    public static readonly Quest[] Quests = [
        new("fix","修复 Bug",20,true), new("read","阅读 30 分钟",15),
        new("move","运动",30), new("leave","按时下班",20),
        new("ship","周五上线",100), new("git","Git 提交",5,true)
    ];
    private readonly SqliteConnection db;
    public Journal(string path)
    {
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var cmd = Sql("""
            CREATE TABLE IF NOT EXISTS journal (
                id INTEGER PRIMARY KEY, token TEXT UNIQUE NOT NULL, day TEXT NOT NULL,
                kind TEXT NOT NULL, points INTEGER NOT NULL, manual INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS dates ON journal(day);
            CREATE TABLE IF NOT EXISTS kv (k TEXT PRIMARY KEY, v TEXT NOT NULL);
            """);
        cmd.ExecuteNonQuery();
    }

    private SqliteCommand Sql(string text, params object[] args)
    {
        var c = db.CreateCommand();
        c.CommandText = text;
        for (int i = 0; i < args.Length; i++) c.Parameters.AddWithValue("@p" + i, args[i]);
        return c;
    }
    private static string Day(DateTime now) => now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public string Get(string k)
    {
        using var cmd = Sql("SELECT v FROM kv WHERE k=@p0", k);
        return cmd.ExecuteScalar() as string ?? "";
    }
    public void Put(string k, string v)
    {
        using var cmd = Sql("INSERT OR REPLACE INTO kv VALUES(@p0,@p1)", k, v);
        cmd.ExecuteNonQuery();
    }
    public Options Load() => Get("settings") is { Length: > 0 } s ? JsonSerializer.Deserialize<Options>(s) ?? new() : new();
    public void Save(Options options) => Put("settings", JsonSerializer.Serialize(options));

    public bool Record(string key, DateTime now, string? revision = null)
    {
        var q = Quests.Single(x => x.Key == key);
        if (key == "ship" && now.DayOfWeek != DayOfWeek.Friday) return false;
        if (key == "git" && string.IsNullOrEmpty(revision)) return false;
        string token = key == "git" ? "commit/" + revision :
            key + "/" + (q.Repeat ? Guid.NewGuid().ToString("N") : Day(now));
        using var cmd = Sql("INSERT OR IGNORE INTO journal(token,day,kind,points,manual) VALUES(@p0,@p1,@p2,@p3,@p4)",
            token, Day(now), key, q.Points, key == "git" ? 0 : 1);
        return cmd.ExecuteNonQuery() == 1;
    }
    public bool Undo(DateTime now)
    {
        using var c = Sql("DELETE FROM journal WHERE id=(SELECT max(id) FROM journal WHERE day=@p0 AND manual=1)", Day(now));
        return c.ExecuteNonQuery() == 1;
    }
    public Stats Read(DateTime now)
    {
        using var c = Sql("""
            SELECT coalesce(sum(points),0),
              coalesce(sum(CASE WHEN day=@p0 THEN points ELSE 0 END),0),
              count(CASE WHEN day=@p0 AND kind='git' THEN 1 END),
              count(DISTINCT CASE WHEN day BETWEEN @p1 AND @p0 THEN day END),
              coalesce(group_concat(DISTINCT CASE WHEN day=@p0 THEN kind END),'')
            FROM journal
            """, Day(now), Day(now.AddDays(-6)));
        using var row = c.ExecuteReader();
        row.Read();
        using var last = Sql("SELECT kind FROM journal WHERE day=@p0 AND manual=1 ORDER BY id DESC LIMIT 1", Day(now));
        var name = Quests.FirstOrDefault(x => x.Key == last.ExecuteScalar() as string)?.Label ?? "";
        return new(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2), row.GetInt32(3), name, row.GetString(4).Split(','));
    }
    public void Dispose() => db.Dispose();
}

internal static class Schedule
{
    // Run once in each ten-minute window. No catch-up burst after a sleeping PC wakes.
    public static Scene? Due(Options o, DateTime now, string previous)
    {
        if (!o.Schedule || o.Binding.Length == 0 || now.Minute >= 10 ||
            now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ||
            o.StartHour >= o.EndHour || previous == Slot(now)) return null;
        return now.Hour == o.StartHour ? Scene.Day : now.Hour == o.EndHour ? Scene.Night : null;
    }

    public static string Slot(DateTime now) => now.ToString("yyyyMMddHH", System.Globalization.CultureInfo.InvariantCulture);
}
