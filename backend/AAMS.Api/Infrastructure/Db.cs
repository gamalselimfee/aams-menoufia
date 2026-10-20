using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Aams.Api.Infrastructure;

/// <summary>معاملات الاستعلام: قاموس اسم ← قيمة (بدون @)</summary>
public sealed class P : Dictionary<string, object?>
{
    public P() : base(StringComparer.OrdinalIgnoreCase) { }
    public P(object anonymous) : this()
    {
        foreach (var pi in anonymous.GetType().GetProperties()) this[pi.Name] = pi.GetValue(anonymous);
    }
    public P With(string key, object? value) { this[key] = value; return this; }
}

public sealed class Row : Dictionary<string, object?>
{
    public Row(int capacity) : base(capacity, StringComparer.OrdinalIgnoreCase) { }
    public int Int(string k) => this.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : 0;
    public int? IntN(string k) => this.TryGetValue(k, out var v) && v != null ? Convert.ToInt32(v) : null;
    public string Str(string k) => this.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) ?? "" : "";
    public string? StrN(string k) => this.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : null;
    public bool Bool(string k) => this.TryGetValue(k, out var v) && v != null && Convert.ToBoolean(v);
    public DateTime? Date(string k) => this.TryGetValue(k, out var v) && v != null ? Convert.ToDateTime(v) : null;
}

/// <summary>طبقة وصول خفيفة للبيانات فوق ADO.NET</summary>
public sealed class Db
{
    private readonly string _cs;
    public Db(IConfiguration cfg)
    {
        _cs = cfg.GetConnectionString("Default")
              ?? throw new InvalidOperationException("ConnectionStrings:Default غير موجود في ملف الإعدادات");
    }

    public async Task<DbConnection> OpenAsync()
    {
        var c = new SqlConnection(_cs);
        await c.OpenAsync();
        return c;
    }

    public async Task<T> UseAsync<T>(Func<DbTx, Task<T>> work)
    {
        await using var c = await OpenAsync();
        return await work(new DbTx(c, null));
    }

    public async Task<T> TxAsync<T>(Func<DbTx, Task<T>> work)
    {
        await using var c = await OpenAsync();
        await using var t = await c.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            var r = await work(new DbTx(c, t));
            await t.CommitAsync();
            return r;
        }
        catch
        {
            try { await t.RollbackAsync(); } catch { /* تم التراجع بالفعل */ }
            throw;
        }
    }

    public Task TxAsync(Func<DbTx, Task> work) => TxAsync<int>(async tx => { await work(tx); return 0; });

    public Task<List<Row>> RowsAsync(string sql, object? p = null) => UseAsync(t => t.RowsAsync(sql, p));
    public Task<Row?> RowAsync(string sql, object? p = null) => UseAsync(t => t.RowAsync(sql, p));
    public Task<int> ExecAsync(string sql, object? p = null) => UseAsync(t => t.ExecAsync(sql, p));
    public Task<T?> ScalarAsync<T>(string sql, object? p = null) => UseAsync(t => t.ScalarAsync<T>(sql, p));
    public Task<List<T>> ColumnAsync<T>(string sql, object? p = null) => UseAsync(t => t.ColumnAsync<T>(sql, p));
}

public sealed class DbTx
{
    public DbConnection Conn { get; }
    public DbTransaction? Tx { get; }
    public DbTx(DbConnection conn, DbTransaction? tx) { Conn = conn; Tx = tx; }

    private DbCommand Cmd(string sql, object? p)
    {
        var cmd = Conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = Tx;
        cmd.CommandTimeout = 60;
        if (p != null)
        {
            IEnumerable<KeyValuePair<string, object?>> pairs = p is IDictionary<string, object?> d
                ? d
                : p.GetType().GetProperties().Select(pi => new KeyValuePair<string, object?>(pi.Name, pi.GetValue(p)));
            foreach (var (k, v) in pairs)
            {
                var prm = cmd.CreateParameter();
                prm.ParameterName = "@" + k;
                switch (v)
                {
                    case null: prm.Value = DBNull.Value; break;
                    case string s: prm.DbType = DbType.String; prm.Size = s.Length > 4000 ? -1 : 4000; prm.Value = s; break;
                    case bool b: prm.DbType = DbType.Boolean; prm.Value = b; break;
                    case DateTime dt: prm.DbType = DbType.DateTime2; prm.Value = dt; break;
                    case DateOnly dO: prm.DbType = DbType.Date; prm.Value = dO.ToDateTime(TimeOnly.MinValue); break;
                    case Enum e: prm.Value = e.ToString(); break;
                    default: prm.Value = v; break;
                }
                cmd.Parameters.Add(prm);
            }
        }
        return cmd;
    }

    public async Task<List<Row>> RowsAsync(string sql, object? p = null)
    {
        await using var cmd = Cmd(sql, p);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<Row>();
        while (await r.ReadAsync())
        {
            var row = new Row(r.FieldCount);
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(row);
        }
        return list;
    }

    public async Task<Row?> RowAsync(string sql, object? p = null) => (await RowsAsync(sql, p)).FirstOrDefault();

    public async Task<int> ExecAsync(string sql, object? p = null)
    {
        await using var cmd = Cmd(sql, p);
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<T?> ScalarAsync<T>(string sql, object? p = null)
    {
        await using var cmd = Cmd(sql, p);
        var v = await cmd.ExecuteScalarAsync();
        if (v == null || v is DBNull) return default;
        var t = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T)Convert.ChangeType(v, t);
    }

    public async Task<List<T>> ColumnAsync<T>(string sql, object? p = null)
    {
        var rows = await RowsAsync(sql, p);
        var t = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return rows.Where(r => r.Values.First() != null).Select(r => (T)Convert.ChangeType(r.Values.First()!, t)).ToList();
    }

    /// <summary>إدراج وإرجاع المعرف الجديد</summary>
    public async Task<int> InsertAsync(string sql, object? p = null)
        => await ScalarAsync<int>(sql + "; SELECT CAST(SCOPE_IDENTITY() AS INT);", p);
}

public static class SqlList
{
    /// <summary>يحول قائمة أرقام إلى نص مفصول بفواصل لاستخدامه مع STRING_SPLIT</summary>
    public static string Ids(IEnumerable<int>? ids) => string.Join(",", (ids ?? Array.Empty<int>()).Distinct());
}
