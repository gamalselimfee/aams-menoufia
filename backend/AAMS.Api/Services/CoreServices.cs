using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Aams.Api.Services;

/// <summary>سجل التدقيق: المستخدم، الدور، العملية، التفاصيل، عنوان IP، الوقت (FR-041..045)</summary>
public sealed class AuditService
{
    private readonly Db _db; private readonly IHttpContextAccessor _acc; private readonly CurrentUser _user;
    public AuditService(Db db, IHttpContextAccessor acc, CurrentUser user) { _db = db; _acc = acc; _user = user; }

    public Task LogAsync(string action, string? details = null, string? entityType = null, object? entityId = null, DbTx? tx = null,
        int? userId = null, string? userName = null)
    {
        var ctx = _acc.HttpContext;
        var p = new P
        {
            ["UserId"] = userId ?? (_user.IsAuthenticated ? _user.Id : null),
            ["UserName"] = userName ?? (_user.IsAuthenticated ? _user.Name : null),
            ["ActiveRole"] = _user.IsAuthenticated ? _user.Role : null,
            ["Action"] = action,
            ["EntityType"] = entityType,
            ["EntityId"] = entityId?.ToString(),
            ["Details"] = details is { Length: > 2000 } ? details[..2000] : details,
            ["IpAddress"] = ctx?.Connection.RemoteIpAddress?.MapToIPv4().ToString(),
            ["UserAgent"] = ctx?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? (ua.Length > 300 ? ua[..300] : ua) : null
        };
        const string sql = @"INSERT dbo.AuditLogs(UserId,UserName,ActiveRole,Action,EntityType,EntityId,Details,IpAddress,UserAgent)
                             VALUES (@UserId,@UserName,@ActiveRole,@Action,@EntityType,@EntityId,@Details,@IpAddress,@UserAgent)";
        return tx != null ? tx.ExecAsync(sql, p) : _db.ExecAsync(sql, p);
    }
}

/// <summary>قناة الإشعارات الفورية (SignalR)</summary>
[Authorize]
public sealed class NotificationHub : Hub { }

public sealed class NotificationService
{
    private readonly Db _db; private readonly IHubContext<NotificationHub> _hub;
    public NotificationService(Db db, IHubContext<NotificationHub> hub) { _db = db; _hub = hub; }

    /// <summary>يحفظ الإشعار لكل مستخدم ويرسله فورًا لمن يتصفح المنظومة الآن</summary>
    public async Task SendAsync(IEnumerable<int> userIds, string text, string? link = null, DbTx? tx = null)
    {
        var ids = userIds.Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return;
        if (text.Length > 500) text = text[..500];
        const string sql = @"INSERT dbo.Notifications(UserId,Text,Link)
                             SELECT CAST(value AS INT), @text, @link FROM STRING_SPLIT(@ids, ',')";
        var p = new { ids = SqlList.Ids(ids), text, link };
        if (tx != null) await tx.ExecAsync(sql, p); else await _db.ExecAsync(sql, p);
        try { await _hub.Clients.Users(ids.Select(i => i.ToString()).ToList()).SendAsync("notify", new { text, link }); }
        catch { /* الإشعار محفوظ في قاعدة البيانات حتى لو فشل الإرسال الفوري */ }
    }
}

/// <summary>حساب التزام المرشدين برفع التقارير الشهرية</summary>
public sealed class ComplianceService
{
    private readonly Db _db; private readonly AppClock _clock; private readonly SettingsService _settings;
    public ComplianceService(Db db, AppClock clock, SettingsService settings) { _db = db; _clock = clock; _settings = settings; }

    public sealed record Result(List<Row> Rows, int Total, int Submitted, int OnTime, List<Row> Late, int Rate, bool PastDeadline, DateTime DeadlineUtc, string Period);

