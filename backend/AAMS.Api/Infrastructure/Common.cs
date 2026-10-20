using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;

namespace Aams.Api.Infrastructure;

/// <summary>خطأ متوقع يُعرض للمستخدم برسالة عربية واضحة</summary>
public sealed class AppException : Exception
{
    public int Status { get; }
    public AppException(int status, string message) : base(message) { Status = status; }
    public static AppException BadRequest(string m) => new(400, m);
    public static AppException Forbidden(string m = "ليست لديك صلاحية لتنفيذ هذا الإجراء") => new(403, m);
    public static AppException NotFound(string m = "العنصر المطلوب غير موجود") => new(404, m);
    public static AppException Conflict(string m) => new(409, m);
}

public sealed class ErrorMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorMiddleware> _log;
    public ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> log) { _next = next; _log = log; }

    public async Task Invoke(HttpContext ctx)
    {
        try { await _next(ctx); }
        catch (AppException ex) { await Write(ctx, ex.Status, ex.Message); }
        catch (DbException ex) when (SqlNumber(ex) is >= 50000 and < 60000)
        {
            // أخطاء قواعد العمل المرفوعة من قاعدة البيانات (THROW 5xxxx)
            await Write(ctx, 400, ex.Message);
        }
        catch (DbException ex) when (SqlNumber(ex) is 2601 or 2627)
        {
            await Write(ctx, 409, "توجد بيانات مكررة (مثل بريد إلكتروني أو رقم جامعي مستخدم من قبل)");
        }
        catch (DbException ex) when (SqlNumber(ex) == 547)
        {
            await Write(ctx, 409, "لا يمكن تنفيذ العملية لارتباط هذا العنصر ببيانات أخرى");
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
            await Write(ctx, 500, "حدث خطأ غير متوقع في الخادم. تم تسجيل الخطأ، يرجى المحاولة لاحقًا.");
        }
    }

    private static int SqlNumber(DbException ex)
    {
        var p = ex.GetType().GetProperty("Number");
        return p?.GetValue(ex) is int n ? n : 0;
    }

    private static async Task Write(HttpContext ctx, int status, string message)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { message }, JsonCfg.Options));
    }
}

public static class JsonCfg
{
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));
    public static JsonSerializerOptions Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        o.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        o.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        if (!o.Converters.Any(c => c is UtcDateTimeConverter)) o.Converters.Add(new UtcDateTimeConverter());
        return o;
    }
}

/// <summary>كل التواريخ مخزنة بتوقيت UTC؛ نضيف Z عند الإرسال للواجهة</summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var d = reader.GetDateTime();
        return d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, d.Kind == DateTimeKind.Unspecified ? DateTimeKind.Unspecified : DateTimeKind.Utc);
    }
    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        => writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ"));
}

/// <summary>الوقت المحلي للجامعة (القاهرة) وحساب فترات التقارير ومواعيدها</summary>
public sealed class AppClock
{
    private readonly TimeZoneInfo _tz;
    public AppClock(IConfiguration cfg)
    {
        var id = cfg["App:TimeZone"] ?? "Africa/Cairo";
        try { _tz = TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch { try { _tz = TimeZoneInfo.FindSystemTimeZoneById("Egypt Standard Time"); } catch { _tz = TimeZoneInfo.Utc; } }
    }
    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _tz);
    public string CurrentPeriod => LocalNow.ToString("yyyy-MM");
    public string PreviousPeriod => new DateTime(LocalNow.Year, LocalNow.Month, 1).AddMonths(-1).ToString("yyyy-MM");
    public static bool IsPeriod(string? p) => p != null && System.Text.RegularExpressions.Regex.IsMatch(p, @"^\d{4}-(0[1-9]|1[0-2])$");

    /// <summary>آخر موعد لرفع تقرير الفترة = نهاية يوم (deadlineDay) من الشهر التالي بالتوقيت المحلي، محولًا إلى UTC</summary>
    public DateTime DeadlineUtc(string period, int deadlineDay)
    {
        var y = int.Parse(period[..4]); var m = int.Parse(period[5..7]);
        var next = new DateTime(y, m, 1).AddMonths(1);
        var day = Math.Min(Math.Max(deadlineDay, 1), DateTime.DaysInMonth(next.Year, next.Month));
        var localEnd = new DateTime(next.Year, next.Month, day, 23, 59, 59, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(localEnd, _tz);
    }
    public DateTime LocalMonthStartUtc(string period)
    {
        var y = int.Parse(period[..4]); var m = int.Parse(period[5..7]);
        return TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, m, 1, 0, 0, 0, DateTimeKind.Unspecified), _tz);
    }
}

/// <summary>إعدادات النظام المخزنة في جدول SystemSettings</summary>
public sealed class SettingsService
{
    private readonly Db _db; private readonly IMemoryCache _cache;
    public SettingsService(Db db, IMemoryCache cache) { _db = db; _cache = cache; }
    public async Task<Dictionary<string, string>> AllAsync()
        => (await _cache.GetOrCreateAsync("settings", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            var rows = await _db.RowsAsync("SELECT SettingKey, SettingValue FROM dbo.SystemSettings");
            return rows.ToDictionary(r => r.Str("SettingKey"), r => r.Str("SettingValue"));
        }))!;
    public async Task<int> IntAsync(string key, int fallback)
        => (await AllAsync()).TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;
    public Task<int> DeadlineDayAsync() => IntAsync("ReportDeadlineDay", 5);
    public void Invalidate() => _cache.Remove("settings");
}

public static class Text
{
    public static string Req(string? s, string field, int max = 500)
    {
        var v = (s ?? "").Trim();
        if (v.Length == 0) throw AppException.BadRequest($"حقل «{field}» مطلوب");
        if (v.Length > max) throw AppException.BadRequest($"حقل «{field}» أطول من المسموح ({max} حرف)");
        return v;
    }
    public static string? Opt(string? s, int max = 4000)
    {
        var v = s?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        return v.Length > max ? v[..max] : v;
    }
    public static string Like(string? s) => "%" + (s ?? "").Trim().Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%";
}

public sealed record Paged(int Page, int PageSize)
{
    public static Paged From(int? page, int? pageSize, int max = 200)
        => new(Math.Max(page ?? 1, 1), Math.Clamp(pageSize ?? 50, 1, max));
    public int Offset => (Page - 1) * PageSize;
}
