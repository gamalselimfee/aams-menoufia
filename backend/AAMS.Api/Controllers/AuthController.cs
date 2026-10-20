using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Aams.Api.Controllers;

public sealed record LoginBody(string? Email, string? Password);
public sealed record SwitchRoleBody(string? Role);
public sealed record ChangePasswordBody(string? CurrentPassword, string? NewPassword);

public sealed class AuthController : ApiBase
{
    private TokenService Tokens => HttpContext.RequestServices.GetRequiredService<TokenService>();

    /// <summary>تسجيل الدخول (مع قفل الحساب 15 دقيقة بعد 5 محاولات فاشلة)</summary>
    [AllowAnonymous, EnableRateLimiting("login"), HttpPost("login")]
    public async Task<IActionResult> Login(LoginBody b)
    {
        var email = (b.Email ?? "").Trim().ToLowerInvariant();
        var u = await Db.RowAsync("SELECT Id, FullName, PasswordHash, IsActive, FailedLoginCount, LockoutUntil FROM dbo.Users WHERE Email=@email", new { email });
        const string bad = "البريد الإلكتروني أو كلمة المرور غير صحيحة";
        if (u == null)
        {
            await Audit.LogAsync("محاولة دخول فاشلة", $"بريد غير مسجل: {email}");
            throw new AppException(401, bad);
        }
        var id = u.Int("Id");
        if (u.Date("LockoutUntil") is DateTime lu && lu > DateTime.UtcNow)
            throw new AppException(423, "تم إيقاف الدخول مؤقتًا بسبب محاولات فاشلة متكررة. حاول بعد 15 دقيقة أو تواصل مع مدير النظام.");
        if (!u.Bool("IsActive"))
        {
            await Audit.LogAsync("محاولة دخول مرفوضة", "حساب موقوف", userId: id, userName: u.Str("FullName"));
            throw new AppException(403, "هذا الحساب موقوف. تواصل مع مدير النظام لإعادة تفعيله.");
        }
        if (!PasswordHasher.Verify(b.Password ?? "", u.Str("PasswordHash")))
        {
            var fails = u.Int("FailedLoginCount") + 1;
            await Db.ExecAsync("UPDATE dbo.Users SET FailedLoginCount=@fails, LockoutUntil=@lock WHERE Id=@id",
                new { id, fails = fails >= 5 ? 0 : fails, @lock = fails >= 5 ? DateTime.UtcNow.AddMinutes(15) : (DateTime?)null });
            await Audit.LogAsync("محاولة دخول فاشلة", fails >= 5 ? "كلمة مرور خاطئة – تم قفل الحساب 15 دقيقة" : "كلمة مرور خاطئة", userId: id, userName: u.Str("FullName"));
            throw new AppException(401, bad);
        }
        await Db.ExecAsync("UPDATE dbo.Users SET FailedLoginCount=0, LockoutUntil=NULL, LastLoginAt=SYSUTCDATETIME() WHERE Id=@id", new { id });
        Users.Invalidate(id);
        var info = await Users.GetAsync(id) ?? throw new AppException(401, bad);
        if (info.Roles.Length == 0) throw new AppException(403, "لم يتم إسناد أي دور لهذا الحساب. تواصل مع مدير النظام.");
        await Audit.LogAsync("تسجيل دخول", "دخول ناجح إلى المنظومة", userId: id, userName: info.FullName);
        return Ok(await SessionAsync(info, info.Roles[0], issueToken: true));
    }

    [HttpGet("me")]
    public async Task<IActionResult> MeInfo()
    {
        var info = await Users.GetAsync(Me.Id) ?? throw new AppException(401, "انتهت الجلسة");
        return Ok(await SessionAsync(info, Me.Role, issueToken: false));
    }

    [HttpPost("switch-role")]
    public async Task<IActionResult> SwitchRole(SwitchRoleBody b)
    {
        var info = await Users.GetAsync(Me.Id) ?? throw new AppException(401, "انتهت الجلسة");
        if (b.Role == null || !info.Roles.Contains(b.Role)) throw AppException.BadRequest("هذا الدور غير مسند لحسابك");
        await Audit.LogAsync("تبديل الدور", $"التبديل إلى دور {b.Role}");
        return Ok(await SessionAsync(info, b.Role, issueToken: true));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await Audit.LogAsync("تسجيل خروج", "خروج من المنظومة");
        return Ok(new { ok = true });
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordBody b)
    {
        var hash = await Db.ScalarAsync<string>("SELECT PasswordHash FROM dbo.Users WHERE Id=@id", new { id = Me.Id });
        if (hash == null || !PasswordHasher.Verify(b.CurrentPassword ?? "", hash)) throw AppException.BadRequest("كلمة المرور الحالية غير صحيحة");
        var pw = b.NewPassword ?? "";
        PasswordHasher.EnsurePolicy(pw);
        if (PasswordHasher.Verify(pw, hash)) throw AppException.BadRequest("كلمة المرور الجديدة يجب أن تختلف عن الحالية");
        await Db.ExecAsync("UPDATE dbo.Users SET PasswordHash=@h, MustChangePassword=0, SecurityStamp=NEWID(), UpdatedAt=SYSUTCDATETIME() WHERE Id=@id",
            new { h = PasswordHasher.Hash(pw), id = Me.Id });
        Users.Invalidate(Me.Id);
        await Audit.LogAsync("تغيير كلمة المرور", "قام المستخدم بتغيير كلمة المرور", "User", Me.Id);
        var info = await Users.GetAsync(Me.Id) ?? throw new AppException(401, "انتهت الجلسة");
        return Ok(await SessionAsync(info, Me.Role, issueToken: true));
    }