    /// <param name="scopeSql">شرط على الجدول u (المستخدمين)</param>
    public async Task<Result> ComputeAsync(string scopeSql, P p, string? period = null)
    {
        period ??= _clock.PreviousPeriod;
        var deadline = _clock.DeadlineUtc(period, await _settings.DeadlineDayAsync());
        p["period"] = period; p["deadline"] = deadline;
        var rows = await _db.RowsAsync($@"
            SELECT u.Id, u.FullName, u.FacultyId, u.DepartmentId, f.Name AS FacultyName, d.Name AS DepartmentName, u.LastLoginAt, ap.MaxLoad,
                   (SELECT COUNT(*) FROM dbo.Students s WHERE s.AdvisorId = u.Id AND s.IsActive = 1) AS StudentsCount,
                   rp.Id AS ReportId, rp.SubmittedAt, rp.Status AS ReportStatus, rp.Stage AS ReportStage
            FROM dbo.Users u
            JOIN dbo.AdvisorProfiles ap ON ap.UserId = u.Id AND ap.Status = 'Active'
            LEFT JOIN dbo.Faculties f ON f.Id = u.FacultyId
            LEFT JOIN dbo.Departments d ON d.Id = u.DepartmentId
            OUTER APPLY (SELECT TOP 1 r.Id, r.SubmittedAt, r.Status, r.Stage FROM dbo.Reports r
                         WHERE r.AuthorId = u.Id AND r.AuthorRole = 'ADV' AND r.ReportType = 'Monthly' AND r.Period = @period AND r.Status <> 'Draft'
                         ORDER BY r.SubmittedAt) rp
            WHERE u.IsActive = 1 AND u.CreatedAt <= @deadline
              AND EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles ro ON ro.Id = ur.RoleId WHERE ur.UserId = u.Id AND ro.Code = 'ADV')
              AND {scopeSql}
            ORDER BY f.Name, d.Name, u.FullName", p);
        var past = DateTime.UtcNow > deadline;
        int sub = 0, onTime = 0; var late = new List<Row>();
        foreach (var r in rows)
        {
            var submitted = r["ReportId"] != null;
            var ot = submitted && r.Date("SubmittedAt") <= deadline;
            r["Submitted"] = submitted; r["OnTime"] = ot; r["Late"] = !submitted && past;
            if (submitted) sub++;
            if (ot) onTime++;
            if (!submitted && past) late.Add(r);
        }
        return new Result(rows, rows.Count, sub, onTime, late, rows.Count == 0 ? 0 : (int)Math.Round(sub * 100.0 / rows.Count), past, deadline, period);
    }

    public sealed record Sum(int Total, int Submitted, int OnTime, int Late, int Rate);

    public static Sum Summary(IEnumerable<Row> rows)
    {
        var list = rows.ToList();
        int total = list.Count, sub = list.Count(r => r.Bool("Submitted")), ot = list.Count(r => r.Bool("OnTime")), late = list.Count(r => r.Bool("Late"));
        return new Sum(total, sub, ot, late, total == 0 ? 0 : (int)Math.Round(sub * 100.0 / total));
    }
}

/// <summary>مسار اعتماد التقارير: 1 المرشد ← 2 منسق القسم ← 3 وحدة الكلية ← 4 الوحدة المركزية</summary>
public static class Workflow
{
    public static readonly Dictionary<int, string> StageNames = new()
    {
        [1] = "المرشد الأكاديمي", [2] = "منسق القسم", [3] = "وحدة الإرشاد بالكلية", [4] = "الوحدة المركزية"
    };
    public static int AuthorLevel(string role) => role switch
    {
        RoleCodes.ADV => 1, RoleCodes.DCO => 2, RoleCodes.FAU or RoleCodes.FAM => 3, _ => 4
    };
    public static readonly string[] ReportCreators = { RoleCodes.ADV, RoleCodes.DCO, RoleCodes.FAU, RoleCodes.FAM, RoleCodes.UAU, RoleCodes.UAM };
    public static readonly string[] ReportTypes = { "Monthly", "Semester", "Annual", "Achievement", "Cases", "Performance", "KPI" };
    public static readonly string[] AdvisorReportTypes = { "Monthly", "Semester", "Annual", "Cases" };
    public static readonly Dictionary<string, string> TypeNames = new()
    {
        ["Monthly"] = "شهري", ["Semester"] = "فصلي", ["Annual"] = "سنوي", ["Achievement"] = "إنجاز",
        ["Cases"] = "حالات", ["Performance"] = "أداء", ["KPI"] = "مؤشرات أداء"
    };

