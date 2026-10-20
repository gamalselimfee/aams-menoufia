using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Aams.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Aams.Api.Controllers;

public sealed record MessageBody(int? DraftId, string? Kind, List<int>? RecipientIds, string? GroupKey, string? Subject, string? Body,
    List<int>? AttachmentIds, bool IsDraft, int? ParentMessageId);

/// <summary>المراسلات الداخلية: وارد، صادر، مسودات، تعميمات، ملاحظات داخلية، أرشيف (FR-023..027)</summary>
[Perm("messages", 1)]
public sealed class MessagesController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? folder, string? search, int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize);
        var p = new P { ["me"] = Me.Id, ["off"] = pg.Offset, ["size"] = pg.PageSize };
        const string rcpt = "EXISTS (SELECT 1 FROM dbo.MessageRecipients x WHERE x.MessageId=m.Id AND x.RecipientId=@me";
        var w = (folder ?? "inbox") switch
        {
            "sent" => "m.SenderId=@me AND m.IsDraft=0 AND m.SenderArchivedAt IS NULL",
            "drafts" => "m.SenderId=@me AND m.IsDraft=1",
            "circulars" => $"m.IsDraft=0 AND m.Kind='Circular' AND (m.SenderId=@me OR {rcpt}))",
            "notes" => $"m.IsDraft=0 AND m.Kind='Note' AND (m.SenderId=@me OR {rcpt}))",
            "archive" => $"m.IsDraft=0 AND ((m.SenderId=@me AND m.SenderArchivedAt IS NOT NULL) OR {rcpt} AND x.ArchivedAt IS NOT NULL))",
            _ => $"m.IsDraft=0 AND m.Kind<>'Note' AND {rcpt} AND x.ArchivedAt IS NULL)"
        };
        if (!string.IsNullOrWhiteSpace(search)) { w += " AND (m.Subject LIKE @s OR m.Body LIKE @s OR s.FullName LIKE @s)"; p["s"] = Text.Like(search); }
        var total = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Messages m JOIN dbo.Users s ON s.Id=m.SenderId WHERE {w}", p);
        var items = await Db.RowsAsync($@"SELECT m.Id, m.Kind, m.Subject, LEFT(m.Body, 160) AS Preview, m.IsDraft, ISNULL(m.SentAt, m.CreatedAt) AS SentAt,
                m.SenderId, s.FullName AS SenderName,
                (SELECT COUNT(*) FROM dbo.MessageRecipients r WHERE r.MessageId=m.Id) AS RecipientsCount,
                (SELECT TOP 1 u.FullName FROM dbo.MessageRecipients r JOIN dbo.Users u ON u.Id=r.RecipientId WHERE r.MessageId=m.Id) AS FirstRecipientName,
                (SELECT r.ReadAt FROM dbo.MessageRecipients r WHERE r.MessageId=m.Id AND r.RecipientId=@me) AS MyReadAt,
                CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.MessageRecipients r WHERE r.MessageId=m.Id AND r.RecipientId=@me) THEN 1 ELSE 0 END AS BIT) AS IsRecipient,
                (SELECT COUNT(*) FROM dbo.Attachments a WHERE a.OwnerType='Message' AND a.OwnerId=m.Id) AS AttachmentsCount
            FROM dbo.Messages m JOIN dbo.Users s ON s.Id=m.SenderId
            WHERE {w} ORDER BY ISNULL(m.SentAt, m.CreatedAt) DESC OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        return Ok(Page(items, total, pg));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var m = await Db.RowAsync(@"SELECT m.*, s.FullName AS SenderName FROM dbo.Messages m JOIN dbo.Users s ON s.Id=m.SenderId
            WHERE m.Id=@id AND (m.SenderId=@me OR EXISTS (SELECT 1 FROM dbo.MessageRecipients x WHERE x.MessageId=m.Id AND x.RecipientId=@me))", new { id, me = Me.Id })
            ?? throw AppException.NotFound("الرسالة غير موجودة");
        await Db.ExecAsync("UPDATE dbo.MessageRecipients SET ReadAt=SYSUTCDATETIME() WHERE MessageId=@id AND RecipientId=@me AND ReadAt IS NULL", new { id, me = Me.Id });
        var isSender = m.Int("SenderId") == Me.Id;
        var recipients = await Db.RowsAsync(@"SELECT r.RecipientId AS Id, u.FullName, r.ReadAt FROM dbo.MessageRecipients r JOIN dbo.Users u ON u.Id=r.RecipientId
            WHERE r.MessageId=@id ORDER BY u.FullName", new { id });
        if (!isSender) foreach (var r in recipients) r["ReadAt"] = null;   // حالة القراءة تظهر للمرسل فقط
        var attachments = await Db.RowsAsync("SELECT Id, FileName, SizeBytes FROM dbo.Attachments WHERE OwnerType='Message' AND OwnerId=@id", new { id });
        var archived = isSender ? m["SenderArchivedAt"] != null
            : await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.MessageRecipients WHERE MessageId=@id AND RecipientId=@me AND ArchivedAt IS NOT NULL", new { id, me = Me.Id }) > 0;
        return Ok(new { message = m, recipients, attachments, isSender, archived });
    }

    [HttpGet("recipients")]
    public async Task<IActionResult> Recipients()
    {
        var p = new P();
        var users = await Db.RowsAsync($@"SELECT u.Id, u.FullName, f.Name AS FacultyName, d.Name AS DepartmentName,
                (SELECT STRING_AGG(r.Code, ',') WITHIN GROUP (ORDER BY r.SortOrder) FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id) AS Roles
            FROM dbo.Users u LEFT JOIN dbo.Faculties f ON f.Id=u.FacultyId LEFT JOIN dbo.Departments d ON d.Id=u.DepartmentId
            WHERE {MessagingRules.AllowedSql(Me, p)} ORDER BY u.FullName", p);
        var groups = MessagingRules.Groups(Me).Select(g => new { key = g.Key, name = g.Name });
        return Ok(new { users, groups });
    }

    [HttpPost]
    public async Task<IActionResult> Send(MessageBody b)
    {
        var kind = b.Kind is "Circular" or "Note" ? b.Kind : "Message";
        var subject = b.IsDraft ? (Text.Opt(b.Subject, 300) ?? "(بدون موضوع)") : Text.Req(b.Subject, "الموضوع", 300);
        var body = b.IsDraft ? (b.Body ?? "") : Text.Req(b.Body, "نص الرسالة", 50000);
        var p = new P();
        var allowedSql = MessagingRules.AllowedSql(Me, p);
        var requested = (b.RecipientIds ?? new()).Distinct().Where(i => i != Me.Id).ToList();
        var recipients = new List<int>();
        if (requested.Count > 0)
        {
            p["ids"] = SqlList.Ids(requested);
            recipients = await Db.ColumnAsync<int>($"SELECT u.Id FROM dbo.Users u WHERE u.Id IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')) AND {allowedSql}", p);
            if (recipients.Count != requested.Count) throw AppException.Forbidden("بعض المستلمين خارج نطاق المراسلة المسموح لك");
        }
        if (!string.IsNullOrEmpty(b.GroupKey))
        {
            if (kind != "Circular") throw AppException.BadRequest("الإرسال لمجموعة متاح للتعميمات فقط");
            var g = MessagingRules.Groups(Me).FirstOrDefault(x => x.Key == b.GroupKey) ?? throw AppException.Forbidden("هذه المجموعة غير متاحة لدورك");
            var gp = new P { ["mMe"] = Me.Id, ["mFac"] = Me.FacultyId ?? -1, ["mDept"] = Me.DepartmentId ?? -1 };
            recipients = recipients.Union(await Db.ColumnAsync<int>($"SELECT u.Id FROM dbo.Users u WHERE {g.Sql} AND u.Id<>@mMe", gp)).ToList();
        }
        if (kind == "Circular" && MessagingRules.Groups(Me).Count == 0) throw AppException.Forbidden("التعميمات غير متاحة لدورك");
        if (kind == "Note" && recipients.Count == 0 && !b.IsDraft) recipients.Add(Me.Id);   // ملاحظة شخصية
        if (!b.IsDraft && recipients.Count == 0) throw AppException.BadRequest("اختر مستلمًا واحدًا على الأقل");

        var id = await Db.TxAsync(async tx =>
        {
            int mid;
            if (b.DraftId != null)
            {
                var n = await tx.ExecAsync(@"UPDATE dbo.Messages SET Kind=@kind, Subject=@subject, Body=@body, IsDraft=@draft, SentAt=CASE WHEN @draft=1 THEN NULL ELSE SYSUTCDATETIME() END
                    WHERE Id=@id AND SenderId=@me AND IsDraft=1", new { id = b.DraftId, kind, subject, body, draft = b.IsDraft, me = Me.Id });
                if (n == 0) throw AppException.NotFound("المسودة غير موجودة");
                mid = b.DraftId.Value;
                await tx.ExecAsync("DELETE FROM dbo.MessageRecipients WHERE MessageId=@mid", new { mid });
            }
            else
            {
                mid = await tx.InsertAsync(@"INSERT dbo.Messages(SenderId,Kind,Subject,Body,IsDraft,ParentMessageId,SentAt)
                    VALUES (@me,@kind,@subject,@body,@draft,@parent,CASE WHEN @draft=1 THEN NULL ELSE SYSUTCDATETIME() END)",
                    new { me = Me.Id, kind, subject, body, draft = b.IsDraft, parent = b.ParentMessageId });
            }
            if (recipients.Count > 0)
                await tx.ExecAsync("INSERT dbo.MessageRecipients(MessageId,RecipientId) SELECT @mid, CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')", new { mid, ids = SqlList.Ids(recipients) });
            if (b.AttachmentIds is { Count: > 0 })
                await tx.ExecAsync(@"UPDATE dbo.Attachments SET OwnerType='Message', OwnerId=@mid WHERE Id IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@ids, ','))
                    AND UploadedBy=@me AND (OwnerType='Pending' OR (OwnerType='Message' AND OwnerId=@mid))", new { mid, ids = SqlList.Ids(b.AttachmentIds), me = Me.Id });
            if (!b.IsDraft)
            {
                var label = kind == "Circular" ? "تعميم جديد" : kind == "Note" ? "ملاحظة داخلية" : "رسالة جديدة";
                await Notify.SendAsync(recipients.Where(r => r != Me.Id), $"{label} من {Me.Name}: {subject}", "/messages", tx);   // FR-026
                await Audit.LogAsync("إرسال رسالة", $"{label}: {subject} ({recipients.Count} مستلم)", "Message", mid, tx);
            }
            return mid;
        });
        return Ok(new { id });
    }

    [HttpPost("{id:int}/archive")]
    public async Task<IActionResult> Archive(int id)
    {
        var n = await Db.ExecAsync(@"UPDATE dbo.Messages SET SenderArchivedAt = CASE WHEN SenderArchivedAt IS NULL THEN SYSUTCDATETIME() ELSE NULL END WHERE Id=@id AND SenderId=@me;
            UPDATE dbo.MessageRecipients SET ArchivedAt = CASE WHEN ArchivedAt IS NULL THEN SYSUTCDATETIME() ELSE NULL END WHERE MessageId=@id AND RecipientId=@me;", new { id, me = Me.Id });
        if (n == 0) throw AppException.NotFound();
        return Ok(new { ok = true });
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteDraft(int id)
    {
        if (await Db.ExecAsync("DELETE FROM dbo.Messages WHERE Id=@id AND SenderId=@me AND IsDraft=1", new { id, me = Me.Id }) == 0)
            throw AppException.BadRequest("يمكن حذف المسودات فقط؛ الرسائل المرسلة تُحفظ في الأرشيف");
        return Ok(new { ok = true });
    }
}

/// <summary>الإشعارات وعدادات القائمة الجانبية</summary>
public sealed class NotificationsController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List(int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize ?? 30);
        var p = new { me = Me.Id, off = pg.Offset, size = pg.PageSize };
        var total = await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@me", p);
        var items = await Db.RowsAsync("SELECT Id, Text, Link, IsRead, CreatedAt FROM dbo.Notifications WHERE UserId=@me ORDER BY Id DESC OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        return Ok(Page(items, total, pg));
    }

    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        var p = new P { ["me"] = Me.Id };
        var reviewable = Workflow.ReviewableSql(Me, p);
        p["dept"] = Me.DepartmentId ?? -1; p["fac"] = Me.FacultyId ?? -1;
        var planSql = Me.Role switch
        {
            RoleCodes.HOD => "SELECT COUNT(*) FROM dbo.DistributionPlans WHERE Status='PendingHead' AND DepartmentId=@dept",
            RoleCodes.FAU or RoleCodes.FAM => "SELECT COUNT(*) FROM dbo.DistributionPlans WHERE Status='PendingUnit' AND FacultyId=@fac",
            _ => "SELECT 0"
        };
        var row = await Db.RowAsync($@"SELECT
                (SELECT COUNT(*) FROM dbo.Notifications WHERE UserId=@me AND IsRead=0) AS Unread,
                (SELECT COUNT(*) FROM dbo.MessageRecipients x JOIN dbo.Messages m ON m.Id=x.MessageId WHERE x.RecipientId=@me AND x.ReadAt IS NULL AND x.ArchivedAt IS NULL AND m.IsDraft=0 AND m.Kind<>'Note') AS InboxUnread,
                (SELECT COUNT(*) FROM dbo.Reports r WHERE {reviewable}) AS PendingReports,
                ({planSql}) AS PendingPlans", p);
        return Ok(row);
    }

    [HttpPost("{id:long}/read")]
    public async Task<IActionResult> Read(long id)
    {
        await Db.ExecAsync("UPDATE dbo.Notifications SET IsRead=1 WHERE Id=@id AND UserId=@me", new { id, me = Me.Id });
        return Ok(new { ok = true });
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll()
    {
        await Db.ExecAsync("UPDATE dbo.Notifications SET IsRead=1 WHERE UserId=@me AND IsRead=0", new { me = Me.Id });
        return Ok(new { ok = true });
    }
}

public sealed record MeetingBody(string? Title, DateTime? StartsAt, string? Location, List<int>? InviteeIds, List<string>? Agenda);
public sealed record TextBody(string? Text);
public sealed record TaskBody(string? Text, int AssigneeId, DateTime? DueDate);
public sealed record MinutesBody(string? Minutes);

/// <summary>إدارة الاجتماعات: الدعوات، جدول الأعمال، المحاضر، التوصيات، التكليفات والمتابعة</summary>
[Perm("meetings", 1)]
public sealed class MeetingsController : ApiBase
{
    private string VisibleSql(P p)
    {
        p["me"] = Me.Id; p["fac"] = Me.FacultyId ?? -1; p["dept"] = Me.DepartmentId ?? -1;
        var own = "(m.OrganizerId=@me OR EXISTS (SELECT 1 FROM dbo.MeetingInvitees i WHERE i.MeetingId=m.Id AND i.UserId=@me))";
        return Me.Role switch
        {
            RoleCodes.ADM or RoleCodes.UAU or RoleCodes.UAM => "1=1",
            RoleCodes.FAU or RoleCodes.FAM => $"({own} OR m.FacultyId=@fac)",
            RoleCodes.DCO => $"({own} OR m.DepartmentId=@dept)",
            _ => own
        };
    }

    [HttpGet]
    public async Task<IActionResult> List(string? tab)
    {
        var p = new P();
        var w = VisibleSql(p);
        w += tab == "past" ? " AND (m.Status<>'Scheduled' OR m.StartsAt < DATEADD(HOUR,-6,SYSUTCDATETIME()))" : " AND m.Status='Scheduled' AND m.StartsAt >= DATEADD(HOUR,-6,SYSUTCDATETIME())";
        var items = await Db.RowsAsync($@"SELECT TOP 200 m.Id, m.Title, m.MeetingLevel, m.StartsAt, m.Location, m.Status, m.OrganizerId, o.FullName AS OrganizerName,
                (SELECT COUNT(*) FROM dbo.MeetingInvitees i WHERE i.MeetingId=m.Id) AS InviteesCount,
                (SELECT COUNT(*) FROM dbo.MeetingTasks t WHERE t.MeetingId=m.Id AND t.IsDone=0) AS OpenTasks
            FROM dbo.Meetings m JOIN dbo.Users o ON o.Id=m.OrganizerId WHERE {w}
            ORDER BY CASE WHEN @past=1 THEN m.StartsAt END DESC, m.StartsAt", p.With("past", tab == "past"));
        var myTasks = await Db.RowsAsync(@"SELECT t.Id, t.Text, t.DueDate, t.IsDone, m.Id AS MeetingId, m.Title AS MeetingTitle FROM dbo.MeetingTasks t JOIN dbo.Meetings m ON m.Id=t.MeetingId
            WHERE t.AssigneeId=@me AND t.IsDone=0 ORDER BY t.DueDate", new { me = Me.Id });
        return Ok(new { items, myTasks });
    }

    private async Task<Row> LoadAsync(int id)
    {
        var p = new P { ["id"] = id };
        return await Db.RowAsync($"SELECT m.*, o.FullName AS OrganizerName FROM dbo.Meetings m JOIN dbo.Users o ON o.Id=m.OrganizerId WHERE m.Id=@id AND {VisibleSql(p)}", p)
               ?? throw AppException.NotFound("الاجتماع غير موجود");
    }
    private async Task<Row> LoadOwnAsync(int id)
    {
        var m = await LoadAsync(id);
        if (m.Int("OrganizerId") != Me.Id) throw AppException.Forbidden("هذا الإجراء متاح لمنظم الاجتماع فقط");
        return m;
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var m = await LoadAsync(id);
        var invitees = await Db.RowsAsync("SELECT u.Id, u.FullName FROM dbo.MeetingInvitees i JOIN dbo.Users u ON u.Id=i.UserId WHERE i.MeetingId=@id ORDER BY u.FullName", new { id });
        var agenda = await Db.RowsAsync("SELECT Id, OrderNo, Text FROM dbo.MeetingAgendaItems WHERE MeetingId=@id ORDER BY OrderNo", new { id });
        var recs = await Db.RowsAsync("SELECT Id, Text, CreatedAt FROM dbo.MeetingRecommendations WHERE MeetingId=@id ORDER BY Id", new { id });
        var tasks = await Db.RowsAsync("SELECT t.Id, t.Text, t.AssigneeId, u.FullName AS AssigneeName, t.DueDate, t.IsDone, t.DoneAt FROM dbo.MeetingTasks t JOIN dbo.Users u ON u.Id=t.AssigneeId WHERE t.MeetingId=@id ORDER BY t.Id", new { id });
        return Ok(new { meeting = m, invitees, agenda, recommendations = recs, tasks, isOrganizer = m.Int("OrganizerId") == Me.Id });
    }

    [HttpPost, Perm("meetings", 2)]
    public async Task<IActionResult> Create(MeetingBody b)
    {
        var title = Text.Req(b.Title, "عنوان الاجتماع", 300);
        if (b.StartsAt == null) throw AppException.BadRequest("حدد موعد الاجتماع");
        var inv = (b.InviteeIds ?? new()).Distinct().Where(i => i != Me.Id).ToList();
        if (inv.Count == 0) throw AppException.BadRequest("اختر المدعوين");
        var p = new P { ["ids"] = SqlList.Ids(inv) };
        var ok = await Db.ColumnAsync<int>($"SELECT u.Id FROM dbo.Users u WHERE u.Id IN (SELECT CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')) AND {MessagingRules.AllowedSql(Me, p)}", p);
        if (ok.Count != inv.Count) throw AppException.Forbidden("بعض المدعوين خارج نطاقك");
        var level = Me.ScopeKind switch { "uni" => "University", "fac" => "Faculty", _ => "Department" };
        var id = await Db.TxAsync(async tx =>
        {
            var mid = await tx.InsertAsync("INSERT dbo.Meetings(Title,MeetingLevel,FacultyId,DepartmentId,StartsAt,Location,OrganizerId) VALUES (@title,@level,@fac,@dept,@at,@loc,@me)",
                new { title, level, fac = level == "University" ? null : Me.FacultyId, dept = level == "Department" ? Me.DepartmentId : null, at = b.StartsAt.Value, loc = Text.Opt(b.Location, 300), me = Me.Id });
            await tx.ExecAsync("INSERT dbo.MeetingInvitees(MeetingId,UserId) SELECT @mid, CAST(value AS INT) FROM STRING_SPLIT(@ids, ',')", new { mid, ids = SqlList.Ids(inv) });
            var order = 0;
            foreach (var a in (b.Agenda ?? new()).Select(x => x.Trim()).Where(x => x.Length > 0))
                await tx.ExecAsync("INSERT dbo.MeetingAgendaItems(MeetingId,OrderNo,Text) VALUES (@mid,@o,@t)", new { mid, o = ++order, t = a.Length > 500 ? a[..500] : a });
            await Notify.SendAsync(inv, $"دعوة لحضور: {title}", "/meetings", tx);
            await Audit.LogAsync("إنشاء اجتماع", $"{title} ({inv.Count} مدعو)", "Meeting", mid, tx);
            return mid;
        });
        return Ok(new { id });
    }

    [HttpPut("{id:int}/minutes")]
    public async Task<IActionResult> Minutes(int id, MinutesBody b)
    {
        await LoadOwnAsync(id);
        await Db.ExecAsync("UPDATE dbo.Meetings SET Minutes=@m WHERE Id=@id", new { id, m = Text.Opt(b.Minutes, 100000) });
        await Audit.LogAsync("تعديل", "تحديث محضر اجتماع", "Meeting", id);
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/held")]
    public async Task<IActionResult> Held(int id)
    {
        await LoadOwnAsync(id);
        await Db.ExecAsync("UPDATE dbo.Meetings SET Status='Held' WHERE Id=@id", new { id });
        await Audit.LogAsync("تعديل", "تعليم اجتماع كمنعقد", "Meeting", id);
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/cancel")]
    public async Task<IActionResult> Cancel(int id)
    {
        await LoadOwnAsync(id);
        await Db.ExecAsync("UPDATE dbo.Meetings SET Status='Cancelled' WHERE Id=@id", new { id });
        var inv = await Db.ColumnAsync<int>("SELECT UserId FROM dbo.MeetingInvitees WHERE MeetingId=@id", new { id });
        await Notify.SendAsync(inv, "تم إلغاء اجتماع كنت مدعوًا إليه", "/meetings");
        await Audit.LogAsync("تعديل", "إلغاء اجتماع", "Meeting", id);
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/recommendations")]
    public async Task<IActionResult> AddRecommendation(int id, TextBody b)
    {
        await LoadOwnAsync(id);
        await Db.ExecAsync("INSERT dbo.MeetingRecommendations(MeetingId,Text) VALUES (@id,@t)", new { id, t = Text.Req(b.Text, "التوصية", 1000) });
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/tasks")]
    public async Task<IActionResult> AddTask(int id, TaskBody b)
    {
        var m = await LoadOwnAsync(id);
        var text = Text.Req(b.Text, "نص التكليف", 500);
        var isMember = b.AssigneeId == Me.Id || await Db.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.MeetingInvitees WHERE MeetingId=@id AND UserId=@u", new { id, u = b.AssigneeId }) > 0;
        if (!isMember) throw AppException.BadRequest("المسؤول عن التكليف يجب أن يكون من المدعوين");
        await Db.ExecAsync("INSERT dbo.MeetingTasks(MeetingId,Text,AssigneeId,DueDate) VALUES (@id,@text,@u,@due)", new { id, text, u = b.AssigneeId, due = b.DueDate?.Date });
        await Notify.SendAsync(new[] { b.AssigneeId }, $"تكليف جديد من اجتماع «{m.Str("Title")}»: {text}", "/meetings");
        await Audit.LogAsync("إنشاء", $"تكليف: {text}", "Meeting", id);
        return Ok(new { ok = true });
    }

    [HttpPost("tasks/{taskId:int}/toggle")]
    public async Task<IActionResult> ToggleTask(int taskId)
    {
        var n = await Db.ExecAsync(@"UPDATE t SET IsDone = 1 - t.IsDone, DoneAt = CASE WHEN t.IsDone=0 THEN SYSUTCDATETIME() ELSE NULL END
            FROM dbo.MeetingTasks t JOIN dbo.Meetings m ON m.Id=t.MeetingId WHERE t.Id=@taskId AND (t.AssigneeId=@me OR m.OrganizerId=@me)", new { taskId, me = Me.Id });
        if (n == 0) throw AppException.Forbidden("يمكن للمسؤول عن التكليف أو منظم الاجتماع فقط تحديث حالته");
        await Audit.LogAsync("تعديل", "تحديث حالة تكليف", "MeetingTask", taskId);
        return Ok(new { ok = true });
    }
}
