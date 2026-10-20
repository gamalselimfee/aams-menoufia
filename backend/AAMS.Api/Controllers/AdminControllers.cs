using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Microsoft.AspNetCore.Mvc;

namespace Aams.Api.Controllers;

public sealed record UserBody(string? FullName, string? Email, string? Phone, List<string>? Roles, int? FacultyId, int? DepartmentId, bool? IsActive);

/// <summary>إدارة المستخدمين (FR-001..005)</summary>
[Perm("users", 2)]
public sealed class UsersController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? search, string? role, int? facultyId, string? status, int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize);
        var p = new P { ["off"] = pg.Offset, ["size"] = pg.PageSize };
        var where = new List<string> { "1=1" };
        if (!string.IsNullOrWhiteSpace(search)) { where.Add("(u.FullName LIKE @s OR u.Email LIKE @s)"); p["s"] = Text.Like(search); }
        if (!string.IsNullOrWhiteSpace(role)) { where.Add("EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code=@role)"); p["role"] = role; }
        else if (string.IsNullOrWhiteSpace(search)) where.Add("NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code='STD')");
        if (facultyId != null) { where.Add("u.FacultyId=@fac"); p["fac"] = facultyId; }
        if (status == "active") where.Add("u.IsActive=1"); else if (status == "inactive") where.Add("u.IsActive=0");
        var w = string.Join(" AND ", where);
        var total = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.Users u WHERE {w}", p);
        var items = await Db.RowsAsync($@"SELECT u.Id, u.FullName, u.Email, u.Phone, u.IsActive, u.LastLoginAt, u.CreatedAt, u.FacultyId, u.DepartmentId,
                f.Name AS FacultyName, d.Name AS DepartmentName,
                (SELECT STRING_AGG(r.Code, ',') WITHIN GROUP (ORDER BY r.SortOrder) FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id) AS Roles
            FROM dbo.Users u LEFT JOIN dbo.Faculties f ON f.Id=u.FacultyId LEFT JOIN dbo.Departments d ON d.Id=u.DepartmentId
            WHERE {w} ORDER BY u.FullName OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        var counts = await Db.RowsAsync("SELECT r.Code, COUNT(*) AS N FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId GROUP BY r.Code");
        return Ok(new { items, total, page = pg.Page, pageSize = pg.PageSize, roleCounts = counts });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var u = await Db.RowAsync(@"SELECT u.Id, u.FullName, u.Email, u.Phone, u.IsActive, u.FacultyId, u.DepartmentId, u.LastLoginAt, u.CreatedAt,
              (SELECT STRING_AGG(r.Code, ',') FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id) AS Roles
            FROM dbo.Users u WHERE u.Id=@id", new { id }) ?? throw AppException.NotFound();
        return Ok(u);
    }

    private static void Validate(UserBody b, out string name, out string email, out List<string> roles)
    {
        name = Text.Req(b.FullName, "الاسم", 200);
        email = Text.Req(b.Email, "البريد الإلكتروني", 200).ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) throw AppException.BadRequest("صيغة البريد الإلكتروني غير صحيحة");
        roles = (b.Roles ?? new()).Where(r => RoleCodes.All.Contains(r)).Distinct().ToList();
        if (roles.Count == 0) throw AppException.BadRequest("اختر دورًا واحدًا على الأقل");
        if (roles.Any(r => r is "FAU" or "FAM" or "DCO" or "HOD" or "ADV" or "STD") && b.FacultyId == null) throw AppException.BadRequest("الأدوار المختارة تتطلب تحديد الكلية");
        if (roles.Any(r => r is "DCO" or "HOD" or "ADV" or "STD") && b.DepartmentId == null) throw AppException.BadRequest("الأدوار المختارة تتطلب تحديد القسم");
    }

    private static async Task SaveRolesAsync(DbTx tx, int userId, List<string> roles, int? deptId)
    {
        await tx.ExecAsync("DELETE FROM dbo.UserRoles WHERE UserId=@userId", new { userId });
        await tx.ExecAsync("INSERT dbo.UserRoles(UserId,RoleId) SELECT @userId, Id FROM dbo.Roles WHERE Code IN (SELECT value FROM STRING_SPLIT(@codes, ','))",
            new { userId, codes = string.Join(',', roles) });
        if (roles.Contains("ADV"))
            await tx.ExecAsync(@"IF NOT EXISTS (SELECT 1 FROM dbo.AdvisorProfiles WHERE UserId=@userId)
                INSERT dbo.AdvisorProfiles(UserId,AcademicRank,Specialization,ProgramId,MaxLoad,AssignmentStart,Status)
                SELECT @userId, N'مدرس', d.Name, (SELECT TOP 1 Id FROM dbo.Programs WHERE DepartmentId=d.Id AND IsActive=1),
                       ISNULL((SELECT TRY_CAST(SettingValue AS INT) FROM dbo.SystemSettings WHERE SettingKey='DefaultMaxLoad'),30), CAST(SYSUTCDATETIME() AS DATE), 'Active'
                FROM dbo.Departments d WHERE d.Id=@deptId", new { userId, deptId });
    }

    private async Task CheckDeptAsync(int? fac, int? dept)
    {
        if (dept == null) return;
        var f = await Db.ScalarAsync<int?>("SELECT FacultyId FROM dbo.Departments WHERE Id=@dept", new { dept });
        if (f == null || f != fac) throw AppException.BadRequest("القسم المختار لا يتبع الكلية المختارة");
    }

    [HttpPost]
    public async Task<IActionResult> Create(UserBody b)
    {
        Validate(b, out var name, out var email, out var roles);
        await CheckDeptAsync(b.FacultyId, b.DepartmentId);
        var temp = PasswordHasher.Temporary();
        var id = await Db.TxAsync(async tx =>
        {
            var newId = await tx.InsertAsync(@"INSERT dbo.Users(FullName,Email,Phone,PasswordHash,FacultyId,DepartmentId,IsActive,MustChangePassword)
                VALUES (@name,@email,@phone,@hash,@fac,@dept,@active,1)",
                new { name, email, phone = Text.Opt(b.Phone, 50), hash = PasswordHasher.Hash(temp), fac = b.FacultyId, dept = b.DepartmentId, active = b.IsActive ?? true });
            await SaveRolesAsync(tx, newId, roles, b.DepartmentId);
            await Audit.LogAsync("إنشاء حساب", $"إنشاء حساب {name} ({email}) بالأدوار: {string.Join("، ", roles)}", "User", newId, tx);
            var admins = await tx.ColumnAsync<int>(@"SELECT DISTINCT u.Id FROM dbo.Users u JOIN dbo.UserRoles ur ON ur.UserId=u.Id JOIN dbo.Roles r ON r.Id=ur.RoleId
                WHERE u.IsActive=1 AND (r.Code='ADM' OR (r.Code='FAU' AND u.FacultyId=@fac))", new { fac = b.FacultyId ?? -1 });
            await Notify.SendAsync(admins.Where(a => a != Me.Id), $"تمت إضافة مستخدم جديد: {name}", "/users", tx);   // FR-040
            return newId;
        });
        return Ok(new { id, tempPassword = temp });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UserBody b)
    {
        Validate(b, out var name, out var email, out var roles);
        await CheckDeptAsync(b.FacultyId, b.DepartmentId);
        if (id == Me.Id && (b.IsActive == false || !roles.Contains("ADM"))) throw AppException.BadRequest("لا يمكنك إيقاف حسابك أو سحب دور مدير النظام من نفسك");
        await Db.TxAsync(async tx =>
        {
            var old = await tx.RowAsync("SELECT (SELECT STRING_AGG(r.Code, ',') WITHIN GROUP (ORDER BY r.Code) FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=@id) AS Roles, IsActive FROM dbo.Users WHERE Id=@id", new { id })
                      ?? throw AppException.NotFound();
            var changedAccess = old.Str("Roles") != string.Join(',', roles.OrderBy(r => r, StringComparer.Ordinal)) || old.Bool("IsActive") != (b.IsActive ?? true);
            await tx.ExecAsync($@"UPDATE dbo.Users SET FullName=@name, Email=@email, Phone=@phone, FacultyId=@fac, DepartmentId=@dept, IsActive=@active,
                    UpdatedAt=SYSUTCDATETIME() {(changedAccess ? ", SecurityStamp=NEWID()" : "")} WHERE Id=@id",
                new { id, name, email, phone = Text.Opt(b.Phone, 50), fac = b.FacultyId, dept = b.DepartmentId, active = b.IsActive ?? true });
            await SaveRolesAsync(tx, id, roles, b.DepartmentId);
            await Audit.LogAsync(changedAccess ? "تغيير الصلاحيات" : "تعديل حساب", $"تعديل حساب {name} – الأدوار: {string.Join("، ", roles)}", "User", id, tx);
        });
        Users.Invalidate(id);
        return Ok(new { ok = true });
    }

    [HttpPost("{id:int}/toggle")]
    public async Task<IActionResult> Toggle(int id)
    {
        if (id == Me.Id) throw AppException.BadRequest("لا يمكنك إيقاف حسابك");
        var active = await Db.ScalarAsync<bool?>("UPDATE dbo.Users SET IsActive = 1 - IsActive, SecurityStamp=NEWID(), UpdatedAt=SYSUTCDATETIME() OUTPUT inserted.IsActive WHERE Id=@id", new { id })
                     ?? throw AppException.NotFound();
        Users.Invalidate(id);
        await Audit.LogAsync(active ? "تفعيل حساب" : "إيقاف حساب", $"المستخدم رقم {id}", "User", id);
        return Ok(new { isActive = active });
    }

    [HttpPost("{id:int}/reset-password")]
    public async Task<IActionResult> ResetPassword(int id)
    {
        var temp = PasswordHasher.Temporary();
        var n = await Db.ExecAsync("UPDATE dbo.Users SET PasswordHash=@h, MustChangePassword=1, SecurityStamp=NEWID(), FailedLoginCount=0, LockoutUntil=NULL, UpdatedAt=SYSUTCDATETIME() WHERE Id=@id",
            new { id, h = PasswordHasher.Hash(temp) });
        if (n == 0) throw AppException.NotFound();
        Users.Invalidate(id);
        await Audit.LogAsync("إعادة تعيين كلمة المرور", $"المستخدم رقم {id}", "User", id);
        return Ok(new { tempPassword = temp });
    }
}

public sealed record PermBody(string? Role, string? Permission, int Level);

/// <summary>مصفوفة الصلاحيات (FR-006)</summary>
[Perm("permissions", 2)]
public sealed class PermissionsController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var roles = await Db.RowsAsync("SELECT Code, NameAr FROM dbo.Roles ORDER BY SortOrder");
        var perms = await Db.RowsAsync("SELECT Code, NameAr FROM dbo.Permissions ORDER BY SortOrder");
        return Ok(new { roles, permissions = perms, matrix = await Perms.MatrixAsync() });
    }

    [HttpPut]
    public async Task<IActionResult> Set(PermBody b)
    {
        if (b.Level is < 0 or > 2) throw AppException.BadRequest("مستوى غير صحيح");
        if (b.Role == "ADM" && b.Permission == "permissions" && b.Level < 2) throw AppException.BadRequest("لا يمكن سحب صلاحية إدارة الصلاحيات من مدير النظام");
        var n = await Db.ExecAsync(@"MERGE dbo.RolePermissions AS t
            USING (SELECT r.Id AS RoleId, p.Id AS PermissionId FROM dbo.Roles r CROSS JOIN dbo.Permissions p WHERE r.Code=@role AND p.Code=@perm) AS s
            ON t.RoleId=s.RoleId AND t.PermissionId=s.PermissionId
            WHEN MATCHED THEN UPDATE SET AccessLevel=@lvl
            WHEN NOT MATCHED THEN INSERT (RoleId,PermissionId,AccessLevel) VALUES (s.RoleId,s.PermissionId,@lvl);",
            new { role = b.Role, perm = b.Permission, lvl = (byte)b.Level });
        if (n == 0) throw AppException.BadRequest("الدور أو الوظيفة غير موجودة");
        Perms.Invalidate();
        await Audit.LogAsync("تغيير الصلاحيات", $"{b.Role} / {b.Permission} ← المستوى {b.Level}", "Permission", b.Permission);
        return Ok(new { ok = true });
    }

    [HttpPost("reset")]
    public async Task<IActionResult> Reset()
    {
        await Db.TxAsync(async tx =>
        {
            await tx.ExecAsync("UPDATE dbo.RolePermissions SET AccessLevel=0");
            foreach (var (role, d) in PermissionService.Defaults)
                foreach (var (perm, lvl) in d)
                    await tx.ExecAsync(@"UPDATE rp SET AccessLevel=@lvl FROM dbo.RolePermissions rp JOIN dbo.Roles r ON r.Id=rp.RoleId JOIN dbo.Permissions p ON p.Id=rp.PermissionId
                        WHERE r.Code=@role AND p.Code=@perm", new { role, perm, lvl = (byte)lvl });
            await Audit.LogAsync("تغيير الصلاحيات", "استعادة مصفوفة الصلاحيات الافتراضية", tx: tx);
        });
        Perms.Invalidate();
        return Ok(new { ok = true });
    }
}

