using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Microsoft.AspNetCore.Mvc;

namespace Aams.Api.Controllers;

public sealed record AdvisorBody(string? AcademicRank, string? Specialization, int? ProgramId, int? MaxLoad, string? OfficeHours, string? OfficeLocation, DateTime? AssignmentStart, DateTime? AssignmentEnd);
public sealed record AssignAdvisorBody(int UserId, string? AcademicRank, int? MaxLoad, string? OfficeHours);

/// <summary>إدارة المرشدين الأكاديميين (FR-009..013)</summary>
[Perm("advisors", 1)]
public sealed class AdvisorsController : ApiBase
{
    private const string Base = @"FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id
        LEFT JOIN dbo.Faculties f ON f.Id=u.FacultyId LEFT JOIN dbo.Departments d ON d.Id=u.DepartmentId LEFT JOIN dbo.Programs pr ON pr.Id=ap.ProgramId";

    [HttpGet]
    public async Task<IActionResult> List(string? search, int? facultyId, int? departmentId, string? status, int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize);
        var p = new P { ["off"] = pg.Offset, ["size"] = pg.PageSize, ["period"] = Clock.PreviousPeriod };
        var where = new List<string> { Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id") };
        if (!string.IsNullOrWhiteSpace(search)) { where.Add("u.FullName LIKE @s"); p["s"] = Text.Like(search); }
        if (facultyId != null) { where.Add("u.FacultyId=@fac"); p["fac"] = facultyId; }
        if (departmentId != null) { where.Add("u.DepartmentId=@dept"); p["dept"] = departmentId; }
        if (status is "Active" or "Ended") { where.Add("ap.Status=@st"); p["st"] = status; }
        var w = string.Join(" AND ", where);
        var total = await Db.ScalarAsync<int>($"SELECT COUNT(*) {Base} WHERE {w}", p);
        var items = await Db.RowsAsync($@"SELECT u.Id, u.FullName, u.Email, u.FacultyId, u.DepartmentId, f.Name AS FacultyName, d.Name AS DepartmentName,
                ap.AcademicRank, ap.Specialization, ap.MaxLoad, ap.OfficeHours, ap.OfficeLocation, ap.Status, pr.Name AS ProgramName,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.AdvisorId=u.Id AND s.IsActive=1) AS StudentsCount,
                CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code='DCO') THEN 1 ELSE 0 END AS BIT) AS IsCoordinator,
                rp.Status AS LastReportStatus, rp.Stage AS LastReportStage, rp.Id AS LastReportId
            {Base}
            OUTER APPLY (SELECT TOP 1 r.Id, r.Status, r.Stage FROM dbo.Reports r WHERE r.AuthorId=u.Id AND r.AuthorRole='ADV' AND r.ReportType='Monthly' AND r.Period=@period AND r.Status<>'Draft') rp
            WHERE {w} ORDER BY f.Name, d.Name, u.FullName OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        var sp = new P();
        var summary = await Db.RowAsync($@"SELECT COUNT(*) AS Total, SUM(CASE WHEN ap.Status='Active' THEN 1 ELSE 0 END) AS Active,
                SUM(CASE WHEN ap.Status='Active' AND (SELECT COUNT(*) FROM dbo.Students s WHERE s.AdvisorId=u.Id AND s.IsActive=1) > ap.MaxLoad THEN 1 ELSE 0 END) AS OverLoad,
                (SELECT COUNT(*) FROM dbo.Students s JOIN dbo.Users a ON a.Id=s.AdvisorId WHERE s.IsActive=1 AND {Me.Scope(sp, "a.FacultyId", "a.DepartmentId", "a.Id")}) AS AssignedStudents
            {Base} WHERE {Me.Scope(sp, "u.FacultyId", "u.DepartmentId", "u.Id")}", sp);
        return Ok(new { items, total, page = pg.Page, pageSize = pg.PageSize, summary, period = Clock.PreviousPeriod });
    }

    private async Task<Row> LoadVisibleAsync(int id)
    {
        var a = await Db.RowAsync($@"SELECT u.Id, u.FullName, u.Email, u.Phone, u.FacultyId, u.DepartmentId, f.Name AS FacultyName, d.Name AS DepartmentName,
                ap.AcademicRank, ap.Specialization, ap.ProgramId, pr.Name AS ProgramName, ap.MaxLoad, ap.OfficeHours, ap.OfficeLocation,
                ap.AssignmentStart, ap.AssignmentEnd, ap.Status
            {Base} WHERE u.Id=@id", new { id }) ?? throw AppException.NotFound("المرشد غير موجود");
        if (!Me.InScope(a.IntN("FacultyId"), a.IntN("DepartmentId"), id)) throw AppException.Forbidden("هذا المرشد خارج نطاق صلاحياتك");
        return a;
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var a = await LoadVisibleAsync(id);
        var students = await Db.RowsAsync("SELECT Id, StudentCode, FullName, StudyLevel, Gpa FROM dbo.Students WHERE AdvisorId=@id AND IsActive=1 ORDER BY StudyLevel, FullName", new { id });
        var reports = await Db.RowsAsync("SELECT Id, Title, ReportType, Period, Status, Stage, SubmittedAt FROM dbo.Reports WHERE AuthorId=@id ORDER BY ISNULL(SubmittedAt, CreatedAt) DESC", new { id });
        var sessions = await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.AdvisingSessions WHERE AdvisorId=@id", new { id });
        var day = await Settings.DeadlineDayAsync();
        var monthly = reports.Where(r => r.Str("ReportType") == "Monthly" && r["SubmittedAt"] != null).ToList();
        var onTime = monthly.Count(r => r.Date("SubmittedAt") <= Clock.DeadlineUtc(r.Str("Period"), day));
        var programs = await Db.RowsAsync("SELECT Id, Name FROM dbo.Programs WHERE DepartmentId=@d AND IsActive=1", new { d = a.IntN("DepartmentId") ?? -1 });
        return Ok(new { advisor = a, students, reports, sessionsCount = sessions, monthlySubmitted = monthly.Count, monthlyOnTime = onTime, programs });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, AdvisorBody b)
    {
        var a = await LoadVisibleAsync(id);
        var self = Me.Role == RoleCodes.ADV;
        if (self && id != Me.Id) throw AppException.Forbidden();
        if (!self) await RequireLevelAsync("advisors", 2);
        if (self)
        {
            await Db.ExecAsync("UPDATE dbo.AdvisorProfiles SET OfficeHours=@oh, OfficeLocation=@ol, UpdatedAt=SYSUTCDATETIME() WHERE UserId=@id",
                new { id, oh = Text.Opt(b.OfficeHours, 200), ol = Text.Opt(b.OfficeLocation, 200) });
        }
        else
        {
            var max = b.MaxLoad ?? 30;
            if (max is < 1 or > 200) throw AppException.BadRequest("العبء الإرشادي يجب أن يكون بين 1 و200");
            await Db.ExecAsync(@"UPDATE dbo.AdvisorProfiles SET AcademicRank=@rank, Specialization=@spec, ProgramId=@prog, MaxLoad=@max, OfficeHours=@oh,
                    OfficeLocation=@ol, AssignmentStart=@s, AssignmentEnd=@e, UpdatedAt=SYSUTCDATETIME() WHERE UserId=@id",
                new { id, rank = Text.Req(b.AcademicRank, "الدرجة العلمية", 50), spec = Text.Opt(b.Specialization, 200), prog = b.ProgramId, max,
                      oh = Text.Opt(b.OfficeHours, 200), ol = Text.Opt(b.OfficeLocation, 200), s = b.AssignmentStart?.Date, e = b.AssignmentEnd?.Date });
        }
        await Audit.LogAsync("تعديل", $"تحديث ملف المرشد {a.Str("FullName")}", "Advisor", id);
        return Ok(new { ok = true });
    }

    /// <summary>إيقاف تكليف المرشد عند انتهاء التكليف (FR-013) – يصبح طلابه غير موزعين</summary>
    [HttpPost("{id:int}/end"), Perm("advisors", 2)]
    public async Task<IActionResult> End(int id)
    {
        var a = await LoadVisibleAsync(id);
        var released = await Db.TxAsync(async tx =>
        {
            await tx.ExecAsync("UPDATE dbo.AdvisorProfiles SET Status='Ended', AssignmentEnd=CAST(SYSUTCDATETIME() AS DATE), UpdatedAt=SYSUTCDATETIME() WHERE UserId=@id", new { id });
            var n = await tx.ExecAsync("UPDATE dbo.Students SET AdvisorId=NULL, UpdatedAt=SYSUTCDATETIME() WHERE AdvisorId=@id", new { id });
            var dcos = await tx.ColumnAsync<int>(@"SELECT u.Id FROM dbo.Users u JOIN dbo.UserRoles ur ON ur.UserId=u.Id JOIN dbo.Roles r ON r.Id=ur.RoleId
                WHERE r.Code='DCO' AND u.IsActive=1 AND u.DepartmentId=@d AND u.Id<>@id", new { d = a.IntN("DepartmentId") ?? -1, id });
            await Notify.SendAsync(dcos, $"انتهى تكليف {a.Str("FullName")}، ويوجد {n} طالب بحاجة لإعادة توزيع", "/distribution", tx);
            await Audit.LogAsync("إنهاء تكليف", $"إنهاء تكليف {a.Str("FullName")} ({n} طالب أصبحوا غير موزعين)", "Advisor", id, tx);
            return n;
        });
        return Ok(new { releasedStudents = released });
    }

    [HttpPost("{id:int}/reactivate"), Perm("advisors", 2)]
    public async Task<IActionResult> Reactivate(int id)
    {
        var a = await LoadVisibleAsync(id);
        await Db.ExecAsync("UPDATE dbo.AdvisorProfiles SET Status='Active', AssignmentEnd=NULL, UpdatedAt=SYSUTCDATETIME() WHERE UserId=@id", new { id });
        await Audit.LogAsync("تعديل", $"إعادة تكليف المرشد {a.Str("FullName")}", "Advisor", id);
        return Ok(new { ok = true });
    }

    [HttpGet("candidates"), Perm("advisors", 2)]
    public async Task<IActionResult> Candidates()
    {
        var p = new P();
        return Ok(await Db.RowsAsync($@"SELECT u.Id, u.FullName, d.Name AS DepartmentName FROM dbo.Users u JOIN dbo.Departments d ON d.Id=u.DepartmentId
            WHERE u.IsActive=1 AND {Me.Scope(p, "u.FacultyId", "u.DepartmentId")}
              AND NOT EXISTS (SELECT 1 FROM dbo.AdvisorProfiles ap WHERE ap.UserId=u.Id)
              AND NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code='STD')
            ORDER BY u.FullName", p));
    }

    /// <summary>تعيين مرشد أكاديمي من أعضاء هيئة التدريس</summary>
    [HttpPost("assign"), Perm("advisors", 2)]
    public async Task<IActionResult> Assign(AssignAdvisorBody b)
    {
        var u = await Db.RowAsync("SELECT Id, FullName, FacultyId, DepartmentId FROM dbo.Users WHERE Id=@id AND IsActive=1", new { id = b.UserId })
                ?? throw AppException.NotFound("المستخدم غير موجود");
        if (u["DepartmentId"] == null) throw AppException.BadRequest("يجب تحديد قسم المستخدم أولًا");
        if (!Me.InScope(u.IntN("FacultyId"), u.IntN("DepartmentId"))) throw AppException.Forbidden("المستخدم خارج نطاقك");
        await Db.TxAsync(async tx =>
        {
            await tx.ExecAsync(@"IF NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=@id AND r.Code='ADV')
                    INSERT dbo.UserRoles(UserId,RoleId) SELECT @id, Id FROM dbo.Roles WHERE Code='ADV';
                IF EXISTS (SELECT 1 FROM dbo.AdvisorProfiles WHERE UserId=@id)
                    UPDATE dbo.AdvisorProfiles SET Status='Active', AcademicRank=@rank, MaxLoad=@max, OfficeHours=@oh, AssignmentStart=CAST(SYSUTCDATETIME() AS DATE), AssignmentEnd=NULL WHERE UserId=@id
                ELSE
                    INSERT dbo.AdvisorProfiles(UserId,AcademicRank,Specialization,ProgramId,MaxLoad,OfficeHours,AssignmentStart,Status)
                    SELECT @id, @rank, d.Name, (SELECT TOP 1 Id FROM dbo.Programs WHERE DepartmentId=d.Id AND IsActive=1), @max, @oh, CAST(SYSUTCDATETIME() AS DATE), 'Active'
                    FROM dbo.Departments d WHERE d.Id=@dept;",
                new { id = b.UserId, rank = Text.Req(b.AcademicRank, "الدرجة العلمية", 50), max = Math.Clamp(b.MaxLoad ?? 30, 1, 200), oh = Text.Opt(b.OfficeHours, 200), dept = u.Int("DepartmentId") });
            await tx.ExecAsync("UPDATE dbo.Users SET SecurityStamp=SecurityStamp WHERE Id=@id", new { id = b.UserId });
            await Notify.SendAsync(new[] { b.UserId }, "تم تكليفك مرشدًا أكاديميًا على منظومة الإرشاد الأكاديمي", "/", tx);
            await Audit.LogAsync("تعيين مرشد", $"تكليف {u.Str("FullName")} مرشدًا أكاديميًا", "Advisor", b.UserId, tx);
        });
        Users.Invalidate(b.UserId);
        return Ok(new { ok = true });
    }
}

public sealed record StudentImportItem(string? StudentCode, string? FullName, string? Gender, int? Level, decimal? Gpa, int? ProgramId);
public sealed record StudentImportBody(int DepartmentId, List<StudentImportItem>? Students);

/// <summary>الطلاب (حساب وربط فقط في المرحلة الأولى)</summary>
[Perm("distribution", 1)]
public sealed class StudentsController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? search, int? facultyId, int? departmentId, int? level, bool? unassigned, int? advisorId, int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize);
        var p = new P { ["off"] = pg.Offset, ["size"] = pg.PageSize };
        var where = new List<string> { "s.IsActive=1", Me.Scope(p, "s.FacultyId", "s.DepartmentId", "s.AdvisorId") };
        if (!string.IsNullOrWhiteSpace(search)) { where.Add("(s.FullName LIKE @s OR s.StudentCode LIKE @s)"); p["s"] = Text.Like(search); }
        if (facultyId != null) { where.Add("s.FacultyId=@fac"); p["fac"] = facultyId; }
        if (departmentId != null) { where.Add("s.DepartmentId=@dept"); p["dept"] = departmentId; }
        if (level != null) { where.Add("s.StudyLevel=@lvl"); p["lvl"] = level; }
        if (unassigned == true) where.Add("s.AdvisorId IS NULL");
        if (advisorId != null) { where.Add("s.AdvisorId=@adv"); p["adv"] = advisorId; }
        var w = string.Join(" AND ", where);
        var total = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Students s WHERE {w}", p);
        var items = await Db.RowsAsync($@"SELECT s.Id, s.StudentCode, s.FullName, s.Gender, s.StudyLevel, s.Gpa, s.AccountStatus, s.FacultyId, s.DepartmentId, s.AdvisorId,
                f.Name AS FacultyName, d.Name AS DepartmentName, a.FullName AS AdvisorName,
                (SELECT COUNT(*) FROM dbo.AdvisingSessionStudents x WHERE x.StudentId=s.Id) AS SessionsCount
            FROM dbo.Students s JOIN dbo.Faculties f ON f.Id=s.FacultyId JOIN dbo.Departments d ON d.Id=s.DepartmentId LEFT JOIN dbo.Users a ON a.Id=s.AdvisorId
            WHERE {w} ORDER BY d.Name, s.StudyLevel, s.FullName OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        var sp = new P();
        var summary = await Db.RowAsync($@"SELECT COUNT(*) AS Total, SUM(CASE WHEN s.AdvisorId IS NULL THEN 1 ELSE 0 END) AS Unassigned,
                SUM(CASE WHEN s.Gpa < 2 THEN 1 ELSE 0 END) AS AtRisk
            FROM dbo.Students s WHERE s.IsActive=1 AND {Me.Scope(sp, "s.FacultyId", "s.DepartmentId", "s.AdvisorId")}", sp);
        return Ok(new { items, total, page = pg.Page, pageSize = pg.PageSize, summary });
    }

    /// <summary>استيراد/تحديث بيانات الطلاب لقسم (من ملف CSV في الواجهة) – تمهيدًا للتكامل مع ابن الهيثم</summary>
    [HttpPost("import"), Perm("distribution", 2), RolesOnly(RoleCodes.ADM, RoleCodes.UAU, RoleCodes.UAM, RoleCodes.FAU, RoleCodes.FAM, RoleCodes.DCO)]
    public async Task<IActionResult> Import(StudentImportBody b)
    {
        var dept = await Db.RowAsync("SELECT Id, FacultyId, LevelsCount FROM dbo.Departments WHERE Id=@id", new { id = b.DepartmentId }) ?? throw AppException.NotFound("القسم غير موجود");
        if (!Me.InScope(dept.Int("FacultyId"), dept.Int("Id"))) throw AppException.Forbidden("القسم خارج نطاقك");
        var list = b.Students ?? new();
        if (list.Count == 0) throw AppException.BadRequest("لا توجد بيانات للاستيراد");
        if (list.Count > 5000) throw AppException.BadRequest("الحد الأقصى 5000 طالب في المرة الواحدة");
        int inserted = 0, updated = 0; var errors = new List<string>();
        await Db.TxAsync(async tx =>
        {
            var line = 0;
            foreach (var s in list)
            {
                line++;
                var code = (s.StudentCode ?? "").Trim(); var name = (s.FullName ?? "").Trim();
                if (code.Length == 0 || name.Length == 0) { errors.Add($"سطر {line}: الرقم الجامعي والاسم مطلوبان"); continue; }
                var lvl = s.Level ?? 1;
                if (lvl < 1 || lvl > dept.Int("LevelsCount")) { errors.Add($"سطر {line}: المستوى {lvl} غير صحيح"); continue; }
                var gender = s.Gender?.Trim().ToUpperInvariant() is "F" or "أنثى" ? "F" : s.Gender?.Trim().ToUpperInvariant() is "M" or "ذكر" ? "M" : null;
                var existing = await tx.RowAsync("SELECT Id, DepartmentId FROM dbo.Students WHERE StudentCode=@code", new { code });
                if (existing != null)
                {
                    if (existing.Int("DepartmentId") != b.DepartmentId) { errors.Add($"سطر {line}: الطالب {code} مسجل في قسم آخر"); continue; }
                    await tx.ExecAsync("UPDATE dbo.Students SET FullName=@name, Gender=@gender, StudyLevel=@lvl, Gpa=@gpa, ProgramId=ISNULL(@prog,ProgramId), UpdatedAt=SYSUTCDATETIME() WHERE Id=@id",
                        new { id = existing.Int("Id"), name, gender, lvl = (byte)lvl, gpa = s.Gpa, prog = s.ProgramId });
                    updated++;
                }
                else
                {
                    await tx.ExecAsync("INSERT dbo.Students(StudentCode,FullName,Gender,FacultyId,DepartmentId,ProgramId,StudyLevel,Gpa) VALUES (@code,@name,@gender,@fac,@dept,@prog,@lvl,@gpa)",
                        new { code, name, gender, fac = dept.Int("FacultyId"), dept = b.DepartmentId, prog = s.ProgramId, lvl = (byte)lvl, gpa = s.Gpa });
                    inserted++;
                }
            }
            await Audit.LogAsync("استيراد طلاب", $"قسم {b.DepartmentId}: إضافة {inserted}، تحديث {updated}، أخطاء {errors.Count}", "Department", b.DepartmentId, tx);
        });
        return Ok(new { inserted, updated, errors });
    }
}

public sealed record PlanItemsBody(List<PlanItemDto>? Items);
public sealed record PlanItemDto(int StudentId, int? ToAdvisorId);
public sealed record TransferBody(int StudentId, int ToAdvisorId, string? Reason);

/// <summary>توزيع الطلاب على المرشدين واعتماده (FR-014..018)</summary>
[Route("api/plans"), Perm("distribution", 1)]
public sealed class DistributionController : ApiBase
{
    private bool CanAct(Row p) => p.Str("Status") switch
    {
        "PendingHead" => Me.Role == RoleCodes.HOD && Me.DepartmentId == p.Int("DepartmentId"),
        "PendingUnit" => RoleCodes.IsFacultyUnit(Me.Role) && Me.FacultyId == p.Int("FacultyId"),
        _ => false
    };
    private bool CanEdit(Row p) => p.Str("Status") is "Draft" or "Returned"
        && (Me.Role == RoleCodes.DCO && Me.DepartmentId == p.Int("DepartmentId") || Me.Role == RoleCodes.ADM);

    [HttpGet]
    public async Task<IActionResult> List(string? status)
    {
        if (Me.Role == RoleCodes.ADV) return Ok(new { items = Array.Empty<object>() });
        var p = new P();
        var w = Me.Scope(p, "pl.FacultyId", "pl.DepartmentId");
        if (!string.IsNullOrWhiteSpace(status)) { w += " AND pl.Status=@st"; p["st"] = status; }
        var rows = await Db.RowsAsync($@"SELECT TOP 300 pl.Id, pl.Kind, pl.Status, pl.FacultyId, pl.DepartmentId, pl.Note, pl.CreatedAt, pl.ApprovedAt,
                d.Name AS DepartmentName, f.Name AS FacultyName, t.Name AS TermName, c.FullName AS CreatedByName,
                (SELECT COUNT(*) FROM dbo.DistributionPlanItems i WHERE i.PlanId=pl.Id) AS ItemsCount
            FROM dbo.DistributionPlans pl JOIN dbo.Departments d ON d.Id=pl.DepartmentId JOIN dbo.Faculties f ON f.Id=pl.FacultyId
            LEFT JOIN dbo.AcademicTerms t ON t.Id=pl.TermId JOIN dbo.Users c ON c.Id=pl.CreatedBy
            WHERE {w} ORDER BY pl.CreatedAt DESC", p);
        foreach (var r in rows) { r["CanAct"] = CanAct(r); r["CanEdit"] = CanEdit(r); }
        return Ok(new { items = rows });
    }

    private async Task<Row> LoadAsync(int id, DbTx? tx = null)
    {
        const string sql = "SELECT pl.*, d.Name AS DepartmentName, d.HeadUserId FROM dbo.DistributionPlans pl JOIN dbo.Departments d ON d.Id=pl.DepartmentId WHERE pl.Id=@id";
        var p = tx != null ? await tx.RowAsync(sql, new { id }) : await Db.RowAsync(sql, new { id });
        if (p == null) throw AppException.NotFound("الخطة غير موجودة");
        if (!Me.InScope(p.Int("FacultyId"), p.Int("DepartmentId")) || Me.Role == RoleCodes.ADV) throw AppException.Forbidden();
        return p;
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var plan = await LoadAsync(id);
        var items = await Db.RowsAsync(@"SELECT i.StudentId, i.FromAdvisorId, i.ToAdvisorId, s.StudentCode, s.FullName, s.StudyLevel, fa.FullName AS FromAdvisorName, ta.FullName AS ToAdvisorName
            FROM dbo.DistributionPlanItems i JOIN dbo.Students s ON s.Id=i.StudentId LEFT JOIN dbo.Users fa ON fa.Id=i.FromAdvisorId LEFT JOIN dbo.Users ta ON ta.Id=i.ToAdvisorId
            WHERE i.PlanId=@id ORDER BY s.StudyLevel, s.FullName", new { id });
        var advisors = await Db.RowsAsync(@"SELECT u.Id, u.FullName, ap.MaxLoad, (SELECT COUNT(*) FROM dbo.Students s WHERE s.AdvisorId=u.Id AND s.IsActive=1) AS CurrentLoad
            FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id WHERE u.DepartmentId=@d AND u.IsActive=1 AND ap.Status='Active' ORDER BY u.FullName", new { d = plan.Int("DepartmentId") });
        var history = await Db.RowsAsync("SELECT h.Action, h.Note, h.CreatedAt, u.FullName AS ActorName FROM dbo.PlanHistory h LEFT JOIN dbo.Users u ON u.Id=h.ActorId WHERE h.PlanId=@id ORDER BY h.Id", new { id });
        plan["CanAct"] = CanAct(plan); plan["CanEdit"] = CanEdit(plan);
        return Ok(new { plan, items, advisors, history });
    }

    /// <summary>إنشاء خطة توزيع لطلاب القسم غير الموزعين (منسق القسم)</summary>
    [HttpPost, Perm("distribution", 2), RolesOnly(RoleCodes.DCO)]
    public async Task<IActionResult> Create()
    {
        var dept = Me.DepartmentId ?? throw AppException.BadRequest("حسابك غير مرتبط بقسم");
        var open = await Db.ScalarAsync<int?>("SELECT TOP 1 Id FROM dbo.DistributionPlans WHERE DepartmentId=@dept AND Kind='Distribution' AND Status IN ('Draft','Returned','PendingHead','PendingUnit')", new { dept });
        if (open != null) return Ok(new { id = open, existing = true });
        var id = await Db.TxAsync(async tx =>
        {
            var n = await tx.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Students WHERE DepartmentId=@dept AND AdvisorId IS NULL AND IsActive=1", new { dept });
            if (n == 0) throw AppException.BadRequest("لا يوجد طلاب غير موزعين في القسم");
            var newId = await tx.InsertAsync(@"INSERT dbo.DistributionPlans(FacultyId,DepartmentId,TermId,Kind,Status,CreatedBy)
                SELECT FacultyId, Id, (SELECT TOP 1 Id FROM dbo.AcademicTerms WHERE IsCurrent=1), 'Distribution', 'Draft', @me FROM dbo.Departments WHERE Id=@dept",
                new { dept, me = Me.Id });
            await tx.ExecAsync("INSERT dbo.DistributionPlanItems(PlanId,StudentId) SELECT @newId, Id FROM dbo.Students WHERE DepartmentId=@dept AND AdvisorId IS NULL AND IsActive=1", new { newId, dept });
            await tx.ExecAsync("INSERT dbo.PlanHistory(PlanId,ActorId,Action) VALUES (@newId,@me,N'إنشاء خطة التوزيع')", new { newId, me = Me.Id });
            await Audit.LogAsync("إنشاء", $"خطة توزيع جديدة ({n} طالب)", "Plan", newId, tx);
            return newId;
        });
        return Ok(new { id, existing = false });
    }

    [HttpPut("{id:int}/items"), Perm("distribution", 2)]
    public async Task<IActionResult> SetItems(int id, PlanItemsBody b)
    {
        var plan = await LoadAsync(id);
        if (!CanEdit(plan)) throw AppException.Forbidden("لا يمكن تعديل الخطة في حالتها الحالية");
        await Db.TxAsync(async tx =>
        {
            foreach (var it in b.Items ?? new())
            {
                if (it.ToAdvisorId != null)
                {
                    var ok = await tx.ScalarAsync<int>(@"SELECT COUNT(*) FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id
                        WHERE u.Id=@a AND u.DepartmentId=@d AND ap.Status='Active' AND u.IsActive=1", new { a = it.ToAdvisorId, d = plan.Int("DepartmentId") });
                    if (ok == 0) throw AppException.BadRequest("المرشد المختار لا يتبع القسم أو تكليفه منتهٍ");
                }
                await tx.ExecAsync("UPDATE dbo.DistributionPlanItems SET ToAdvisorId=@a WHERE PlanId=@id AND StudentId=@s", new { id, s = it.StudentId, a = it.ToAdvisorId });
            }
        });
        return Ok(new { ok = true });
    }

    /// <summary>توزيع تلقائي متوازن حسب نسبة العبء لكل مرشد</summary>
    [HttpPost("{id:int}/auto"), Perm("distribution", 2)]
    public async Task<IActionResult> Auto(int id)
    {
        var plan = await LoadAsync(id);
        if (!CanEdit(plan)) throw AppException.Forbidden("لا يمكن تعديل الخطة في حالتها الحالية");
        await Db.TxAsync(async tx =>
        {
            var advs = await tx.RowsAsync(@"SELECT u.Id, ap.MaxLoad, (SELECT COUNT(*) FROM dbo.Students s WHERE s.AdvisorId=u.Id AND s.IsActive=1) AS Load
                FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id WHERE u.DepartmentId=@d AND u.IsActive=1 AND ap.Status='Active'", new { d = plan.Int("DepartmentId") });
            if (advs.Count == 0) throw AppException.BadRequest("لا يوجد مرشدون مكلفون في القسم");
            var load = advs.ToDictionary(a => a.Int("Id"), a => a.Int("Load"));
            var max = advs.ToDictionary(a => a.Int("Id"), a => Math.Max(1, a.Int("MaxLoad")));
            var items = await tx.RowsAsync("SELECT StudentId, ToAdvisorId FROM dbo.DistributionPlanItems WHERE PlanId=@id", new { id });
            foreach (var it in items.Where(i => i["ToAdvisorId"] != null)) if (load.ContainsKey(it.Int("ToAdvisorId"))) load[it.Int("ToAdvisorId")]++;
            foreach (var it in items.Where(i => i["ToAdvisorId"] == null))
            {
                var pick = load.Keys.OrderBy(k => load[k] >= max[k] ? 1 : 0).ThenBy(k => (double)load[k] / max[k]).ThenBy(k => k).First();
                load[pick]++;
                await tx.ExecAsync("UPDATE dbo.DistributionPlanItems SET ToAdvisorId=@a WHERE PlanId=@id AND StudentId=@s", new { id, a = pick, s = it.Int("StudentId") });
            }
        });
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/submit"), Perm("distribution", 2)]
    public async Task<IActionResult> Submit(int id, NoteBody b)
    {
        await Db.TxAsync(async tx =>
        {
            var plan = await LoadAsync(id, tx);
            if (!CanEdit(plan)) throw AppException.Forbidden("لا يمكن إرسال الخطة في حالتها الحالية");
            var missing = await tx.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.DistributionPlanItems WHERE PlanId=@id AND ToAdvisorId IS NULL", new { id });
            if (missing > 0) throw AppException.BadRequest($"يوجد {missing} طالب لم يُسند إلى مرشد. يجب إسناد كل طالب قبل الإرسال.");
            await tx.ExecAsync("UPDATE dbo.DistributionPlans SET Status='PendingHead', ReturnNote=NULL WHERE Id=@id", new { id });
            await tx.ExecAsync("INSERT dbo.PlanHistory(PlanId,ActorId,Action,Note) VALUES (@id,@me,N'إرسال لرئيس القسم',@note)", new { id, me = Me.Id, note = Text.Opt(b.Note, 1000) });
            var head = plan.IntN("HeadUserId");
            if (head != null) await Notify.SendAsync(new[] { head.Value }, $"خطة {(plan.Str("Kind") == "Transfer" ? "نقل" : "توزيع")} لقسم {plan.Str("DepartmentName")} بانتظار اعتمادك", "/distribution", tx);
            await Audit.LogAsync("إرسال للاعتماد", "إرسال خطة توزيع لرئيس القسم", "Plan", id, tx);
        });
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id, NoteBody b)
    {
        string result = "";
        await Db.TxAsync(async tx =>
        {
            var plan = await LoadAsync(id, tx);
            if (!CanAct(plan)) throw AppException.Forbidden("لا يمكنك اعتماد هذه الخطة");
            var kind = plan.Str("Kind") == "Transfer" ? "نقل" : "توزيع";
            if (plan.Str("Status") == "PendingHead")
            {
                await tx.ExecAsync("UPDATE dbo.DistributionPlans SET Status='PendingUnit' WHERE Id=@id", new { id });
                await tx.ExecAsync("INSERT dbo.PlanHistory(PlanId,ActorId,Action,Note) VALUES (@id,@me,N'اعتماد رئيس القسم',@note)", new { id, me = Me.Id, note = Text.Opt(b.Note, 1000) });
                var unit = await tx.ColumnAsync<int>(@"SELECT DISTINCT u.Id FROM dbo.Users u JOIN dbo.UserRoles ur ON ur.UserId=u.Id JOIN dbo.Roles r ON r.Id=ur.RoleId
                    WHERE u.IsActive=1 AND r.Code IN ('FAU','FAM') AND u.FacultyId=@f", new { f = plan.Int("FacultyId") });
                await Notify.SendAsync(unit, $"خطة {kind} لقسم {plan.Str("DepartmentName")} بانتظار اعتماد وحدة الإرشاد", "/distribution", tx);
                await Notify.SendAsync(new[] { plan.Int("CreatedBy") }, $"اعتمد رئيس القسم خطة ال{kind}", "/distribution", tx);
                await Audit.LogAsync("اعتماد توزيع", $"اعتماد رئيس القسم لخطة {kind}", "Plan", id, tx);
                result = "PendingUnit";
            }
            else
            {
                // تطبيق التوزيع: لكل طالب مرشد واحد فقط
                var moved = await tx.ExecAsync(@"UPDATE s SET AdvisorId=i.ToAdvisorId, UpdatedAt=SYSUTCDATETIME()
                    FROM dbo.Students s JOIN dbo.DistributionPlanItems i ON i.StudentId=s.Id WHERE i.PlanId=@id AND i.ToAdvisorId IS NOT NULL", new { id });
                await tx.ExecAsync("UPDATE dbo.DistributionPlans SET Status='Approved', ApprovedAt=SYSUTCDATETIME() WHERE Id=@id", new { id });
                await tx.ExecAsync(@"INSERT dbo.PlanHistory(PlanId,ActorId,Action,Note) VALUES (@id,@me,N'اعتماد وحدة الإرشاد بالكلية',@note),(@id,NULL,N'تطبيق التوزيع على الطلاب',NULL)",
                    new { id, me = Me.Id, note = Text.Opt(b.Note, 1000) });
                var affected = await tx.ColumnAsync<int>("SELECT ToAdvisorId FROM dbo.DistributionPlanItems WHERE PlanId=@id AND ToAdvisorId IS NOT NULL UNION SELECT FromAdvisorId FROM dbo.DistributionPlanItems WHERE PlanId=@id AND FromAdvisorId IS NOT NULL", new { id });
                affected.Add(plan.Int("CreatedBy"));
                await Notify.SendAsync(affected, $"تم اعتماد وتطبيق خطة ال{kind} لقسم {plan.Str("DepartmentName")}", "/distribution", tx);
                await Audit.LogAsync("اعتماد توزيع", $"اعتماد نهائي وتطبيق خطة {kind} ({moved} طالب)", "Plan", id, tx);
                result = "Approved";
            }
        });
        return Ok(new { status = result });
    }

    [HttpPost("{id:int}/return")]
    public async Task<IActionResult> Return(int id, NoteBody b)
    {
        var note = Text.Req(b.Note, "سبب الإعادة", 1000);
        await Db.TxAsync(async tx =>
        {
            var plan = await LoadAsync(id, tx);
            if (!CanAct(plan)) throw AppException.Forbidden("لا يمكنك إعادة هذه الخطة");
            await tx.ExecAsync("UPDATE dbo.DistributionPlans SET Status='Returned', ReturnNote=@note WHERE Id=@id", new { id, note });
            await tx.ExecAsync("INSERT dbo.PlanHistory(PlanId,ActorId,Action,Note) VALUES (@id,@me,N'إعادة للتعديل',@note)", new { id, me = Me.Id, note });
            await Notify.SendAsync(new[] { plan.Int("CreatedBy") }, $"أُعيدت خطة التوزيع للتعديل: {note}", "/distribution", tx);
            await Audit.LogAsync("إعادة توزيع", note, "Plan", id, tx);
        });
        return Ok(new { ok = true });
    }

    [HttpDelete("{id:int}"), Perm("distribution", 2)]
    public async Task<IActionResult> Delete(int id)
    {
        var plan = await LoadAsync(id);
        if (plan.Str("Status") != "Draft" || !CanEdit(plan)) throw AppException.BadRequest("لا يمكن حذف إلا المسودات");
        await Db.ExecAsync("DELETE FROM dbo.DistributionPlans WHERE Id=@id", new { id });
        await Audit.LogAsync("حذف", "حذف مسودة خطة توزيع", "Plan", id);
        return Ok(new { ok = true });
    }

    /// <summary>طلب نقل طالب إلى مرشد آخر (يمر بنفس مسار الاعتماد)</summary>
    [HttpPost("transfer"), Perm("distribution", 2), RolesOnly(RoleCodes.DCO)]
    public async Task<IActionResult> Transfer(TransferBody b)
    {
        var reason = Text.Req(b.Reason, "سبب النقل", 1000);
        var id = await Db.TxAsync(async tx =>
        {
            var s = await tx.RowAsync("SELECT Id, FullName, FacultyId, DepartmentId, AdvisorId FROM dbo.Students WHERE Id=@id AND IsActive=1", new { id = b.StudentId })
                    ?? throw AppException.NotFound("الطالب غير موجود");
            if (s.Int("DepartmentId") != Me.DepartmentId) throw AppException.Forbidden("الطالب ليس من قسمك");
            if (s.IntN("AdvisorId") == b.ToAdvisorId) throw AppException.BadRequest("الطالب مسند بالفعل لهذا المرشد");
            var ok = await tx.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Users u JOIN dbo.AdvisorProfiles ap ON ap.UserId=u.Id WHERE u.Id=@a AND u.DepartmentId=@d AND ap.Status='Active'",
                new { a = b.ToAdvisorId, d = Me.DepartmentId });
            if (ok == 0) throw AppException.BadRequest("المرشد المختار غير متاح");
            var newId = await tx.InsertAsync(@"INSERT dbo.DistributionPlans(FacultyId,DepartmentId,TermId,Kind,Status,Note,CreatedBy)
                VALUES (@fac,@dept,(SELECT TOP 1 Id FROM dbo.AcademicTerms WHERE IsCurrent=1),'Transfer','PendingHead',@reason,@me)",
                new { fac = s.Int("FacultyId"), dept = s.Int("DepartmentId"), reason, me = Me.Id });
            await tx.ExecAsync("INSERT dbo.DistributionPlanItems(PlanId,StudentId,FromAdvisorId,ToAdvisorId) VALUES (@newId,@s,@from,@to)",
                new { newId, s = b.StudentId, from = s.IntN("AdvisorId"), to = b.ToAdvisorId });
            await tx.ExecAsync("INSERT dbo.PlanHistory(PlanId,ActorId,Action,Note) VALUES (@newId,@me,N'إنشاء طلب نقل وإرساله لرئيس القسم',@reason)", new { newId, me = Me.Id, reason });
            var head = await tx.ScalarAsync<int?>("SELECT HeadUserId FROM dbo.Departments WHERE Id=@d", new { d = s.Int("DepartmentId") });
            if (head != null) await Notify.SendAsync(new[] { head.Value }, $"طلب نقل الطالب {s.Str("FullName")} بانتظار اعتمادك", "/distribution", tx);
            await Audit.LogAsync("إنشاء", $"طلب نقل الطالب {s.Str("FullName")}", "Plan", newId, tx);
            return newId;
        });
        return Ok(new { id });
    }
}

public sealed record SessionBody(DateTime? SessionDate, string? Kind, string? Topic, string? Notes, List<int>? StudentIds);

/// <summary>سجل الجلسات الإرشادية للمرشد</summary>
[Route("api/sessions"), RolesOnly(RoleCodes.ADV)]
public sealed class SessionsController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? period)
    {
        var p = new P { ["me"] = Me.Id };
        var w = "s.AdvisorId=@me";
        if (AppClock.IsPeriod(period)) { w += " AND CONVERT(CHAR(7), s.SessionDate, 120)=@period"; p["period"] = period; }
        return Ok(await Db.RowsAsync($@"SELECT s.Id, s.SessionDate, s.Kind, s.Topic, s.Notes,
                (SELECT COUNT(*) FROM dbo.AdvisingSessionStudents x WHERE x.SessionId=s.Id) AS StudentsCount,
                (SELECT STRING_AGG(st.FullName, N'، ') FROM dbo.AdvisingSessionStudents x JOIN dbo.Students st ON st.Id=x.StudentId WHERE x.SessionId=s.Id) AS StudentNames
            FROM dbo.AdvisingSessions s WHERE {w} ORDER BY s.SessionDate DESC, s.Id DESC", p));
    }

    [HttpPost]
    public async Task<IActionResult> Create(SessionBody b)
    {
        var ids = (b.StudentIds ?? new()).Distinct().ToList();
        if (ids.Count == 0) throw AppException.BadRequest("اختر طالبًا واحدًا على الأقل");
        if (b.Kind is not ("Individual" or "Group")) throw AppException.BadRequest("نوع الجلسة غير صحيح");
        var topic = Text.Req(b.Topic, "موضوع الجلسة", 200);
        var date = (b.SessionDate ?? Clock.LocalNow).Date;
        var id = await Db.TxAsync(async tx =>
        {
            var mine = await tx.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Students WHERE AdvisorId=@me AND Id IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@ids, ','))",
                new { me = Me.Id, ids = SqlList.Ids(ids) });
            if (mine != ids.Count) throw AppException.Forbidden("لا يمكن تسجيل جلسة لطلاب غير مكلف بهم");
            var newId = await tx.InsertAsync("INSERT dbo.AdvisingSessions(AdvisorId,SessionDate,Kind,Topic,Notes) VALUES (@me,@date,@kind,@topic,@notes)",
                new { me = Me.Id, date, kind = b.Kind, topic, notes = Text.Opt(b.Notes, 2000) });
            await tx.ExecAsync("INSERT dbo.AdvisingSessionStudents(SessionId,StudentId) SELECT @newId, CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')", new { newId, ids = SqlList.Ids(ids) });
            await Audit.LogAsync("تسجيل جلسة", $"جلسة {(b.Kind == "Group" ? "جماعية" : "فردية")} – {topic} ({ids.Count} طالب)", "Session", newId, tx);
            return newId;
        });
        return Ok(new { id });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await Db.ExecAsync("DELETE FROM dbo.AdvisingSessions WHERE Id=@id AND AdvisorId=@me", new { id, me = Me.Id }) == 0) throw AppException.NotFound();
        await Audit.LogAsync("حذف", "حذف جلسة إرشادية", "Session", id);
        return Ok(new { ok = true });
    }
}