    private async Task<object> SessionAsync(UserInfo info, string role, bool issueToken)
    {
        var u = await Db.RowAsync(@"SELECT u.Id, u.FullName, u.Email, u.Phone, u.FacultyId, u.DepartmentId, u.MustChangePassword, u.LastLoginAt,
                f.Name AS FacultyName, d.Name AS DepartmentName
            FROM dbo.Users u LEFT JOIN dbo.Faculties f ON f.Id=u.FacultyId LEFT JOIN dbo.Departments d ON d.Id=u.DepartmentId WHERE u.Id=@id", new { id = info.Id });
        var roles = await Db.RowsAsync("SELECT Code, NameAr FROM dbo.Roles WHERE Code IN (SELECT value FROM STRING_SPLIT(@c, ',')) ORDER BY SortOrder",
            new { c = string.Join(',', info.Roles) });
        string? token = null; DateTime? expires = null;
        if (issueToken)
        {
            var t = Tokens.Create(info.Id, role, Guid.Parse(info.Stamp));
            token = t.token; expires = t.expires;
        }
        return new
        {
            token, expires,
            user = u, roles, activeRole = role,
            permissions = await Perms.ForRoleAsync(role),
            periods = new { current = Clock.CurrentPeriod, previous = Clock.PreviousPeriod },
            deadlineDay = await Settings.DeadlineDayAsync()
        };
    }
}

public sealed class LookupsController : ApiBase
{
    /// <summary>قوائم مرجعية للنماذج</summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var faculties = await Db.RowsAsync("SELECT Id, Code, Name FROM dbo.Faculties WHERE IsActive=1 ORDER BY Id");
        var departments = await Db.RowsAsync("SELECT Id, FacultyId, Name, LevelsCount FROM dbo.Departments WHERE IsActive=1 ORDER BY FacultyId, Name");
        var programs = await Db.RowsAsync("SELECT Id, DepartmentId, Name FROM dbo.Programs WHERE IsActive=1 ORDER BY Name");
        var roles = await Db.RowsAsync("SELECT Code, NameAr FROM dbo.Roles ORDER BY SortOrder");
        var term = await Db.RowAsync("SELECT TOP 1 Id, Name, StartDate, EndDate FROM dbo.AcademicTerms WHERE IsCurrent=1");
        return Ok(new { faculties, departments, programs, roles, currentTerm = term, reportTypes = Services.Workflow.TypeNames });
    }
}

[AllowAnonymous]
public sealed class HealthController : ApiBase
{
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        string db;
        try { db = await Db.ScalarAsync<int>("SELECT 1") == 1 ? "ok" : "error"; } catch { db = "unreachable"; }
        return Ok(new { status = "ok", db, time = DateTime.UtcNow, version = typeof(HealthController).Assembly.GetName().Version?.ToString() });
    }
}

/// <summary>حساب الطالب في المرحلة الأولى: بياناته ومرشده فقط</summary>
[Route("api/student")]
public sealed class StudentPortalController : ApiBase
{
    [HttpGet("me"), RolesOnly(RoleCodes.STD)]
    public async Task<IActionResult> MyInfo()
    {
        var s = await Db.RowAsync(@"SELECT s.Id, s.StudentCode, s.FullName, s.StudyLevel, s.AccountStatus, f.Name AS FacultyName, d.Name AS DepartmentName,
                a.Id AS AdvisorId, a.FullName AS AdvisorName, a.Email AS AdvisorEmail, ap.AcademicRank, ap.OfficeHours, ap.OfficeLocation
            FROM dbo.Students s JOIN dbo.Faculties f ON f.Id=s.FacultyId JOIN dbo.Departments d ON d.Id=s.DepartmentId
            LEFT JOIN dbo.Users a ON a.Id=s.AdvisorId LEFT JOIN dbo.AdvisorProfiles ap ON ap.UserId=a.Id
            WHERE s.UserId=@id", new { id = Me.Id });
        if (s == null) throw AppException.NotFound("لا يوجد سجل طالب مرتبط بهذا الحساب");
        return Ok(s);
    }
}
