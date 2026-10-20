using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Aams.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Aams.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public abstract class ApiBase : ControllerBase
{
    protected Db Db => HttpContext.RequestServices.GetRequiredService<Db>();
    protected CurrentUser Me => HttpContext.RequestServices.GetRequiredService<CurrentUser>();
    protected AuditService Audit => HttpContext.RequestServices.GetRequiredService<AuditService>();
    protected NotificationService Notify => HttpContext.RequestServices.GetRequiredService<NotificationService>();
    protected PermissionService Perms => HttpContext.RequestServices.GetRequiredService<PermissionService>();
    protected AppClock Clock => HttpContext.RequestServices.GetRequiredService<AppClock>();
    protected SettingsService Settings => HttpContext.RequestServices.GetRequiredService<SettingsService>();
    protected ComplianceService Compliance => HttpContext.RequestServices.GetRequiredService<ComplianceService>();
    protected UserCache Users => HttpContext.RequestServices.GetRequiredService<UserCache>();

    protected async Task<int> LevelAsync(string perm) => await Perms.LevelAsync(Me.Role, perm);
    protected async Task RequireLevelAsync(string perm, int level)
    {
        if (await LevelAsync(perm) < level) throw AppException.Forbidden();
    }
    protected static object Page<T>(IEnumerable<T> items, int total, Paged pg) => new { items, total, page = pg.Page, pageSize = pg.PageSize };
}

public sealed record NoteBody(string? Note);
public sealed record IdsBody(List<int>? Ids);
