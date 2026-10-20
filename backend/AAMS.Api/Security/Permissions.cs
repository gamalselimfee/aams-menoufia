using Aams.Api.Infrastructure;
using Aams.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Caching.Memory;

namespace Aams.Api.Security;

/// <summary>مصفوفة الصلاحيات (الدور × الوظيفة → المستوى 0/1/2) مع تخزين مؤقت</summary>
public sealed class PermissionService
{
    private readonly Db _db; private readonly IMemoryCache _cache;
    public PermissionService(Db db, IMemoryCache cache) { _db = db; _cache = cache; }

    public static readonly Dictionary<string, Dictionary<string, int>> Defaults = new()
    {
        ["ADM"] = new() { ["dashboard"] = 2, ["users"] = 2, ["permissions"] = 2, ["structure"] = 2, ["advisors"] = 2, ["distribution"] = 2, ["units"] = 2, ["central"] = 2, ["reports"] = 2, ["messages"] = 2, ["meetings"] = 2, ["stats"] = 2, ["audit"] = 2, ["integration"] = 2 },
        ["UAU"] = new() { ["dashboard"] = 2, ["structure"] = 1, ["advisors"] = 2, ["distribution"] = 2, ["units"] = 2, ["central"] = 2, ["reports"] = 2, ["messages"] = 2, ["meetings"] = 2, ["stats"] = 2, ["audit"] = 1 },
        ["UAM"] = new() { ["dashboard"] = 2, ["structure"] = 1, ["advisors"] = 2, ["distribution"] = 2, ["units"] = 2, ["central"] = 2, ["reports"] = 2, ["messages"] = 2, ["meetings"] = 2, ["stats"] = 2 },
        ["FAU"] = new() { ["dashboard"] = 2, ["structure"] = 1, ["advisors"] = 2, ["distribution"] = 2, ["units"] = 2, ["reports"] = 2, ["messages"] = 2, ["meetings"] = 2, ["stats"] = 2 },
        ["FAM"] = new() { ["dashboard"] = 2, ["structure"] = 1, ["advisors"] = 2, ["distribution"] = 2, ["units"] = 2, ["reports"] = 2, ["messages"] = 2, ["meetings"] = 2, ["stats"] = 2 },
        ["HOD"] = new() { ["dashboard"] = 2, ["advisors"] = 1, ["distribution"] = 2, ["reports"] = 1, ["messages"] = 2, ["meetings"] = 1, ["stats"] = 1 },
        ["DCO"] = new() { ["dashboard"] = 2, ["advisors"] = 2, ["distribution"] = 2, ["reports"] = 2, ["messages"] = 2, ["meetings"] = 2, ["stats"] = 2 },
        ["ADV"] = new() { ["dashboard"] = 2, ["advisors"] = 1, ["distribution"] = 1, ["reports"] = 1, ["messages"] = 2, ["meetings"] = 1 },
        ["STD"] = new()
    };

    public async Task<Dictionary<string, Dictionary<string, int>>> MatrixAsync()
        => (await _cache.GetOrCreateAsync("perm-matrix", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            var rows = await _db.RowsAsync(@"SELECT r.Code AS RoleCode, p.Code AS PermCode, rp.AccessLevel
                FROM dbo.RolePermissions rp JOIN dbo.Roles r ON r.Id = rp.RoleId JOIN dbo.Permissions p ON p.Id = rp.PermissionId");
            var m = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                if (!m.TryGetValue(r.Str("RoleCode"), out var d)) m[r.Str("RoleCode")] = d = new(StringComparer.OrdinalIgnoreCase);
                d[r.Str("PermCode")] = r.Int("AccessLevel");
            }
            return m;
        }))!;

    public async Task<int> LevelAsync(string role, string perm)
        => (await MatrixAsync()).TryGetValue(role, out var d) && d.TryGetValue(perm, out var l) ? l : 0;

    public async Task<Dictionary<string, int>> ForRoleAsync(string role)
        => (await MatrixAsync()).TryGetValue(role, out var d) ? new Dictionary<string, int>(d) : new();

    public void Invalidate() => _cache.Remove("perm-matrix");
}

/// <summary>
/// يمنع الوصول للوظائف غير المصرح بها (FR-008) ويسجل المحاولة في سجل التدقيق.
/// مثال: [Perm("reports", 1)]
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class PermAttribute : Attribute, IAsyncActionFilter
{
    public string Permission { get; }
    public int MinLevel { get; }
    public PermAttribute(string permission, int minLevel = 1) { Permission = permission; MinLevel = minLevel; }

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var sp = ctx.HttpContext.RequestServices;
        var user = sp.GetRequiredService<CurrentUser>();
        if (!user.IsAuthenticated) { ctx.Result = new UnauthorizedResult(); return; }
        var level = await sp.GetRequiredService<PermissionService>().LevelAsync(user.Role, Permission);
        if (level < MinLevel)
        {
            await sp.GetRequiredService<AuditService>().LogAsync("محاولة وصول مرفوضة",
                $"{ctx.HttpContext.Request.Method} {ctx.HttpContext.Request.Path} (صلاحية {Permission} مستوى {MinLevel})");
            ctx.Result = new ObjectResult(new { message = "ليست لديك صلاحية لتنفيذ هذا الإجراء" }) { StatusCode = 403 };
            return;
        }
        await next();
    }
}

/// <summary>يقصر الإجراء على أدوار محددة (الدور الحالي)</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RolesOnlyAttribute : Attribute, IAsyncActionFilter
{
    private readonly string[] _roles;
    public RolesOnlyAttribute(params string[] roles) { _roles = roles; }
    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var user = ctx.HttpContext.RequestServices.GetRequiredService<CurrentUser>();
        if (!user.IsAuthenticated || !_roles.Contains(user.Role))
        {
            ctx.Result = new ObjectResult(new { message = "هذا الإجراء غير متاح لدورك الحالي" }) { StatusCode = 403 };
            return;
        }
        await next();
    }
}
