using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Aams.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Aams.Api.Controllers;

public sealed record ReportBody(string? ReportType, string? Period, string? Title,
    int? StudentsCount, int? StudentsMet, int? IndividualSessions, int? GroupSessions, int? AtRiskStudents, int? ReferredCases,
    string? Activities, string? Problems, string? Recommendations, List<int>? AttachmentIds, bool Submit);
public sealed record RemindBody(List<int>? AdvisorIds, string? Period);

/// <summary>التقارير ومسار اعتمادها (FR-028..032، FR-037..039)</summary>
[Perm("reports", 1)]
public sealed class ReportsController : ApiBase
{
    private const string Select = @"SELECT r.Id, r.ReportType, r.Period, r.Title, r.AuthorId, r.AuthorRole, r.FacultyId, r.DepartmentId, r.Status, r.Stage, r.Version, r.ParentReportId,
            r.SubmittedAt, r.ApprovedAt, r.CreatedAt, a.FullName AS AuthorName, f.Name AS FacultyName, d.Name AS DepartmentName,
            (SELECT COUNT(*) FROM dbo.Attachments x WHERE x.OwnerType='Report' AND x.OwnerId=r.Id) AS AttachmentsCount
        FROM dbo.Reports r JOIN dbo.Users a ON a.Id=r.AuthorId LEFT JOIN dbo.Faculties f ON f.Id=r.FacultyId LEFT JOIN dbo.Departments d ON d.Id=r.DepartmentId";