    /// <summary>شرط SQL للتقارير التي يحق للمستخدم الحالي مراجعتها (الجدول r)</summary>
    public static string ReviewableSql(CurrentUser u, P p)
    {
        p["rvMe"] = u.Id; p["rvFac"] = u.FacultyId ?? -1; p["rvDept"] = u.DepartmentId ?? -1;
        return u.Role switch
        {
            RoleCodes.DCO => "(r.Status='Pending' AND r.Stage=2 AND r.DepartmentId=@rvDept AND r.AuthorId<>@rvMe)",
            // رئيس القسم يراجع في المرحلة الثانية فقط إذا كان المرسل هو منسق القسم الوحيد
            RoleCodes.HOD => @"(r.Status='Pending' AND r.Stage=2 AND r.DepartmentId=@rvDept AND NOT EXISTS (
                                 SELECT 1 FROM dbo.Users x JOIN dbo.UserRoles xr ON xr.UserId=x.Id JOIN dbo.Roles xo ON xo.Id=xr.RoleId
                                 WHERE xo.Code='DCO' AND x.DepartmentId=r.DepartmentId AND x.IsActive=1 AND x.Id<>r.AuthorId))",
            RoleCodes.FAU or RoleCodes.FAM => "(r.Status='Pending' AND r.Stage=3 AND r.FacultyId=@rvFac)",
            RoleCodes.UAU or RoleCodes.UAM => "(r.Status='Pending' AND r.Stage=4)",
            _ => "1=0"
        };
    }

    /// <summary>شرط SQL للتقارير المرئية للمستخدم الحالي (الجدول r)</summary>
    public static string VisibleSql(CurrentUser u, P p)
    {
        p["vMe"] = u.Id; p["vFac"] = u.FacultyId ?? -1; p["vDept"] = u.DepartmentId ?? -1;
        var own = "r.AuthorId=@vMe";
        return u.Role switch
        {
            RoleCodes.ADM => "1=1",
            RoleCodes.HOD => $"({own} OR (r.DepartmentId=@vDept AND r.Status<>'Draft'))",
            RoleCodes.DCO => $"({own} OR (r.DepartmentId=@vDept AND r.AuthorRole='ADV' AND r.Status<>'Draft'))",
            RoleCodes.FAU or RoleCodes.FAM => $"({own} OR (r.FacultyId=@vFac AND r.Status<>'Draft' AND (r.Stage>=3 OR r.Status='Approved')))",
            RoleCodes.UAU or RoleCodes.UAM => $"({own} OR (r.Status<>'Draft' AND (r.Stage>=4 OR r.Status='Approved')))",
            _ => own
        };
    }

    /// <summary>المراجعون في مرحلة معينة لتقرير معين</summary>
    public static async Task<List<int>> ReviewersAsync(DbTx tx, int stage, int? facultyId, int? departmentId, int authorId)
    {
        const string byRole = @"SELECT DISTINCT u.Id FROM dbo.Users u JOIN dbo.UserRoles ur ON ur.UserId=u.Id JOIN dbo.Roles ro ON ro.Id=ur.RoleId
                                WHERE u.IsActive=1 AND ro.Code IN (SELECT value FROM STRING_SPLIT(@codes, ',')) ";
        switch (stage)
        {
            case 2:
                var dcos = await tx.ColumnAsync<int>(byRole + "AND u.DepartmentId=@d AND u.Id<>@a", new { codes = "DCO", d = departmentId ?? -1, a = authorId });
                return dcos.Count > 0 ? dcos : await tx.ColumnAsync<int>(byRole + "AND u.DepartmentId=@d", new { codes = "HOD", d = departmentId ?? -1 });
            case 3:
                return await tx.ColumnAsync<int>(byRole + "AND u.FacultyId=@f", new { codes = "FAU,FAM", f = facultyId ?? -1 });
            case 4:
                return await tx.ColumnAsync<int>(byRole, new { codes = "UAU,UAM" });
            default: return new();
        }
    }
}

/// <summary>قواعد المراسلة حسب التسلسل الإداري</summary>
public static class MessagingRules
{
    private const string HasRole = "EXISTS (SELECT 1 FROM dbo.UserRoles xr JOIN dbo.Roles xo ON xo.Id=xr.RoleId WHERE xr.UserId=u.Id AND xo.Code IN ({0}))";
    private static string R(string codes) => string.Format(HasRole, codes);

    /// <summary>شرط على الجدول u لمن يحق للمستخدم الحالي مراسلتهم</summary>
    public static string AllowedSql(CurrentUser me, P p)
    {
        p["mMe"] = me.Id; p["mFac"] = me.FacultyId ?? -1; p["mDept"] = me.DepartmentId ?? -1;
        var baseCond = $"u.IsActive=1 AND u.Id<>@mMe AND NOT {R("'STD'")}";
        var rule = me.Role switch
        {
            RoleCodes.ADM => "1=1",
            RoleCodes.UAU or RoleCodes.UAM => R("'UAU','UAM','FAU','FAM','ADM'"),
            RoleCodes.FAU or RoleCodes.FAM => $"({R("'UAU','UAM'")} OR (u.FacultyId=@mFac AND {R("'FAU','FAM','DCO','HOD'")}))",
            RoleCodes.DCO or RoleCodes.HOD => $"((u.FacultyId=@mFac AND {R("'FAU','FAM'")}) OR (u.DepartmentId=@mDept AND {R("'ADV','DCO','HOD'")}))",
            RoleCodes.ADV => $"(u.DepartmentId=@mDept AND {R("'DCO','HOD'")})",
            _ => "1=0"
        };
        return $"{baseCond} AND {rule}";
    }

    public sealed record Group(string Key, string Name, string Sql);

    /// <summary>مجموعات التعميم المتاحة للدور الحالي</summary>
    public static List<Group> Groups(CurrentUser me)
    {
        var g = new List<Group>();
        var active = $"u.IsActive=1 AND NOT {R("'STD'")}";
        if (RoleCodes.IsUni(me.Role))
        {
            g.Add(new("allfac", "جميع وحدات الإرشاد بالكليات", $"{active} AND {R("'FAU','FAM'")}"));
            g.Add(new("all", "جميع مستخدمي المنظومة", active));
        }
        if (RoleCodes.IsFacultyUnit(me.Role))
            g.Add(new("facall", "جميع منسقي ومرشدي الكلية", $"{active} AND u.FacultyId=@mFac AND {R("'DCO','ADV','HOD'")}"));
        if (me.Role is RoleCodes.DCO or RoleCodes.HOD)
            g.Add(new("deptall", "جميع مرشدي القسم", $"{active} AND u.DepartmentId=@mDept AND {R("'ADV'")}"));
        return g;
    }
}