public sealed record FacultyBody(string? Code, string? Name, bool? IsActive);
public sealed record DepartmentBody(int? FacultyId, string? Code, string? Name, int? HeadUserId, int? LevelsCount, List<string>? Programs, bool? IsActive);
public sealed record TermBody(string? Name, DateTime? StartDate, DateTime? EndDate, bool? IsCurrent);

/// <summary>الكليات والأقسام والبرامج والفصول الدراسية</summary>
[Route("api/structure")]
public sealed class StructureController : ApiBase
{
    [HttpGet, Perm("structure", 1)]
    public async Task<IActionResult> Get()
    {
        var faculties = await Db.RowsAsync("SELECT Id, Code, Name, IsActive FROM dbo.Faculties ORDER BY Id");
        var depts = await Db.RowsAsync(@"SELECT d.Id, d.FacultyId, d.Code, d.Name, d.LevelsCount, d.IsActive, d.HeadUserId, h.FullName AS HeadName,
                (SELECT STRING_AGG(p.Name, N'|') FROM dbo.Programs p WHERE p.DepartmentId=d.Id AND p.IsActive=1) AS Programs,
                (SELECT COUNT(*) FROM dbo.AdvisorProfiles ap JOIN dbo.Users u ON u.Id=ap.UserId WHERE u.DepartmentId=d.Id AND ap.Status='Active') AS AdvisorsCount,
                (SELECT COUNT(*) FROM dbo.Students s WHERE s.DepartmentId=d.Id AND s.IsActive=1) AS StudentsCount
            FROM dbo.Departments d LEFT JOIN dbo.Users h ON h.Id=d.HeadUserId ORDER BY d.FacultyId, d.Name");
        var terms = await Db.RowsAsync("SELECT Id, Name, StartDate, EndDate, IsCurrent FROM dbo.AcademicTerms ORDER BY StartDate DESC");
        return Ok(new { faculties, departments = depts, terms });
    }

    [HttpGet("departments/{id:int}/staff"), Perm("structure", 2)]
    public async Task<IActionResult> DeptStaff(int id)
        => Ok(await Db.RowsAsync(@"SELECT u.Id, u.FullName FROM dbo.Users u WHERE u.IsActive=1 AND u.FacultyId=(SELECT FacultyId FROM dbo.Departments WHERE Id=@id)
              AND NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Code='STD') ORDER BY u.FullName", new { id }));

    [HttpPost("faculties"), Perm("structure", 2)]
    public async Task<IActionResult> AddFaculty(FacultyBody b)
    {
        var id = await Db.UseAsync(tx => tx.InsertAsync("INSERT dbo.Faculties(Code,Name) VALUES (@code,@name)",
            new { code = Text.Req(b.Code, "رمز الكلية", 20).ToUpperInvariant(), name = Text.Req(b.Name, "اسم الكلية", 200) }));
        await Db.ExecAsync(@"INSERT dbo.FacultyPlans(FacultyId,TermId,Title,TotalTasks,DoneTasks)
            VALUES (@id,(SELECT TOP 1 Id FROM dbo.AcademicTerms WHERE IsCurrent=1),N'خطة الإرشاد الأكاديمي للعام الجامعي',8,0)", new { id });
        await Audit.LogAsync("إنشاء", $"إضافة كلية: {b.Name}", "Faculty", id);
        return Ok(new { id });
    }

    [HttpPut("faculties/{id:int}"), Perm("structure", 2)]
    public async Task<IActionResult> UpdateFaculty(int id, FacultyBody b)
    {
        await Db.ExecAsync("UPDATE dbo.Faculties SET Code=@code, Name=@name, IsActive=@active WHERE Id=@id",
            new { id, code = Text.Req(b.Code, "رمز الكلية", 20).ToUpperInvariant(), name = Text.Req(b.Name, "اسم الكلية", 200), active = b.IsActive ?? true });
        await Audit.LogAsync("تعديل", $"تعديل كلية: {b.Name}", "Faculty", id);
        return Ok(new { ok = true });
    }

    [HttpPost("departments"), Perm("structure", 2)]
    public async Task<IActionResult> AddDepartment(DepartmentBody b)
    {
        if (b.FacultyId == null) throw AppException.BadRequest("اختر الكلية");
        var name = Text.Req(b.Name, "اسم القسم", 200);
        var id = await Db.TxAsync(async tx =>
        {
            var newId = await tx.InsertAsync("INSERT dbo.Departments(FacultyId,Code,Name,LevelsCount) VALUES (@fac,@code,@name,@lv)",
                new { fac = b.FacultyId, code = Text.Opt(b.Code, 30), name, lv = (byte)Math.Clamp(b.LevelsCount ?? 4, 1, 7) });
            await SyncProgramsAsync(tx, newId, b.Programs, name);
            return newId;
        });
        await Audit.LogAsync("إنشاء", $"إضافة قسم: {name}", "Department", id);
        return Ok(new { id });
    }

    [HttpPut("departments/{id:int}"), Perm("structure", 2)]
    public async Task<IActionResult> UpdateDepartment(int id, DepartmentBody b)
    {
        var name = Text.Req(b.Name, "اسم القسم", 200);
        await Db.TxAsync(async tx =>
        {
            if (b.HeadUserId != null)
            {
                var ok = await tx.ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Users u JOIN dbo.Departments d ON d.FacultyId=u.FacultyId WHERE u.Id=@h AND d.Id=@id", new { h = b.HeadUserId, id });
                if (ok == 0) throw AppException.BadRequest("رئيس القسم يجب أن يكون من أعضاء نفس الكلية");
                // منح دور رئيس القسم تلقائيًا
                await tx.ExecAsync(@"UPDATE dbo.Users SET DepartmentId=ISNULL(DepartmentId,@id) WHERE Id=@h;
                    IF NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id=ur.RoleId WHERE ur.UserId=@h AND r.Code='HOD')
                        INSERT dbo.UserRoles(UserId,RoleId) SELECT @h, Id FROM dbo.Roles WHERE Code='HOD';", new { h = b.HeadUserId, id });
                Users.Invalidate(b.HeadUserId.Value);
            }
            await tx.ExecAsync("UPDATE dbo.Departments SET Code=@code, Name=@name, HeadUserId=@head, LevelsCount=@lv, IsActive=@active WHERE Id=@id",
                new { id, code = Text.Opt(b.Code, 30), name, head = b.HeadUserId, lv = (byte)Math.Clamp(b.LevelsCount ?? 4, 1, 7), active = b.IsActive ?? true });
            await SyncProgramsAsync(tx, id, b.Programs, name);
        });
        await Audit.LogAsync("تعديل", $"تعديل قسم: {name}", "Department", id);
        return Ok(new { ok = true });
    }

    private static async Task SyncProgramsAsync(DbTx tx, int deptId, List<string>? programs, string deptName)
    {
        var list = (programs ?? new()).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
        if (list.Count == 0) list.Add($"برنامج {deptName}");
        var joined = string.Join('\u001F', list);
        await tx.ExecAsync(@"UPDATE dbo.Programs SET IsActive = CASE WHEN Name IN (SELECT value FROM STRING_SPLIT(@names, NCHAR(31))) THEN 1 ELSE 0 END WHERE DepartmentId=@deptId;
            INSERT dbo.Programs(DepartmentId,Name) SELECT @deptId, value FROM STRING_SPLIT(@names, NCHAR(31)) v
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Programs p WHERE p.DepartmentId=@deptId AND p.Name=v.value);", new { deptId, names = joined });
    }

    [HttpPost("terms"), Perm("structure", 2)]
    public async Task<IActionResult> AddTerm(TermBody b)
    {
        if (b.StartDate == null || b.EndDate == null || b.EndDate <= b.StartDate) throw AppException.BadRequest("حدد تاريخي بداية ونهاية صحيحين");
        var name = Text.Req(b.Name, "اسم الفصل", 100);
        await Db.TxAsync(async tx =>
        {
            if (b.IsCurrent == true) await tx.ExecAsync("UPDATE dbo.AcademicTerms SET IsCurrent=0");
            await tx.ExecAsync("INSERT dbo.AcademicTerms(Name,StartDate,EndDate,IsCurrent) VALUES (@name,@s,@e,@c)",
                new { name, s = b.StartDate.Value.Date, e = b.EndDate.Value.Date, c = b.IsCurrent == true });
        });
        await Audit.LogAsync("إنشاء", $"إضافة فصل دراسي: {name}", "Term");
        return Ok(new { ok = true });
    }

    [HttpPost("terms/{id:int}/current"), Perm("structure", 2)]
    public async Task<IActionResult> SetCurrentTerm(int id)
    {
        await Db.TxAsync(async tx =>
        {
            await tx.ExecAsync("UPDATE dbo.AcademicTerms SET IsCurrent=0 WHERE IsCurrent=1");
            if (await tx.ExecAsync("UPDATE dbo.AcademicTerms SET IsCurrent=1 WHERE Id=@id", new { id }) == 0) throw AppException.NotFound();
        });
        await Audit.LogAsync("تعديل", $"تعيين الفصل الحالي رقم {id}", "Term", id);
        return Ok(new { ok = true });
    }
}

/// <summary>سجل التدقيق (FR-045)</summary>
[Perm("audit", 1)]
public sealed class AuditController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? search, string? action, DateTime? from, DateTime? to, int? userId, int? page, int? pageSize)
    {
        var pg = Paged.From(page, pageSize, 500);
        var p = new P { ["off"] = pg.Offset, ["size"] = pg.PageSize };
        var where = new List<string> { "1=1" };
        if (!string.IsNullOrWhiteSpace(search)) { where.Add("(a.Details LIKE @s OR a.UserName LIKE @s OR a.IpAddress LIKE @s)"); p["s"] = Text.Like(search); }
        if (!string.IsNullOrWhiteSpace(action)) { where.Add("a.Action=@action"); p["action"] = action; }
        if (from != null) { where.Add("a.CreatedAt >= @from"); p["from"] = from.Value.Date; }
        if (to != null) { where.Add("a.CreatedAt < @to"); p["to"] = to.Value.Date.AddDays(1); }
        if (userId != null) { where.Add("a.UserId=@uid"); p["uid"] = userId; }
        var w = string.Join(" AND ", where);
        var total = await Db.ScalarAsync<int>($"SELECT COUNT(*) FROM dbo.AuditLogs a WHERE {w}", p);
        var items = await Db.RowsAsync($@"SELECT a.Id, a.UserId, a.UserName, a.ActiveRole, a.Action, a.EntityType, a.EntityId, a.Details, a.IpAddress, a.CreatedAt
            FROM dbo.AuditLogs a WHERE {w} ORDER BY a.Id DESC OFFSET @off ROWS FETCH NEXT @size ROWS ONLY", p);
        return Ok(Page(items, total, pg));
    }

    [HttpGet("actions")]
    public async Task<IActionResult> Actions() => Ok(await Db.ColumnAsync<string>("SELECT DISTINCT Action FROM dbo.AuditLogs ORDER BY Action"));
}
