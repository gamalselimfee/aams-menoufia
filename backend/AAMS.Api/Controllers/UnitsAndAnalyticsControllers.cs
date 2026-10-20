using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Aams.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Aams.Api.Controllers;

public sealed record UnitInfoBody(string? UnitEmail, string? UnitPhone, string? UnitLocation, DateTime? UnitFormedOn);
public sealed record CommitteeBody(string? Name, string? Mandate, List<int>? MemberIds);
public sealed record DecisionBody(string? Text, DateTime? DecidedOn);
public sealed record UserIdBody(int UserId);

/// <summary>وحدات الإرشاد بالكليات (FR-019..022)</summary>
[Route("api/units"), Perm("units", 1)]
public sealed class UnitsController : ApiBase
{
    private void CheckFaculty(int facultyId)
    {
        if (RoleCodes.IsUni(Me.Role)) return;
        if (RoleCodes.IsFacultyUnit(Me.Role) && Me.FacultyId == facultyId) return;
        throw AppException.Forbidden("هذه الكلية خارج نطاقك");
    }

    [HttpGet("{facultyId:int}")]
    public async Task<IActionResult> Get(int facultyId)
    {
        CheckFaculty(facultyId);
        var f = await Db.RowAsync("SELECT Id, Name, UnitEmail, UnitPhone, UnitLocation, UnitFormedOn FROM dbo.Faculties WHERE Id=@facultyId", new { facultyId }) ?? throw AppException.NotFound();
        const string withRoles = @"SELECT u.Id, u.FullName, u.Email, d.Name AS DepartmentName,
                (SELECT STRING_AGG(r.Code, ',') WITHIN GROUP (ORDER BY r.SortOrder) FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id) AS Roles
            FROM dbo.Users u LEFT JOIN dbo.Departments d ON d.Id=u.DepartmentId
            WHERE u.IsActive=1 AND u.FacultyId=@facultyId AND EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code IN ({0}))
            ORDER BY u.FullName";
        var members = await Db.RowsAsync(string.Format(withRoles, "'FAU','FAM'"), new { facultyId });
        var coordinators = await Db.RowsAsync(string.Format(withRoles, "'DCO'"), new { facultyId });
        var committees = await Db.RowsAsync(@"SELECT c.Id, c.Name, c.Mandate,
                (SELECT STRING_AGG(u.FullName, N'، ') FROM dbo.CommitteeMembers m JOIN dbo.Users u ON u.Id=m.UserId WHERE m.CommitteeId=c.Id) AS Members
            FROM dbo.Committees c WHERE c.FacultyId=@facultyId ORDER BY c.Id", new { facultyId });
        var decisions = await Db.RowsAsync("SELECT d.Id, d.Text, d.DecidedOn, u.FullName AS CreatedByName FROM dbo.UnitDecisions d JOIN dbo.Users u ON u.Id=d.CreatedBy WHERE d.FacultyId=@facultyId ORDER BY d.DecidedOn DESC, d.Id DESC", new { facultyId });

        var p = new P { ["facultyId"] = facultyId };
        var comp = await Compliance.ComputeAsync("u.FacultyId=@facultyId", p);
        var cur = Clock.CurrentPeriod;
        var sessions = await Db.RowsAsync("SELECT AdvisorId, COUNT(*) AS N FROM dbo.AdvisingSessions WHERE CONVERT(CHAR(7), SessionDate, 120)=@cur AND AdvisorId IN (SELECT Id FROM dbo.Users WHERE FacultyId=@facultyId) GROUP BY AdvisorId",
            new { cur, facultyId });
        var sMap = sessions.ToDictionary(r => r.Int("AdvisorId"), r => r.Int("N"));
        foreach (var r in comp.Rows) r["SessionsThisMonth"] = sMap.TryGetValue(r.Int("Id"), out var n) ? n : 0;

        var depts = await Db.RowsAsync(@"SELECT d.Id, d.Name,
                (SELECT TOP 1 r.Status FROM dbo.Reports r WHERE r.DepartmentId=d.Id AND r.AuthorRole='DCO' AND r.Period=@period ORDER BY r.Id DESC) AS ConsolidatedStatus,
                (SELECT TOP 1 r.Stage FROM dbo.Reports r WHERE r.DepartmentId=d.Id AND r.AuthorRole='DCO' AND r.Period=@period ORDER BY r.Id DESC) AS ConsolidatedStage,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1) AS StudentsCount,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1 AND s.AdvisorId IS NULL) AS Unassigned
            FROM dbo.Departments d WHERE d.FacultyId=@facultyId AND d.IsActive=1 ORDER BY d.Name", new { facultyId, period = comp.Period });
        foreach (var d in depts)
        {
            var rows = comp.Rows.Where(r => r.IntN("DepartmentId") == d.Int("Id"));
            d["Compliance"] = ComplianceService.Summary(rows);
        }
        return Ok(new { faculty = f, members, coordinators, committees, decisions, advisors = comp.Rows, departments = depts, period = comp.Period, compliance = ComplianceService.Summary(comp.Rows) });
    }

    [HttpPut("{facultyId:int}"), Perm("units", 2)]
    public async Task<IActionResult> UpdateInfo(int facultyId, UnitInfoBody b)
    {
        CheckFaculty(facultyId);
        await Db.ExecAsync("UPDATE dbo.Faculties SET UnitEmail=@e, UnitPhone=@ph, UnitLocation=@l, UnitFormedOn=@d WHERE Id=@facultyId",
            new { facultyId, e = Text.Opt(b.UnitEmail, 200), ph = Text.Opt(b.UnitPhone, 50), l = Text.Opt(b.UnitLocation, 300), d = b.UnitFormedOn?.Date });
        await Audit.LogAsync("تعديل", "تحديث بيانات وحدة الإرشاد بالكلية", "Faculty", facultyId);   // FR-019
        return Ok(new { ok = true });
    }

    [HttpGet("{facultyId:int}/candidates"), Perm("units", 2)]
    public async Task<IActionResult> Candidates(int facultyId)
    {
        CheckFaculty(facultyId);
        return Ok(await Db.RowsAsync(@"SELECT u.Id, u.FullName, d.Name AS DepartmentName FROM dbo.Users u LEFT JOIN dbo.Departments d ON d.Id=u.DepartmentId
            WHERE u.IsActive=1 AND u.FacultyId=@facultyId AND NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code IN ('FAU','FAM','STD'))
            ORDER BY u.FullName", new { facultyId }));
    }

    /// <summary>إضافة عضو للوحدة (FR-020)</summary>
    [HttpPost("{facultyId:int}/members"), Perm("units", 2)]
    public async Task<IActionResult> AddMember(int facultyId, UserIdBody b)
    {
        CheckFaculty(facultyId);
        var u = await Db.RowAsync("SELECT Id, FullName FROM dbo.Users WHERE Id=@id AND FacultyId=@facultyId AND IsActive=1", new { id = b.UserId, facultyId }) ?? throw AppException.BadRequest("المستخدم ليس من أعضاء الكلية");
        await Db.ExecAsync(@"IF NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=@id AND r.Code='FAM')
            INSERT dbo.UserRoles(UserId,RoleId) SELECT @id, Id FROM dbo.Roles WHERE Code='FAM'", new { id = b.UserId });
        Users.Invalidate(b.UserId);
        await Notify.SendAsync(new[] { b.UserId }, "تمت إضافتك عضوًا بوحدة الإرشاد الأكاديمي بالكلية", "/units");
        await Audit.LogAsync("تغيير الصلاحيات", $"إضافة {u.Str("FullName")} عضوًا بوحدة الكلية", "User", b.UserId);
        return Ok(new { ok = true });
    }

    [HttpPost("{facultyId:int}/committees"), Perm("units", 2)]
    public async Task<IActionResult> AddCommittee(int facultyId, CommitteeBody b)
    {
        CheckFaculty(facultyId);
        var name = Text.Req(b.Name, "اسم اللجنة", 200);
        await Db.TxAsync(async tx =>
        {
            var cid = await tx.InsertAsync("INSERT dbo.Committees(FacultyId,Name,Mandate) VALUES (@facultyId,@name,@m)", new { facultyId, name, m = Text.Opt(b.Mandate, 1000) });
            if (b.MemberIds is { Count: > 0 })
                await tx.ExecAsync("INSERT dbo.CommitteeMembers(CommitteeId,UserId) SELECT @cid, u.Id FROM dbo.Users u WHERE u.FacultyId=@facultyId AND u.Id IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@ids, ','))",
                    new { cid, facultyId, ids = SqlList.Ids(b.MemberIds) });
            await Audit.LogAsync("إنشاء", $"تشكيل لجنة: {name}", "Committee", cid, tx);
        });
        return Ok(new { ok = true });
    }

    [HttpPost("{facultyId:int}/decisions"), Perm("units", 2)]
    public async Task<IActionResult> AddDecision(int facultyId, DecisionBody b)
    {
        CheckFaculty(facultyId);
        var text = Text.Req(b.Text, "نص القرار", 2000);
        await Db.ExecAsync("INSERT dbo.UnitDecisions(FacultyId,Text,DecidedOn,CreatedBy) VALUES (@facultyId,@text,@d,@me)",
            new { facultyId, text, d = (b.DecidedOn ?? Clock.LocalNow).Date, me = Me.Id });
        await Audit.LogAsync("إنشاء", $"قرار وحدة: {(text.Length > 80 ? text[..80] : text)}", "Faculty", facultyId);
        return Ok(new { ok = true });
    }
}

public sealed record FacultyPlanBody(int? TotalTasks, int? DoneTasks);

/// <summary>الوحدة المركزية: متابعة الكليات، المؤشرات، الخطط، الرفع للإدارة العليا</summary>
[Route("api/central"), Perm("central", 1)]
public sealed class CentralController : ApiBase
{
    public static async Task<List<Row>> FacultyStatsAsync(Db db, ComplianceService comp)
    {
        var facs = await db.RowsAsync(@"SELECT f.Id, f.Name,
                (SELECT COUNT(*) FROM dbo.Departments d WHERE d.FacultyId=f.Id AND d.IsActive=1) AS Departments,
                (SELECT COUNT(*) FROM dbo.AdvisorProfiles ap JOIN dbo.Users u ON u.Id=ap.UserId WHERE u.FacultyId=f.Id AND ap.Status='Active' AND u.IsActive=1) AS Advisors,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.FacultyId=f.Id AND s.IsActive=1) AS Students,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.FacultyId=f.Id AND s.IsActive=1 AND s.AdvisorId IS NULL) AS Unassigned,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.FacultyId=f.Id AND s.IsActive=1 AND s.Gpa < 2) AS AtRisk,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE r.FacultyId=f.Id AND r.Status='Pending' AND r.Stage=3) AS PendingAtUnit,
                (SELECT COUNT(*) FROM dbo.Meetings m WHERE m.FacultyId=f.Id AND m.Status='Held') AS MeetingsHeld,
                (SELECT COUNT(*) FROM dbo.UnitDecisions x WHERE x.FacultyId=f.Id) AS Decisions,
                (SELECT COUNT(*) FROM dbo.Committees x WHERE x.FacultyId=f.Id) AS Committees,
                (SELECT TOP 1 CASE WHEN TotalTasks=0 THEN 0 ELSE DoneTasks*100/TotalTasks END FROM dbo.FacultyPlans fp WHERE fp.FacultyId=f.Id ORDER BY fp.Id DESC) AS PlanProgress
            FROM dbo.Faculties f WHERE f.IsActive=1 ORDER BY f.Id");
        var c = await comp.ComputeAsync("1=1", new P());
        foreach (var f in facs)
        {
            var rows = c.Rows.Where(r => r.IntN("FacultyId") == f.Int("Id")).ToList();
            f["Compliance"] = ComplianceService.Summary(rows);
            var assigned = f.Int("Students") - f.Int("Unassigned");
            f["AvgLoad"] = f.Int("Advisors") == 0 ? 0 : (int)Math.Round(assigned / (double)f.Int("Advisors"));
        }
        return facs;
    }

    [HttpGet("compare")]
    public async Task<IActionResult> Compare() => Ok(new { period = Clock.PreviousPeriod, faculties = await FacultyStatsAsync(Db, Compliance) });

    [HttpGet("kpis")]
    public async Task<IActionResult> Kpis()
    {
        var target = await Settings.IntAsync("TargetLoad", 30);
        var c = await Compliance.ComputeAsync("1=1", new P());
        var k = await Db.RowAsync(@"SELECT
                (SELECT COUNT(*) FROM dbo.Students WHERE IsActive=1) AS Students,
                (SELECT COUNT(*) FROM dbo.Students WHERE IsActive=1 AND AdvisorId IS NOT NULL) AS Assigned,
                (SELECT COUNT(*) FROM dbo.AdvisorProfiles ap JOIN dbo.Users u ON u.Id=ap.UserId WHERE ap.Status='Active' AND u.IsActive=1) AS Advisors,
                (SELECT COUNT(*) FROM dbo.Students WHERE IsActive=1 AND Gpa < 2) AS AtRisk,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.IsActive=1 AND s.Gpa < 2 AND EXISTS (SELECT 1 FROM dbo.AdvisingSessionStudents x WHERE x.StudentId=s.Id)) AS AtRiskFollowed,
                (SELECT AVG(CAST(DATEDIFF(HOUR, SubmittedAt, ApprovedAt) AS FLOAT))/24.0 FROM dbo.Reports WHERE Status='Approved' AND SubmittedAt IS NOT NULL AND ApprovedAt IS NOT NULL AND ApprovedAt > SubmittedAt) AS AvgApprovalDays,
                (SELECT COUNT(*) FROM dbo.Meetings WHERE Status='Held') AS MeetingsHeld,
                (SELECT COUNT(*) FROM dbo.MeetingTasks) AS Tasks,
                (SELECT COUNT(*) FROM dbo.MeetingTasks WHERE IsDone=1) AS TasksDone,
                (SELECT COUNT(*) FROM dbo.Faculties WHERE IsActive=1) AS Faculties") ?? new Row(0);
        int pctOf(int a, int b) => b == 0 ? 0 : (int)Math.Round(a * 100.0 / b);
        var ratio = k.Int("Advisors") == 0 ? 0 : (int)Math.Round(k.Int("Assigned") / (double)k.Int("Advisors"));
        var avgDays = k.TryGetValue("AvgApprovalDays", out var avgV) && avgV != null ? Math.Round(Convert.ToDouble(avgV), 1) : 0;
        var list = new List<object>
        {
            new { label = "عدد الطلاب لكل مرشد", value = ratio.ToString(), target = $"≤ {target}", achieved = ratio <= target },
            new { label = "الطلاب الموزعون على مرشدين", value = $"{pctOf(k.Int("Assigned"), k.Int("Students"))}%", target = "100%", achieved = k.Int("Assigned") == k.Int("Students") },
            new { label = "الالتزام برفع التقارير الشهرية", value = $"{c.Rate}%", target = "≥ 90%", achieved = c.Rate >= 90 },
            new { label = "الالتزام بالموعد المحدد", value = $"{pctOf(c.OnTime, c.Total)}%", target = "≥ 85%", achieved = pctOf(c.OnTime, c.Total) >= 85 },
            new { label = "متوسط زمن الاعتماد الكامل للتقرير", value = $"{avgDays} يوم", target = "≤ 7 أيام", achieved = avgDays <= 7 },
            new { label = "الطلاب المتعثرون الذين تمت متابعتهم", value = $"{pctOf(k.Int("AtRiskFollowed"), k.Int("AtRisk"))}%", target = "≥ 80%", achieved = pctOf(k.Int("AtRiskFollowed"), k.Int("AtRisk")) >= 80 },
            new { label = "اجتماعات منعقدة", value = k.Int("MeetingsHeld").ToString(), target = $"≥ {k.Int("Faculties")}", achieved = k.Int("MeetingsHeld") >= k.Int("Faculties") },
            new { label = "إنجاز تكليفات الاجتماعات", value = $"{pctOf(k.Int("TasksDone"), k.Int("Tasks"))}%", target = "≥ 75%", achieved = pctOf(k.Int("TasksDone"), k.Int("Tasks")) >= 75 },
        };
        return Ok(new { period = c.Period, kpis = list });
    }

    [HttpGet("plans")]
    public async Task<IActionResult> Plans() => Ok(await Db.RowsAsync(@"SELECT fp.Id, fp.FacultyId, f.Name AS FacultyName, fp.Title, fp.TotalTasks, fp.DoneTasks, t.Name AS TermName
        FROM dbo.FacultyPlans fp JOIN dbo.Faculties f ON f.Id=fp.FacultyId LEFT JOIN dbo.AcademicTerms t ON t.Id=fp.TermId ORDER BY f.Id"));

    [HttpPut("plans/{id:int}"), Perm("central", 2)]
    public async Task<IActionResult> UpdatePlan(int id, FacultyPlanBody b)
    {
        var total = Math.Clamp(b.TotalTasks ?? 0, 0, 1000); var doneN = Math.Clamp(b.DoneTasks ?? 0, 0, total);
        if (await Db.ExecAsync("UPDATE dbo.FacultyPlans SET TotalTasks=@total, DoneTasks=@doneN WHERE Id=@id", new { id, total, doneN }) == 0) throw AppException.NotFound();
        await Audit.LogAsync("تعديل", $"تحديث تنفيذ خطة كلية ({doneN}/{total})", "FacultyPlan", id);
        return Ok(new { ok = true });
    }

    [HttpGet("upper-reports")]
    public async Task<IActionResult> UpperReports() => Ok(await Db.RowsAsync(@"SELECT r.Id, r.Title, r.Period, r.Status, r.SubmittedAt, u.FullName AS AuthorName
        FROM dbo.Reports r JOIN dbo.Users u ON u.Id=r.AuthorId WHERE r.AuthorRole IN ('UAU','UAM') ORDER BY r.Id DESC"));

    /// <summary>إعداد تقرير مؤشرات مجمع على مستوى الجامعة ورفعه للإدارة العليا</summary>
    [HttpPost("upper-report"), Perm("central", 2), RolesOnly(RoleCodes.UAU, RoleCodes.UAM)]
    public async Task<IActionResult> CreateUpperReport()
    {
        var facs = await FacultyStatsAsync(Db, Compliance);
        var c = await Compliance.ComputeAsync("1=1", new P());
        var sums = await Db.RowAsync(@"SELECT ISNULL(SUM(StudentsMet),0) AS Met, ISNULL(SUM(IndividualSessions),0) AS Ind, ISNULL(SUM(GroupSessions),0) AS Grp, ISNULL(SUM(ReferredCases),0) AS Refd
            FROM dbo.Reports WHERE AuthorRole='ADV' AND Period=@p AND Status NOT IN ('Draft','Rejected')", new { p = c.Period }) ?? new Row(0);
        string Comp(Row f) => $"{((ComplianceService.Sum)f["Compliance"]!).Rate}%";
        var activities = $"نسبة الالتزام برفع التقارير الشهرية على مستوى الجامعة: {c.Rate}%.\n" +
                         string.Join("\n", facs.Select(f => $"{f.Str("Name")}: {f.Int("Advisors")} مرشد، {f.Int("Students")} طالب، التزام {Comp(f)}"));
        var low = facs.Where(f => ((ComplianceService.Sum)f["Compliance"]!).Rate < 80).Select(f => $"انخفاض نسبة الالتزام في {f.Str("Name")} ({Comp(f)})").ToList();
        var id = await Db.TxAsync(async tx =>
        {
            var rid = await tx.InsertAsync(@"INSERT dbo.Reports(ReportType,Period,Title,AuthorId,AuthorRole,Status,Stage,StudentsCount,StudentsMet,IndividualSessions,GroupSessions,AtRiskStudents,ReferredCases,
                    Activities,Problems,Recommendations,SubmittedAt,ApprovedAt)
                VALUES ('KPI',@p,@title,@me,@role,'Approved',4,@sc,@met,@ind,@grp,@risk,@refd,@act,@prob,@recs,SYSUTCDATETIME(),SYSUTCDATETIME())",
                new
                {
                    p = c.Period, title = $"تقرير مؤشرات أداء الإرشاد الأكاديمي بالجامعة – {c.Period}", me = Me.Id, role = Me.Role,
                    sc = facs.Sum(f => f.Int("Students")), met = sums.Int("Met"), ind = sums.Int("Ind"), grp = sums.Int("Grp"),
                    risk = facs.Sum(f => f.Int("AtRisk")), refd = sums.Int("Refd"), act = activities,
                    prob = low.Count > 0 ? string.Join("\n", low) : "لا توجد مشكلات جوهرية.",
                    recs = "متابعة الكليات الأقل التزامًا، واستكمال توزيع الطلاب غير الموزعين."
                });
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@rid,@me,N'إعداد التقرير آليًا'),(@rid,@me,N'رفع إلى نائب رئيس الجامعة لشئون التعليم والطلاب')", new { rid, me = Me.Id });
            await Audit.LogAsync("إرسال تقرير", $"رفع تقرير مؤشرات الجامعة للإدارة العليا ({c.Period})", "Report", rid, tx);
            return rid;
        });
        return Ok(new { id });
    }
}

/// <summary>لوحة المعلومات حسب الدور (FR-033..036)</summary>
public sealed class DashboardController : ApiBase
{
    [HttpGet, Perm("dashboard", 1)]
    public async Task<IActionResult> Get()
    {
        var p = new P();
        var scope = Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id");
        var comp = await Compliance.ComputeAsync(scope, p);
        var sp = new P();
        var students = await Db.RowAsync($@"SELECT COUNT(*) AS Total, SUM(CASE WHEN s.AdvisorId IS NULL THEN 1 ELSE 0 END) AS Unassigned, SUM(CASE WHEN s.Gpa < 2 THEN 1 ELSE 0 END) AS AtRisk
            FROM dbo.Students s WHERE s.IsActive=1 AND {Me.Scope(sp, "s.FacultyId", "s.DepartmentId", "s.AdvisorId")}", sp);
        var rp = new P { ["me"] = Me.Id };
        var reviewable = Workflow.ReviewableSql(Me, rp);
        var pendingReports = await Db.RowsAsync($@"SELECT TOP 8 r.Id, r.Title, r.SubmittedAt, a.FullName AS AuthorName FROM dbo.Reports r JOIN dbo.Users a ON a.Id=r.AuthorId
            WHERE {reviewable} ORDER BY r.SubmittedAt", rp);
        var pendingReportsCount = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Reports r WHERE {reviewable}", rp);
        var planSql = Me.Role switch
        {
            RoleCodes.HOD => "pl.Status='PendingHead' AND pl.DepartmentId=@dept",
            RoleCodes.FAU or RoleCodes.FAM => "pl.Status='PendingUnit' AND pl.FacultyId=@fac",
            _ => "1=0"
        };
        var pendingPlans = await Db.RowsAsync($@"SELECT pl.Id, pl.Kind, pl.CreatedAt, d.Name AS DepartmentName, (SELECT COUNT(*) FROM dbo.DistributionPlanItems i WHERE i.PlanId=pl.Id) AS ItemsCount
            FROM dbo.DistributionPlans pl JOIN dbo.Departments d ON d.Id=pl.DepartmentId WHERE {planSql}", new { dept = Me.DepartmentId ?? -1, fac = Me.FacultyId ?? -1 });
        var meetings = await Db.RowsAsync(@"SELECT TOP 4 m.Id, m.Title, m.StartsAt, m.Location FROM dbo.Meetings m
            WHERE m.Status='Scheduled' AND m.StartsAt >= DATEADD(HOUR,-3,SYSUTCDATETIME()) AND (m.OrganizerId=@me OR EXISTS (SELECT 1 FROM dbo.MeetingInvitees i WHERE i.MeetingId=m.Id AND i.UserId=@me))
            ORDER BY m.StartsAt", new { me = Me.Id });
        var tasks = await Db.RowsAsync(@"SELECT t.Id, t.Text, t.DueDate, m.Title AS MeetingTitle FROM dbo.MeetingTasks t JOIN dbo.Meetings m ON m.Id=t.MeetingId
            WHERE t.AssigneeId=@me AND t.IsDone=0 ORDER BY t.DueDate", new { me = Me.Id });

        object? extra = null;
        switch (Me.ScopeKind)
        {
            case "adv":
            {
                var mine = await Db.RowsAsync("SELECT StudyLevel, COUNT(*) AS N FROM dbo.Students WHERE AdvisorId=@me AND IsActive=1 GROUP BY StudyLevel ORDER BY StudyLevel", new { me = Me.Id });
                var atRisk = await Db.RowsAsync("SELECT TOP 6 Id, StudentCode, FullName, StudyLevel, Gpa FROM dbo.Students WHERE AdvisorId=@me AND IsActive=1 AND Gpa < 2 ORDER BY Gpa", new { me = Me.Id });
                var ses = await Db.RowAsync("SELECT COUNT(*) AS Total, SUM(CASE WHEN CONVERT(CHAR(7), SessionDate, 120)=@cur THEN 1 ELSE 0 END) AS ThisMonth FROM dbo.AdvisingSessions WHERE AdvisorId=@me",
                    new { me = Me.Id, cur = Clock.CurrentPeriod });
                var myReport = await Db.RowAsync("SELECT TOP 1 Id, Title, Status, Stage, ReturnNote, SubmittedAt FROM dbo.Reports WHERE AuthorId=@me AND AuthorRole='ADV' AND ReportType='Monthly' AND Period=@p ORDER BY Id DESC",
                    new { me = Me.Id, p = Clock.PreviousPeriod });
                var profile = await Db.RowAsync("SELECT MaxLoad, OfficeHours FROM dbo.AdvisorProfiles WHERE UserId=@me", new { me = Me.Id });
                var reportsCount = await Db.RowAsync("SELECT COUNT(*) AS Total, SUM(CASE WHEN Status='Approved' THEN 1 ELSE 0 END) AS Approved FROM dbo.Reports WHERE AuthorId=@me", new { me = Me.Id });
                extra = new { byLevel = mine, atRisk, sessions = ses, myReport, profile, reportsCount };
                break;
            }
            case "dept":
            {
                var advisors = comp.Rows.Select(r => new { id = r.Int("Id"), name = r.Str("FullName"), load = r.Int("StudentsCount"), maxLoad = r.Int("MaxLoad"), submitted = r.Bool("Submitted") });
                var statuses = await Db.RowsAsync("SELECT Status, COUNT(*) AS N FROM dbo.Reports WHERE DepartmentId=@d AND AuthorRole='ADV' AND Period=@p GROUP BY Status", new { d = Me.DepartmentId ?? -1, p = comp.Period });
                extra = new { advisors, reportStatuses = statuses };
                break;
            }
            case "fac":
            {
                var depts = await Db.RowsAsync(@"SELECT d.Id, d.Name, (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1) AS Students,
                        (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1 AND s.AdvisorId IS NULL) AS Unassigned
                    FROM dbo.Departments d WHERE d.FacultyId=@f AND d.IsActive=1 ORDER BY d.Name", new { f = Me.FacultyId ?? -1 });
                foreach (var d in depts)
                {
                    var rows = comp.Rows.Where(r => r.IntN("DepartmentId") == d.Int("Id")).ToList();
                    d["Advisors"] = rows.Count; d["Compliance"] = ComplianceService.Summary(rows);
                }
                var plan = await Db.RowAsync("SELECT TOP 1 TotalTasks, DoneTasks FROM dbo.FacultyPlans WHERE FacultyId=@f ORDER BY Id DESC", new { f = Me.FacultyId ?? -1 });
                extra = new { departments = depts, plan };
                break;
            }
            case "uni":
            {
                if (Me.Role == RoleCodes.ADM)
                {
                    var users = await Db.RowAsync(@"SELECT COUNT(*) AS Total, SUM(CASE WHEN IsActive=1 THEN 1 ELSE 0 END) AS Active FROM dbo.Users");
                    var byRole = await Db.RowsAsync("SELECT r.Code, r.NameAr, COUNT(ur.UserId) AS N FROM dbo.Roles r LEFT JOIN dbo.UserRoles ur ON ur.RoleId=r.Id GROUP BY r.Code, r.NameAr, r.SortOrder ORDER BY r.SortOrder");
                    var today = Clock.LocalNow.Date;
                    var todayUtc = DateTime.UtcNow.Date;
                    var activity = await Db.RowAsync(@"SELECT SUM(CASE WHEN Action=N'تسجيل دخول' THEN 1 ELSE 0 END) AS LoginsToday, COUNT(*) AS EventsToday FROM dbo.AuditLogs WHERE CreatedAt >= @d", new { d = todayUtc });
                    var recent = await Db.RowsAsync("SELECT TOP 8 Action, Details, UserName, CreatedAt FROM dbo.AuditLogs ORDER BY Id DESC");
                    extra = new { users, byRole, activity, recentAudit = recent, faculties = await FacultyCount() };
                }
                else
                {
                    extra = new { faculties = await CentralController.FacultyStatsAsync(Db, Compliance) };
                }
                break;
            }
        }

        return Ok(new
        {
            role = Me.Role, scope = Me.ScopeKind, period = comp.Period, deadline = comp.DeadlineUtc,
            advisorsCount = comp.Total, students,
            compliance = new { total = comp.Total, submitted = comp.Submitted, onTime = comp.OnTime, late = comp.Late.Count, rate = comp.Rate, pastDeadline = comp.PastDeadline },
            lateAdvisors = comp.Late.Take(10), pendingReports, pendingReportsCount, pendingPlans, meetings, tasks, extra
        });
    }

    private async Task<object?> FacultyCount() => await Db.RowAsync("SELECT (SELECT COUNT(*) FROM dbo.Faculties WHERE IsActive=1) AS Faculties, (SELECT COUNT(*) FROM dbo.Departments WHERE IsActive=1) AS Departments, (SELECT COUNT(*) FROM dbo.Students WHERE IsActive=1) AS Students");
}

/// <summary>التقارير الإحصائية الرئيسية (القسم 9 في SRS)</summary>
[Route("api/stats"), Perm("stats", 1)]
public sealed class StatsController : ApiBase
{
    private sealed record Col(string Key, string Label, bool Numeric = false);

    [HttpGet("{key}")]
    public async Task<IActionResult> Get(string key, int? facultyId)
    {
        var p = new P();
        List<Col> cols; List<Row> rows; string title;
        switch (key)
        {
            case "distribution":
                title = "تقرير توزيع الطلاب على المرشدين";
                cols = new() { new("FullName", "المرشد"), new("DepartmentName", "القسم"), new("FacultyName", "الكلية"), new("L1", "المستوى 1", true), new("L2", "المستوى 2", true), new("L3", "المستوى 3", true), new("L4", "المستوى 4", true), new("L5", "المستوى 5+", true), new("Total", "الإجمالي", true) };
                rows = await Db.RowsAsync($@"SELECT u.FullName, d.Name AS DepartmentName, f.Name AS FacultyName,
                        SUM(CASE WHEN s.StudyLevel=1 THEN 1 ELSE 0 END) AS L1, SUM(CASE WHEN s.StudyLevel=2 THEN 1 ELSE 0 END) AS L2,
                        SUM(CASE WHEN s.StudyLevel=3 THEN 1 ELSE 0 END) AS L3, SUM(CASE WHEN s.StudyLevel=4 THEN 1 ELSE 0 END) AS L4,
                        SUM(CASE WHEN s.StudyLevel>=5 THEN 1 ELSE 0 END) AS L5, COUNT(s.Id) AS Total
                    FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id AND ap.Status='Active' JOIN dbo.Departments d ON d.Id=u.DepartmentId JOIN dbo.Faculties f ON f.Id=u.FacultyId
                    LEFT JOIN dbo.Students s ON s.AdvisorId=u.Id AND s.IsActive=1
                    WHERE {Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id")} GROUP BY u.FullName, d.Name, f.Name ORDER BY f.Name, d.Name, u.FullName", p);
                break;
            case "load":
                title = "تقرير العبء الإرشادي لكل مرشد";
                cols = new() { new("FullName", "المرشد"), new("DepartmentName", "القسم"), new("AcademicRank", "الدرجة العلمية"), new("MaxLoad", "الحد الأقصى", true), new("Current", "الحالي", true), new("LoadPct", "نسبة العبء %", true), new("LoadState", "الحالة") };
                rows = await Db.RowsAsync($@"SELECT u.FullName, d.Name AS DepartmentName, ap.AcademicRank, ap.MaxLoad, x.N AS [Current], CASE WHEN ap.MaxLoad=0 THEN 0 ELSE x.N*100/ap.MaxLoad END AS LoadPct,
                        CASE WHEN x.N > ap.MaxLoad THEN N'تجاوز العبء' WHEN x.N*100 >= ap.MaxLoad*80 THEN N'مرتفع' ELSE N'مناسب' END AS LoadState
                    FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id AND ap.Status='Active' JOIN dbo.Departments d ON d.Id=u.DepartmentId
                    CROSS APPLY (SELECT COUNT(*) AS N FROM dbo.Students s WHERE s.AdvisorId=u.Id AND s.IsActive=1) x
                    WHERE {Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id")} ORDER BY LoadPct DESC", p);
                break;
            case "submissions":
            {
                title = "تقرير التقارير المرسلة والمتأخرة";
                cols = new() { new("DepartmentName", "القسم"), new("FacultyName", "الكلية"), new("Total", "المرشدون", true), new("Submitted", "أرسلوا", true), new("OnTime", "في الموعد", true), new("Late", "متأخر", true), new("Rate", "نسبة الالتزام %", true) };
                var c = await Compliance.ComputeAsync(Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id"), p);
                rows = c.Rows.GroupBy(r => (r.Str("DepartmentName"), r.Str("FacultyName"))).Select(g =>
                {
                    var row = new Row(8) { ["DepartmentName"] = g.Key.Item1, ["FacultyName"] = g.Key.Item2 };
                    var s = ComplianceService.Summary(g);
                    row["Total"] = s.Total; row["Submitted"] = s.Submitted; row["OnTime"] = s.OnTime; row["Late"] = s.Late; row["Rate"] = s.Rate;
                    return row;
                }).ToList();
                title += $" – {c.Period}";
                break;
            }
            case "units":
            {
                title = "تقرير أداء وحدات الإرشاد";
                cols = new() { new("Name", "الكلية"), new("Rate", "نسبة الالتزام %", true), new("PendingAtUnit", "بانتظار اعتماد الوحدة", true), new("MeetingsHeld", "اجتماعات منعقدة", true), new("Decisions", "قرارات", true), new("Committees", "لجان", true), new("PlanProgress", "إنجاز الخطة %", true) };
                var facs = await CentralController.FacultyStatsAsync(Db, Compliance);
                if (!RoleCodes.IsUni(Me.Role)) facs = facs.Where(f => f.Int("Id") == Me.FacultyId).ToList();
                foreach (var f in facs) f["Rate"] = ((ComplianceService.Sum)f["Compliance"]!).Rate;
                rows = facs;
                break;
            }
            case "activity":
                title = "تقرير نشاط المستخدمين";
                cols = new() { new("UserName", "المستخدم"), new("Logins", "عمليات الدخول", true), new("Actions", "إجمالي العمليات", true), new("LastActivity", "آخر نشاط") };
                rows = await Db.RowsAsync($@"SELECT TOP 300 a.UserName, SUM(CASE WHEN a.Action=N'تسجيل دخول' THEN 1 ELSE 0 END) AS Logins, COUNT(*) AS Actions, MAX(a.CreatedAt) AS LastActivity
                    FROM dbo.AuditLogs a JOIN dbo.Users u ON u.Id=a.UserId WHERE {Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id")} AND a.CreatedAt >= DATEADD(DAY,-90,SYSUTCDATETIME())
                    GROUP BY a.UserId, a.UserName ORDER BY COUNT(*) DESC", p);
                break;
            case "faculty":
            {
                var fac = RoleCodes.IsUni(Me.Role) ? (facultyId ?? await Db.ScalarAsync<int>("SELECT TOP 1 Id FROM dbo.Faculties ORDER BY Id")) : (Me.FacultyId ?? -1);
                var fname = await Db.ScalarAsync<string>("SELECT Name FROM dbo.Faculties WHERE Id=@fac", new { fac });
                title = $"تقرير إحصائي على مستوى الكلية – {fname}";
                cols = new() { new("Name", "القسم"), new("Advisors", "المرشدون", true), new("Students", "الطلاب", true), new("Unassigned", "غير موزع", true), new("AvgLoad", "متوسط العبء", true), new("AtRisk", "متعثرون", true), new("Sessions", "جلسات مسجلة", true), new("Rate", "نسبة الالتزام %", true) };
                rows = await Db.RowsAsync(@"SELECT d.Id, d.Name,
                        (SELECT COUNT(*) FROM dbo.AdvisorProfiles ap JOIN dbo.Users u ON u.Id=ap.UserId WHERE u.DepartmentId=d.Id AND ap.Status='Active') AS Advisors,
                        (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1) AS Students,
                        (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1 AND s.AdvisorId IS NULL) AS Unassigned,
                        (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1 AND s.Gpa<2) AS AtRisk,
                        (SELECT COUNT(*) FROM dbo.AdvisingSessions x JOIN dbo.Users u ON u.Id=x.AdvisorId WHERE u.DepartmentId=d.Id) AS Sessions
                    FROM dbo.Departments d WHERE d.FacultyId=@fac AND d.IsActive=1 ORDER BY d.Name", new { fac });
                var cp = new P { ["fac"] = fac };
                var c = await Compliance.ComputeAsync("u.FacultyId=@fac", cp);
                foreach (var r in rows)
                {
                    var adv = r.Int("Advisors");
                    r["AvgLoad"] = adv == 0 ? 0 : (int)Math.Round((r.Int("Students") - r.Int("Unassigned")) / (double)adv);
                    r["Rate"] = ComplianceService.Summary(c.Rows.Where(x => x.IntN("DepartmentId") == r.Int("Id"))).Rate;
                }
                break;
            }
            case "university":
            {
                if (!RoleCodes.IsUni(Me.Role)) throw AppException.Forbidden("هذا التقرير متاح للوحدة المركزية");
                title = "تقرير إحصائي على مستوى الجامعة";
                cols = new() { new("Name", "الكلية"), new("Departments", "الأقسام", true), new("Advisors", "المرشدون", true), new("Students", "الطلاب", true), new("Unassigned", "غير موزع", true), new("AvgLoad", "متوسط العبء", true), new("AtRisk", "متعثرون", true), new("Rate", "نسبة الالتزام %", true) };
                rows = await CentralController.FacultyStatsAsync(Db, Compliance);
                foreach (var f in rows) f["Rate"] = ((ComplianceService.Sum)f["Compliance"]!).Rate;
                break;
            }
            default: throw AppException.NotFound("التقرير غير موجود");
        }
        await Audit.LogAsync("إصدار تقرير إحصائي", title, "Stats", key);
        var data = rows.Select(r => cols.ToDictionary(c => JsonNamingPolicyCamel(c.Key), c => r.TryGetValue(c.Key, out var v) ? v : null)).ToList();
        return Ok(new { key, title, generatedAt = DateTime.UtcNow, columns = cols.Select(c => new { key = JsonNamingPolicyCamel(c.Key), label = c.Label, numeric = c.Numeric }), rows = data });
    }

    private static string JsonNamingPolicyCamel(string s) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(s);
}

public sealed record IntegrationStudent(string? StudentCode, string? FullName, string? Gender, string? FacultyCode, string? DepartmentCode, int? Level, decimal? Gpa, string? ExternalRef);

/// <summary>واجهة تكامل مع نظام ابن الهيثم (تمهيد للمرحلة الثالثة) – مفتاح API في الترويسة X-Api-Key</summary>
[AllowAnonymous, Route("api/integration")]
public sealed class IntegrationController : ApiBase
{
    private void CheckKey()
    {
        var key = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Integration:ApiKey"];
        if (string.IsNullOrWhiteSpace(key)) throw AppException.NotFound("واجهة التكامل غير مفعلة");
        var given = Request.Headers["X-Api-Key"].ToString();
        if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(key)))
            throw new AppException(401, "مفتاح التكامل غير صحيح");
    }

    [HttpGet("ping")]
    public IActionResult Ping() { CheckKey(); return Ok(new { ok = true, time = DateTime.UtcNow }); }

    /// <summary>إضافة/تحديث بيانات الطلاب بالرقم الجامعي دون المساس بإسنادهم للمرشدين</summary>
    [HttpPost("students")]
    public async Task<IActionResult> UpsertStudents(List<IntegrationStudent> items)
    {
        CheckKey();
        if (items.Count > 10000) throw AppException.BadRequest("الحد الأقصى 10000 سجل في الطلب");
        int inserted = 0, updated = 0; var errors = new List<string>();
        await Db.TxAsync(async tx =>
        {
            foreach (var s in items)
            {
                var dept = await tx.RowAsync("SELECT d.Id, d.FacultyId FROM dbo.Departments d JOIN dbo.Faculties f ON f.Id=d.FacultyId WHERE f.Code=@fc AND d.Code=@dc", new { fc = s.FacultyCode, dc = s.DepartmentCode });
                if (dept == null || string.IsNullOrWhiteSpace(s.StudentCode) || string.IsNullOrWhiteSpace(s.FullName)) { errors.Add($"{s.StudentCode}: بيانات ناقصة أو قسم غير معروف"); continue; }
                var n = await tx.ExecAsync(@"UPDATE dbo.Students SET FullName=@name, Gender=@g, FacultyId=@fac, DepartmentId=@dept, StudyLevel=@lvl, Gpa=@gpa, ExternalRef=@ext, UpdatedAt=SYSUTCDATETIME()
                    WHERE StudentCode=@code", new { code = s.StudentCode, name = s.FullName, g = s.Gender is "M" or "F" ? s.Gender : null, fac = dept.Int("FacultyId"), dept = dept.Int("Id"), lvl = (byte)Math.Clamp(s.Level ?? 1, 1, 7), gpa = s.Gpa, ext = s.ExternalRef });
                if (n > 0) { updated++; continue; }
                await tx.ExecAsync(@"INSERT dbo.Students(StudentCode,FullName,Gender,FacultyId,DepartmentId,StudyLevel,Gpa,ExternalRef) VALUES (@code,@name,@g,@fac,@dept,@lvl,@gpa,@ext)",
                    new { code = s.StudentCode, name = s.FullName, g = s.Gender is "M" or "F" ? s.Gender : null, fac = dept.Int("FacultyId"), dept = dept.Int("Id"), lvl = (byte)Math.Clamp(s.Level ?? 1, 1, 7), gpa = s.Gpa, ext = s.ExternalRef });
                inserted++;
            }
            await Audit.LogAsync("تكامل", $"مزامنة طلاب: إضافة {inserted}، تحديث {updated}، أخطاء {errors.Count}", "Integration", tx: tx, userName: "Integration API");
        });
        return Ok(new { inserted, updated, errors });
    }
}
