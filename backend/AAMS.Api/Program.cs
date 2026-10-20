using System.Threading.RateLimiting;
using Aams.Api.Infrastructure;
using Aams.Api.Security;
using Aams.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// ---------- الخدمات ----------
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.Configure<JwtOptions>(cfg.GetSection("Jwt"));
builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<AppClock>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddSingleton<UserCache>();
builder.Services.AddSingleton<PermissionService>();
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<NotificationService>();
builder.Services.AddSingleton<ComplianceService>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AuditService>();

builder.Services.AddAuthentication(TokenAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, TokenAuthHandler>(TokenAuthHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();

builder.Services.AddControllers(o => o.Filters.Add(new AuthorizeFilter()))
    .AddJsonOptions(o => JsonCfg.Configure(o.JsonSerializerOptions));

builder.Services.AddSignalR().AddJsonProtocol(o => JsonCfg.Configure(o.PayloadSerializerOptions));
builder.Services.AddSingleton<IUserIdProvider, NameIdUserIdProvider>();

// حماية تسجيل الدخول من المحاولات المتكررة
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var origins = cfg.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(o => o.AddPolicy("web", p =>
{
    if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear(); o.KnownProxies.Clear();
});

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
    o.MultipartBodyLengthLimit = (cfg.GetValue<long?>("Uploads:MaxSizeMB") ?? 10) * 1024 * 1024 + 64 * 1024);

var app = builder.Build();

// ---------- خط المعالجة ----------
app.UseForwardedHeaders();
app.UseMiddleware<ErrorMiddleware>();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    if (cfg.GetValue("App:ForceHttps", true)) app.UseHttpsRedirection();   // NFR-005
}
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

// واجهة React المبنية تُنشر داخل wwwroot لتعمل المنظومة من موقع واحد
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseCors("web");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications");

// أي مسار غير موجود خارج /api يعيد صفحة React (التوجيه من جهة الواجهة)
app.MapFallback(async ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/hubs"))
    {
        ctx.Response.StatusCode = 404;
        await ctx.Response.WriteAsJsonAsync(new { message = "المسار غير موجود" });
        return;
    }
    var index = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "index.html");
    if (File.Exists(index)) { ctx.Response.ContentType = "text/html; charset=utf-8"; await ctx.Response.SendFileAsync(index); }
    else { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsync("AAMS API is running. Frontend build not found in wwwroot."); }
}).AllowAnonymous();

app.Run();

public sealed class NameIdUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection)
        => connection.User?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
}