    [HttpGet]
    public async Task<IActionResult> List(string? tab, string? type, string? status, string? period, string? search, int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize);
        var p = new P { ["off"] = pg.Offset, ["size"] = pg.PageSize, ["me"] = Me.Id };
        var visible = Workflow.VisibleSql(Me, p);
        var reviewable = Workflow.ReviewableSql(Me, p);
        var baseW = tab switch { "todo" => reviewable, "mine" => "r.AuthorId=@me", _ => visible };
        var where = new List<string> { baseW };
        if (!string.IsNullOrWhiteSpace(type)) { where.Add("r.ReportType=@type"); p["type"] = type; }
        if (!string.IsNullOrWhiteSpace(status)) { where.Add("r.Status=@st"); p["st"] = status; }
        if (AppClock.IsPeriod(period)) { where.Add("r.Period=@period"); p["period"] = period; }
        if (!string.IsNullOrWhiteSpace(search)) { where.Add("(r.Title LIKE @s OR a.FullName LIKE @s)"); p["s"] = Text.Like(search); }
        var w = string.Join(" AND ", where);
        var total = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Reports r JOIN dbo.Users a ON a.Id=r.AuthorId WHERE {w}", p);
        var items = await Db.RowsAsync($"{Select} WHERE {w} ORDER BY ISNULL(r.SubmittedAt, r.CreatedAt) DESC OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        var counts = await Db.RowAsync($@"SELECT
                (SELECT COUNT(*) FROM dbo.Reports r WHERE {reviewable}) AS Todo,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE r.AuthorId=@me) AS Mine,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE {visible}) AS AllVisible,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE {visible} AND r.Status='Pending') AS Pending,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE {visible} AND r.Status='Approved') AS Approved,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE {visible} AND r.Status='Returned') AS Returned", p);
        foreach (var r in items) r["CanReview"] = await CanReviewAsync(r);
        return Ok(new { items, total, page = pg.Page, pageSize = pg.PageSize, counts, periods = await Db.ColumnAsync<string>("SELECT DISTINCT TOP 24 Period FROM dbo.Reports ORDER BY Period DESC") });
    }

    private async Task<bool> CanReviewAsync(Row r)
    {
        var p = new P { ["rid"] = r.Int("Id") };
        return await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Reports r WHERE r.Id=@rid AND {Workflow.ReviewableSql(Me, p)}", p) > 0;
    }

    private async Task<Row> LoadVisibleAsync(int id, DbTx? tx = null)
    {
        var p = new P { ["rid"] = id };
        var sql = $@"SELECT r.*, a.FullName AS AuthorName, f.Name AS FacultyName, d.Name AS DepartmentName
            FROM dbo.Reports r JOIN dbo.Users a ON a.Id=r.AuthorId LEFT JOIN dbo.Faculties f ON f.Id=r.FacultyId LEFT JOIN dbo.Departments d ON d.Id=r.DepartmentId
            WHERE r.Id=@rid AND ({Workflow.VisibleSql(Me, p)} OR {Workflow.ReviewableSql(Me, p)})";
        return (tx != null ? await tx.RowAsync(sql, p) : await Db.RowAsync(sql, p)) ?? throw AppException.NotFound("التقرير غير موجود أو خارج نطاق صلاحياتك");
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var r = await LoadVisibleAsync(id);
        var history = await Db.RowsAsync("SELECT h.Action, h.Note, h.CreatedAt, u.FullName AS ActorName FROM dbo.ReportHistory h LEFT JOIN dbo.Users u ON u.Id=h.ActorId WHERE h.ReportId=@id ORDER BY h.Id", new { id });
        var attachments = await Db.RowsAsync("SELECT Id, FileName, SizeBytes, ContentType, UploadedAt FROM dbo.Attachments WHERE OwnerType='Report' AND OwnerId=@id", new { id });
        var children = await Db.RowsAsync("SELECT Id, Version, Status FROM dbo.Reports WHERE ParentReportId=@id", new { id });
        var isAuthor = r.Int("AuthorId") == Me.Id;
        var status = r.Str("Status");
        var day = await Settings.DeadlineDayAsync();
        r["DeadlineUtc"] = Clock.DeadlineUtc(r.Str("Period"), day);
        return Ok(new
        {
            report = r, history, attachments, children,
            stageNames = Workflow.StageNames,
            authorLevel = Workflow.AuthorLevel(r.Str("AuthorRole")),
            canReview = await CanReviewAsync(r),
            canEdit = isAuthor && status is "Draft" or "Returned" && Me.Role == r.Str("AuthorRole"),
            canDelete = isAuthor && status == "Draft",
            canRevise = isAuthor && status == "Approved" && children.Count == 0 && Me.Role == r.Str("AuthorRole")
        });
    }

    private void ValidateBody(ReportBody b, out string type, out string period, out string title)
    {
        type = b.ReportType ?? "Monthly";
        if (!Workflow.ReportTypes.Contains(type)) throw AppException.BadRequest("نوع التقرير غير صحيح");
        if (Me.Role == RoleCodes.ADV && !Workflow.AdvisorReportTypes.Contains(type)) throw AppException.BadRequest("هذا النوع من التقارير غير متاح للمرشد");
        period = b.Period ?? Clock.PreviousPeriod;
        if (!AppClock.IsPeriod(period)) throw AppException.BadRequest("الفترة يجب أن تكون بالصيغة YYYY-MM");
        title = Text.Req(b.Title, "عنوان التقرير", 300);
        foreach (var v in new[] { b.StudentsCount, b.StudentsMet, b.IndividualSessions, b.GroupSessions, b.AtRiskStudents, b.ReferredCases })
            if (v is < 0 or > 1_000_000) throw AppException.BadRequest("الأرقام يجب أن تكون موجبة");
        if (b.Submit && string.IsNullOrWhiteSpace(b.Activities)) throw AppException.BadRequest("اكتب الأنشطة والإنجازات قبل الإرسال");
    }

    private static object Fields(ReportBody b) => new
    {
        sc = b.StudentsCount ?? 0, sm = b.StudentsMet ?? 0, ind = b.IndividualSessions ?? 0, grp = b.GroupSessions ?? 0,
        risk = b.AtRiskStudents ?? 0, refd = b.ReferredCases ?? 0,
        act = Text.Opt(b.Activities, 20000), prob = Text.Opt(b.Problems, 20000), recs = Text.Opt(b.Recommendations, 20000)
    };

    private static P Merge(object a, object b) { var p = new P(a); foreach (var kv in new P(b)) p[kv.Key] = kv.Value; return p; }

    private async Task LinkAttachmentsAsync(DbTx tx, int reportId, List<int>? ids)
    {
        if (ids == null || ids.Count == 0) return;
        await tx.ExecAsync(@"UPDATE dbo.Attachments SET OwnerType='Report', OwnerId=@rid
            WHERE Id IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')) AND UploadedBy=@me AND OwnerType='Pending'",
            new { rid = reportId, ids = SqlList.Ids(ids), me = Me.Id });
    }

    [HttpPost]
    public async Task<IActionResult> Create(ReportBody b)
    {
        if (!Workflow.ReportCreators.Contains(Me.Role)) throw AppException.Forbidden("دورك الحالي لا يتيح إنشاء تقارير");
        ValidateBody(b, out var type, out var period, out var title);
        var id = await Db.TxAsync(async tx =>
        {
            var p = Merge(new
            {
                type, period, title, me = Me.Id, role = Me.Role,
                fac = Me.FacultyId, dept = Me.Role is RoleCodes.ADV or RoleCodes.DCO ? Me.DepartmentId : null,
                stage = (byte)Workflow.AuthorLevel(Me.Role)
            }, Fields(b));
            var newId = await tx.InsertAsync(@"INSERT dbo.Reports(ReportType,Period,Title,AuthorId,AuthorRole,FacultyId,DepartmentId,Status,Stage,
                    StudentsCount,StudentsMet,IndividualSessions,GroupSessions,AtRiskStudents,ReferredCases,Activities,Problems,Recommendations)
                VALUES (@type,@period,@title,@me,@role,@fac,@dept,'Draft',@stage,@sc,@sm,@ind,@grp,@risk,@refd,@act,@prob,@recs)", p);
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@newId,@me,N'إنشاء التقرير')", new { newId, me = Me.Id });
            await LinkAttachmentsAsync(tx, newId, b.AttachmentIds);
            await Audit.LogAsync("إنشاء", $"إنشاء تقرير: {title}", "Report", newId, tx);
            if (b.Submit) await SubmitInternalAsync(tx, newId);
            return newId;
        });
        return Ok(new { id });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, ReportBody b)
    {
        ValidateBody(b, out var type, out var period, out var title);
        await Db.TxAsync(async tx =>
        {
            var r = await LoadVisibleAsync(id, tx);
            if (r.Int("AuthorId") != Me.Id || r.Str("Status") is not ("Draft" or "Returned")) throw AppException.Forbidden("لا يمكن تعديل التقرير في حالته الحالية");
            await tx.ExecAsync(@"UPDATE dbo.Reports SET ReportType=@type, Period=@period, Title=@title, StudentsCount=@sc, StudentsMet=@sm, IndividualSessions=@ind,
                    GroupSessions=@grp, AtRiskStudents=@risk, ReferredCases=@refd, Activities=@act, Problems=@prob, Recommendations=@recs, UpdatedAt=SYSUTCDATETIME()
                WHERE Id=@id", Merge(new { id, type, period, title }, Fields(b)));
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@id,@me,N'تعديل التقرير')", new { id, me = Me.Id });
            await LinkAttachmentsAsync(tx, id, b.AttachmentIds);
            await Audit.LogAsync("تعديل", $"تعديل تقرير: {title}", "Report", id, tx);
            if (b.Submit) await SubmitInternalAsync(tx, id);
        });
        return Ok(new { id });
    }

    [HttpPost("{id:int}/submit")]
    public async Task<IActionResult> Submit(int id)
    {
        await Db.TxAsync(tx => SubmitInternalAsync(tx, id));
        return Ok(new { ok = true });
    }

    private async Task SubmitInternalAsync(DbTx tx, int id)
    {
        var r = await tx.RowAsync("SELECT Id, Title, AuthorId, AuthorRole, FacultyId, DepartmentId, Status, Activities FROM dbo.Reports WHERE Id=@id", new { id })
                ?? throw AppException.NotFound();
        if (r.Int("AuthorId") != Me.Id || r.Str("Status") is not ("Draft" or "Returned")) throw AppException.Forbidden("لا يمكن إرسال التقرير في حالته الحالية");
        if (string.IsNullOrWhiteSpace(r.StrN("Activities"))) throw AppException.BadRequest("اكتب الأنشطة والإنجازات قبل الإرسال");
        var level = Workflow.AuthorLevel(r.Str("AuthorRole"));
        if (level >= 4)
        {
            await tx.ExecAsync("UPDATE dbo.Reports SET Status='Approved', Stage=4, SubmittedAt=SYSUTCDATETIME(), ApprovedAt=SYSUTCDATETIME(), ReturnNote=NULL WHERE Id=@id", new { id });
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@id,@me,N'رفع إلى نائب رئيس الجامعة لشئون التعليم والطلاب')", new { id, me = Me.Id });
            await Audit.LogAsync("إرسال تقرير", $"رفع للإدارة العليا: {r.Str("Title")}", "Report", id, tx);
            return;
        }
        var stage = level + 1;
        await tx.ExecAsync("UPDATE dbo.Reports SET Status='Pending', Stage=@stage, SubmittedAt=SYSUTCDATETIME(), ReturnNote=NULL WHERE Id=@id", new { id, stage = (byte)stage });
        await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@id,@me,@act)", new { id, me = Me.Id, act = $"إرسال إلى {Workflow.StageNames[stage]}" });
        var reviewers = await Workflow.ReviewersAsync(tx, stage, r.IntN("FacultyId"), r.IntN("DepartmentId"), r.Int("AuthorId"));
        await Notify.SendAsync(reviewers, $"تقرير جديد بانتظار مراجعتك: {r.Str("Title")} – من {Me.Name}", "/reports", tx);   // FR-037
        await Audit.LogAsync("إرسال تقرير", $"{r.Str("Title")} ← {Workflow.StageNames[stage]}", "Report", id, tx);
    }

    private async Task<Row> LoadForReviewAsync(DbTx tx, int id)
    {
        var p = new P { ["rid"] = id };
        return await tx.RowAsync($"SELECT r.* FROM dbo.Reports r WHERE r.Id=@rid AND {Workflow.ReviewableSql(Me, p)}", p)
               ?? throw AppException.Forbidden("لا يمكنك مراجعة هذا التقرير أو أنه لم يعد بانتظار مراجعتك");
    }

    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id, NoteBody b)
    {
        await Db.TxAsync(async tx =>
        {
            var r = await LoadForReviewAsync(tx, id);
            var stage = (int)Convert.ToByte(r["Stage"]);
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action,Note) VALUES (@id,@me,@act,@note)",
                new { id, me = Me.Id, act = $"اعتماد {Workflow.StageNames[stage]}", note = Text.Opt(b.Note, 1000) });
            if (stage < 4)
            {
                var next = stage + 1;
                await tx.ExecAsync("UPDATE dbo.Reports SET Stage=@next, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", new { id, next = (byte)next });
                await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@id,NULL,@act)", new { id, act = $"رفع إلى {Workflow.StageNames[next]}" });
                var reviewers = await Workflow.ReviewersAsync(tx, next, r.IntN("FacultyId"), r.IntN("DepartmentId"), r.Int("AuthorId"));
                await Notify.SendAsync(reviewers, $"تقرير بانتظار اعتمادك: {r.Str("Title")}", "/reports", tx);
                await Notify.SendAsync(new[] { r.Int("AuthorId") }, $"اعتمد {Workflow.StageNames[stage]} تقريرك «{r.Str("Title")}» ورُفع إلى {Workflow.StageNames[next]}", "/reports", tx);   // FR-038
            }
            else
            {
                await tx.ExecAsync("UPDATE dbo.Reports SET Status='Approved', ApprovedAt=SYSUTCDATETIME(), UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", new { id });
                await Notify.SendAsync(new[] { r.Int("AuthorId") }, $"اعتُمد تقريرك «{r.Str("Title")}» نهائيًا من الوحدة المركزية", "/reports", tx);
            }
            await Audit.LogAsync("اعتماد تقرير", $"{Workflow.StageNames[stage]}: {r.Str("Title")}", "Report", id, tx);
        });
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/return")]
    public async Task<IActionResult> Return(int id, NoteBody b)
    {
        var note = Text.Req(b.Note, "ملاحظات الإعادة", 1000);
        await Db.TxAsync(async tx =>
        {
            var r = await LoadForReviewAsync(tx, id);
            await tx.ExecAsync("UPDATE dbo.Reports SET Status='Returned', Stage=@stage, ReturnNote=@note, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id",
                new { id, note, stage = (byte)(Workflow.AuthorLevel(r.Str("AuthorRole")) + 1) });
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action,Note) VALUES (@id,@me,N'إعادة للتعديل',@note)", new { id, me = Me.Id, note });
            await Notify.SendAsync(new[] { r.Int("AuthorId") }, $"أُعيد تقريرك «{r.Str("Title")}» للتعديل: {note}", "/reports", tx);   // FR-039
            await Audit.LogAsync("إعادة تقرير", $"{r.Str("Title")}: {note}", "Report", id, tx);
        });
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/reject")]
    public async Task<IActionResult> Reject(int id, NoteBody b)
    {
        var note = Text.Req(b.Note, "سبب الرفض", 1000);
        await Db.TxAsync(async tx =>
        {
            var r = await LoadForReviewAsync(tx, id);
            await tx.ExecAsync("UPDATE dbo.Reports SET Status='Rejected', RejectNote=@note, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id", new { id, note });
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action,Note) VALUES (@id,@me,N'رفض التقرير',@note)", new { id, me = Me.Id, note });
            await Notify.SendAsync(new[] { r.Int("AuthorId") }, $"رُفض تقريرك «{r.Str("Title")}»: {note}", "/reports", tx);
            await Audit.LogAsync("رفض تقرير", $"{r.Str("Title")}: {note}", "Report", id, tx);
        });
        return Ok(new { ok = true });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var n = await Db.ExecAsync("DELETE FROM dbo.Reports WHERE Id=@id AND AuthorId=@me AND Status='Draft'", new { id, me = Me.Id });
        if (n == 0) throw AppException.BadRequest("لا يمكن حذف إلا المسودات الخاصة بك. التقرير المعتمد لا يُحذف ويمكن إصدار نسخة معدلة منه.");
        await Audit.LogAsync("حذف", "حذف مسودة تقرير", "Report", id);
        return Ok(new { ok = true });
    }

    /// <summary>إصدار نسخة معدلة من تقرير معتمد مع الاحتفاظ بالنسخة السابقة</summary>
    [HttpPost("{id:int}/revise")]
    public async Task<IActionResult> Revise(int id)
    {
        var newId = await Db.TxAsync(async tx =>
        {
            var r = await LoadVisibleAsync(id, tx);
            if (r.Int("AuthorId") != Me.Id || r.Str("Status") != "Approved") throw AppException.BadRequest("يمكن إصدار نسخة معدلة من تقاريرك المعتمدة فقط");
            if (await tx.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Reports WHERE ParentReportId=@id", new { id }) > 0) throw AppException.Conflict("صدرت نسخة معدلة من هذا التقرير بالفعل");
            var nid = await tx.InsertAsync(@"INSERT dbo.Reports(ReportType,Period,Title,AuthorId,AuthorRole,FacultyId,DepartmentId,Status,Stage,Version,ParentReportId,
                    StudentsCount,StudentsMet,IndividualSessions,GroupSessions,AtRiskStudents,ReferredCases,Activities,Problems,Recommendations)
                SELECT ReportType,Period,Title,AuthorId,AuthorRole,FacultyId,DepartmentId,'Draft',
                    CASE AuthorRole WHEN 'ADV' THEN 1 WHEN 'DCO' THEN 2 WHEN 'FAU' THEN 3 WHEN 'FAM' THEN 3 ELSE 4 END, Version+1, Id,
                    StudentsCount,StudentsMet,IndividualSessions,GroupSessions,AtRiskStudents,ReferredCases,Activities,Problems,Recommendations
                FROM dbo.Reports WHERE Id=@id", new { id });
            await tx.ExecAsync("INSERT dbo.ReportHistory(ReportId,ActorId,Action) VALUES (@nid,@me,@act)", new { nid, me = Me.Id, act = $"إصدار نسخة معدلة من الإصدار {r.Int("Version")}" });
            await Audit.LogAsync("إنشاء", $"نسخة معدلة من التقرير {id}", "Report", nid, tx);
            return nid;
        });
        return Ok(new { id = newId });
    }

    /// <summary>تعبئة أرقام التقرير تلقائيًا: من سجل الجلسات للمرشد، أو تجميع تقارير المرشدين للمستويات الأعلى</summary>
    [HttpGet("prefill")]
    public async Task<IActionResult> Prefill(string? period)
    {
        period = AppClock.IsPeriod(period) ? period! : Clock.PreviousPeriod;
        if (Me.Role == RoleCodes.ADV)
        {
            var from = Clock.LocalMonthStartUtc(period).Date;
            var row = await Db.RowAsync(@"SELECT
                    (SELECT COUNT(*) FROM dbo.Students WHERE AdvisorId=@me AND IsActive=1) AS StudentsCount,
                    (SELECT COUNT(*) FROM dbo.Students WHERE AdvisorId=@me AND IsActive=1 AND Gpa < 2) AS AtRiskStudents,
                    (SELECT COUNT(*) FROM dbo.AdvisingSessions WHERE AdvisorId=@me AND CONVERT(CHAR(7), SessionDate, 120)=@period AND Kind='Individual') AS IndividualSessions,
                    (SELECT COUNT(*) FROM dbo.AdvisingSessions WHERE AdvisorId=@me AND CONVERT(CHAR(7), SessionDate, 120)=@period AND Kind='Group') AS GroupSessions,
                    (SELECT COUNT(DISTINCT x.StudentId) FROM dbo.AdvisingSessions s JOIN dbo.AdvisingSessionStudents x ON x.SessionId=s.Id WHERE s.AdvisorId=@me AND CONVERT(CHAR(7), s.SessionDate, 120)=@period) AS StudentsMet,
                    0 AS ReferredCases", new { me = Me.Id, period });
            return Ok(new { source = "sessions", period, values = row, count = 0 });
        }
        var p = new P { ["period"] = period };
        var scope = Me.Scope(p, "r.FacultyId", "r.DepartmentId");
        var agg = await Db.RowAsync($@"SELECT COUNT(*) AS Cnt, ISNULL(SUM(StudentsCount),0) AS StudentsCount, ISNULL(SUM(StudentsMet),0) AS StudentsMet,
                ISNULL(SUM(IndividualSessions),0) AS IndividualSessions, ISNULL(SUM(GroupSessions),0) AS GroupSessions,
                ISNULL(SUM(AtRiskStudents),0) AS AtRiskStudents, ISNULL(SUM(ReferredCases),0) AS ReferredCases
            FROM dbo.Reports r WHERE r.AuthorRole='ADV' AND r.Period=@period AND r.Status NOT IN ('Draft','Rejected') AND {scope}", p);
        return Ok(new { source = "reports", period, values = agg, count = agg?.Int("Cnt") ?? 0 });
    }

    /// <summary>المرشدون المتأخرون عن رفع التقرير الشهري</summary>
    [HttpGet("late")]
    public async Task<IActionResult> Late(string? period)
    {
        if (Me.Role == RoleCodes.ADV) throw AppException.Forbidden();
        var p = new P();
        var c = await Compliance.ComputeAsync(Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id"), p, AppClock.IsPeriod(period) ? period : null);
        return Ok(new { period = c.Period, deadline = c.DeadlineUtc, total = c.Total, submitted = c.Submitted, onTime = c.OnTime, rate = c.Rate, late = c.Late });
    }

    [HttpPost("remind")]
    public async Task<IActionResult> Remind(RemindBody b)
    {
        if (Me.Role == RoleCodes.ADV) throw AppException.Forbidden();
        var p = new P();
        var c = await Compliance.ComputeAsync(Me.Scope(p, "u.FacultyId", "u.DepartmentId", "u.Id"), p, AppClock.IsPeriod(b.Period) ? b.Period : null);
        var targets = c.Late.Select(r => r.Int("Id")).Where(i => b.AdvisorIds == null || b.AdvisorIds.Contains(i)).ToList();
        if (targets.Count == 0) return Ok(new { sent = 0 });
        var deadlineLocal = c.DeadlineUtc.ToString("yyyy-MM-dd");
        await Db.TxAsync(async tx =>
        {
            await Notify.SendAsync(targets, $"تذكير: لم يتم رفع التقرير الشهري لفترة {c.Period} حتى الآن", "/reports", tx);
            var mid = await tx.InsertAsync("INSERT dbo.Messages(SenderId,Kind,Subject,Body,SentAt) VALUES (@me,'Message',@subj,@body,SYSUTCDATETIME())",
                new { me = Me.Id, subj = $"تذكير برفع التقرير الشهري – {c.Period}", body = $"الزملاء الأفاضل،\nنرجو التكرم برفع التقرير الشهري لفترة {c.Period} على المنظومة في أقرب وقت، علمًا بأن الموعد المحدد كان {deadlineLocal}.\nمع خالص الشكر." });
            await tx.ExecAsync("INSERT dbo.MessageRecipients(MessageId,RecipientId) SELECT @mid, CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')", new { mid, ids = SqlList.Ids(targets) });
            await Audit.LogAsync("إرسال إشعار", $"تذكير {targets.Count} مرشد برفع التقرير الشهري ({c.Period})", tx: tx);
        });
        return Ok(new { sent = targets.Count });
    }
}

/// <summary>رفع وتنزيل المرفقات (FR-025)</summary>
public sealed class AttachmentsController : ApiBase
{
    private string Root
    {
        get
        {
            var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
            var path = cfg["Uploads:Path"] ?? "App_Data/uploads";
            var full = Path.IsPathRooted(path) ? path : Path.Combine(env.ContentRootPath, path);
            Directory.CreateDirectory(full);
            return full;
        }
    }

    [HttpPost, RequestSizeLimit(60 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file)
    {
        if (file == null || file.Length == 0) throw AppException.BadRequest("اختر ملفًا");
        var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var max = (cfg.GetValue<long?>("Uploads:MaxSizeMB") ?? 10) * 1024 * 1024;
        if (file.Length > max) throw AppException.BadRequest($"حجم الملف أكبر من المسموح ({max / 1024 / 1024} ميجابايت)");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var allowed = cfg.GetSection("Uploads:AllowedExtensions").Get<string[]>() ?? new[] { ".pdf", ".docx", ".xlsx", ".jpg", ".png" };
        if (!allowed.Contains(ext)) throw AppException.BadRequest($"نوع الملف {ext} غير مسموح");
        var stored = $"{Guid.NewGuid():N}{ext}";
        await using (var fs = System.IO.File.Create(Path.Combine(Root, stored))) await file.CopyToAsync(fs);
        var name = Path.GetFileName(file.FileName);
        if (name.Length > 250) name = name[^250..];
        var id = await Db.UseAsync(tx => tx.InsertAsync(@"INSERT dbo.Attachments(OwnerType,OwnerId,FileName,StoredName,ContentType,SizeBytes,UploadedBy)
            VALUES ('Pending',NULL,@name,@stored,@ct,@size,@me)", new { name, stored, ct = string.IsNullOrEmpty(file.ContentType) ? "application/octet-stream" : file.ContentType, size = file.Length, me = Me.Id }));
        return Ok(new { id, fileName = name, sizeBytes = file.Length });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Download(int id)
    {
        var a = await Db.RowAsync("SELECT * FROM dbo.Attachments WHERE Id=@id", new { id }) ?? throw AppException.NotFound();
        var allowed = a.Int("UploadedBy") == Me.Id;
        if (!allowed && a.Str("OwnerType") == "Report")
        {
            var p = new P { ["rid"] = a.Int("OwnerId") };
            allowed = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Reports r WHERE r.Id=@rid AND ({Workflow.VisibleSql(Me, p)} OR {Workflow.ReviewableSql(Me, p)})", p) > 0;
        }
        else if (!allowed && a.Str("OwnerType") == "Message")
        {
            allowed = await Db.ScalarAsync<int>(@"SELECT COUNT(*) FROM dbo.Messages m WHERE m.Id=@mid AND (m.SenderId=@me OR EXISTS (SELECT 1 FROM dbo.MessageRecipients x WHERE x.MessageId=m.Id AND x.RecipientId=@me))",
                new { mid = a.Int("OwnerId"), me = Me.Id }) > 0;
        }
        if (!allowed) throw AppException.Forbidden();
        var path = Path.Combine(Root, a.Str("StoredName"));
        if (!System.IO.File.Exists(path)) throw AppException.NotFound("الملف غير موجود على الخادم");
        return PhysicalFile(path, a.Str("ContentType"), a.Str("FileName"));
    }
}
