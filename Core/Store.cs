using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace LectureQuick;

public sealed class Store : IDisposable
{
    static Store() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    readonly SqliteConnection db;
    public Store(string file)
    {
        db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());
        db.Open();
        using var setup=db.CreateCommand();
        setup.CommandText="""
          PRAGMA journal_mode=WAL;
          PRAGMA synchronous=FULL;
          PRAGMA busy_timeout=2000;
          CREATE TABLE IF NOT EXISTS kv(k TEXT PRIMARY KEY,v TEXT NOT NULL);
          CREATE TABLE IF NOT EXISTS events(seq INTEGER PRIMARY KEY,owner TEXT NOT NULL,payload TEXT NOT NULL);
          CREATE INDEX IF NOT EXISTS byOwner ON events(owner,seq);
          """;
        setup.ExecuteNonQuery();
    }
    public string? Get(string key)
    {
        using var query=db.CreateCommand();
        query.CommandText="SELECT v FROM kv WHERE k=$k";
        query.Parameters.AddWithValue("$k",key);
        return query.ExecuteScalar() as string;
    }
    public void Set(string key,string value,SqliteTransaction? tx=null)
    {
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="INSERT OR REPLACE INTO kv(k,v) VALUES($k,$v)";
        cmd.Parameters.AddWithValue("$k",key);cmd.Parameters.AddWithValue("$v",value);
        cmd.ExecuteNonQuery();
    }
    public Profile Load(string? account=null)
    {
        var key=account??Get("active")??"";
        var text=Get("profile:"+key);
        var data=text==null ? new Profile{Account=key}:JsonSerializer.Deserialize<Profile>(text,Bjt.Json)!;
        if(data.Account!=key || !data.Rules.Valid)throw new InvalidDataException("本地账号或条件损坏，已停止。");
        return data;
    }
    public void Save(Profile p, IReadOnlyList<LogItem> items)
    {
        using var tx=db.BeginTransaction();
        Set("active",p.Account,tx);
        Set("profile:"+p.Account,JsonSerializer.Serialize(p,Bjt.Json),tx);
        foreach(var item in items)
        {
            using var q=db.CreateCommand();
            q.Transaction=tx;
            q.CommandText="INSERT INTO events(owner,payload) VALUES ($o,$p)";
            q.Parameters.AddWithValue("$o",p.Account);
            q.Parameters.AddWithValue("$p",JsonSerializer.Serialize(item,Bjt.Json));
            q.ExecuteNonQuery();
        }
        if(items.Count>0)
        {
            using var trim=db.CreateCommand();
            trim.Transaction=tx;
            trim.CommandText="DELETE FROM events WHERE seq <= (SELECT seq FROM events ORDER BY seq DESC LIMIT 1 OFFSET 10000)";
            trim.ExecuteNonQuery();
        }
        tx.Commit();
    }
    public List<LogItem> Read(string owner,int count=250)
    {
        using var q=db.CreateCommand();
        q.CommandText="SELECT payload FROM events WHERE owner=$owner ORDER BY seq DESC LIMIT $count";
        q.Parameters.AddWithValue("$owner",owner);q.Parameters.AddWithValue("$count",count);
        using var r=q.ExecuteReader();
        var results=new List<LogItem>();
        while(r.Read())results.Add(JsonSerializer.Deserialize<LogItem>(r.GetString(0),Bjt.Json)!);
        return results;
    }
    public void Dispose()=>db.Dispose();
}
