using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aams.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Aams.Api.Security;

public static class RoleCodes
{
    public const string ADM = "ADM", UAU = "UAU", UAM = "UAM", FAU = "FAU", FAM = "FAM", HOD = "HOD", DCO = "DCO", ADV = "ADV", STD = "STD";
    public static readonly string[] All = { ADM, UAU, UAM, FAU, FAM, HOD, DCO, ADV, STD };
    public static bool IsUni(string r) => r is ADM or UAU or UAM;
    public static bool IsFacultyUnit(string r) => r is FAU or FAM;
    public static bool IsCentral(string r) => r is UAU or UAM;
}

/// <summary>تجزئة كلمات المرور بخوارزمية PBKDF2-SHA256 (NFR-004)</summary>
public static class PasswordHasher
{
    private const int Iterations = 100_000, SaltSize = 16, KeySize = 32;
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"PBKDF2-SHA256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }
    public static bool Verify(string password, string stored)
    {
        try
        {
            var parts = stored.Split('$');
            if (parts.Length != 4 || parts[0] != "PBKDF2-SHA256") return false;
            var it = int.Parse(parts[1]);
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, it, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch { return false; }
    }
    public static void EnsurePolicy(string pw)
    {
        if (pw.Length < 8 || !pw.Any(char.IsDigit) || !pw.Any(char.IsLetter))
            throw AppException.BadRequest("كلمة المرور يجب ألا تقل عن 8 أحرف وأن تحتوي على حروف وأرقام");
    }
    public static string Temporary()
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz", digits = "23456789";
        var sb = new StringBuilder("Tmp-");
        for (var i = 0; i < 5; i++) sb.Append(letters[RandomNumberGenerator.GetInt32(letters.Length)]);
        for (var i = 0; i < 3; i++) sb.Append(digits[RandomNumberGenerator.GetInt32(digits.Length)]);
        return sb.ToString();
    }
}

public sealed class JwtOptions
{
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "AAMS";
    public int ExpiryMinutes { get; set; } = 480;
}

/// <summary>إصدار رموز JWT موقعة بـ HMAC-SHA256</summary>
public sealed class TokenService
{
    private readonly JwtOptions _o;
    private readonly byte[] _key;
    public TokenService(IOptions<JwtOptions> o)
    {
        _o = o.Value;
        if (string.IsNullOrWhiteSpace(_o.Key) || _o.Key.Length < 32)
            throw new InvalidOperationException("Jwt:Key يجب أن يكون 32 حرفًا على الأقل في ملف الإعدادات");
        _key = Encoding.UTF8.GetBytes(_o.Key);
    }

    public (string token, DateTime expires) Create(int userId, string role, Guid stamp)
    {
        var now = DateTimeOffset.UtcNow;
        var exp = now.AddMinutes(_o.ExpiryMinutes);
        var header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }));
        var payload = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(), ["role"] = role, ["stamp"] = stamp.ToString("N"),
            ["iss"] = _o.Issuer, ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = exp.ToUnixTimeSeconds(),
            ["jti"] = Guid.NewGuid().ToString("N")
        }));
        var sig = B64(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(header + "." + payload)));
        return ($"{header}.{payload}.{sig}", exp.UtcDateTime);
    }

    public (int userId, string role, string stamp)? Validate(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        var expected = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
        byte[] given;
        try { given = UnB64(parts[2]); } catch { return null; }
        if (!CryptographicOperations.FixedTimeEquals(expected, given)) return null;
        try
        {
            using var doc = JsonDocument.Parse(UnB64(parts[1]));
            var r = doc.RootElement;
            if (r.GetProperty("iss").GetString() != _o.Issuer) return null;
            if (DateTimeOffset.FromUnixTimeSeconds(r.GetProperty("exp").GetInt64()) < DateTimeOffset.UtcNow) return null;
            return (int.Parse(r.GetProperty("sub").GetString()!), r.GetProperty("role").GetString()!, r.GetProperty("stamp").GetString()!);
        }
        catch { return null; }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] UnB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}

/// <summary>بيانات المستخدم المخزنة مؤقتًا للتحقق من كل طلب</summary>
public sealed record UserInfo(int Id, string FullName, string Email, bool IsActive, string Stamp, int? FacultyId, int? DepartmentId, string[] Roles);

public sealed class UserCache
{
    private readonly Db _db; private readonly IMemoryCache _cache;
    public UserCache(Db db, IMemoryCache cache) { _db = db; _cache = cache; }
    public async Task<UserInfo?> GetAsync(int id)
        => await _cache.GetOrCreateAsync($"user:{id}", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            var u = await _db.RowAsync(@"SELECT u.Id, u.FullName, u.Email, u.IsActive, u.SecurityStamp, u.FacultyId, u.DepartmentId,
                    (SELECT STRING_AGG(r.Code, ',') WITHIN GROUP (ORDER BY r.SortOrder) FROM dbo.UserRoles ur JOIN dbo.Roles r ON r.Id = ur.RoleId WHERE ur.UserId = u.Id) AS Roles
                FROM dbo.Users u WHERE u.Id = @id", new { id });
            if (u == null) return null;
            return new UserInfo(u.Int("Id"), u.Str("FullName"), u.Str("Email"), u.Bool("IsActive"),
                ((Guid)u["SecurityStamp"]!).ToString("N"), u.IntN("FacultyId"), u.IntN("DepartmentId"),
                u.Str("Roles").Split(',', StringSplitOptions.RemoveEmptyEntries));
        });
    public void Invalidate(int id) => _cache.Remove($"user:{id}");
}

/// <summary>معالج المصادقة: يتحقق من الرمز، ومن أن الحساب ما زال نشطًا، ومن أن الدور الحالي ما زال مسندًا للمستخدم</summary>
public sealed class TokenAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "AamsToken";
    private readonly TokenService _tokens; private readonly UserCache _users;
    public TokenAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e, TokenService tokens, UserCache users)
        : base(o, l, e) { _tokens = tokens; _users = users; }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? token = null;
        var auth = Request.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = auth[7..].Trim();
        else if (Request.Path.StartsWithSegments("/hubs")) token = Request.Query["access_token"];
        if (string.IsNullOrEmpty(token)) return AuthenticateResult.NoResult();

        var v = _tokens.Validate(token);
        if (v == null) return AuthenticateResult.Fail("invalid token");
        var u = await _users.GetAsync(v.Value.userId);
        if (u == null || !u.IsActive || u.Stamp != v.Value.stamp || !u.Roles.Contains(v.Value.role))
            return AuthenticateResult.Fail("session revoked");

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new(ClaimTypes.Name, u.FullName),
            new(ClaimTypes.Email, u.Email),
            new(ClaimTypes.Role, v.Value.role),
            new("roles", string.Join(',', u.Roles)),
        };
        if (u.FacultyId != null) claims.Add(new Claim("fac", u.FacultyId.Value.ToString()));
        if (u.DepartmentId != null) claims.Add(new Claim("dept", u.DepartmentId.Value.ToString()));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        Response.ContentType = "application/json; charset=utf-8";
        return Response.WriteAsync("{\"message\":\"انتهت الجلسة أو غير مصرح. يرجى تسجيل الدخول مرة أخرى.\"}");
    }
    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 403;
        Response.ContentType = "application/json; charset=utf-8";
        return Response.WriteAsync("{\"message\":\"ليست لديك صلاحية لتنفيذ هذا الإجراء\"}");
    }
}

/// <summary>المستخدم الحالي ونطاق عمله</summary>
public sealed class CurrentUser
{
    public int Id { get; }
    public string Name { get; } = "";
    public string Role { get; } = "";
    public string[] Roles { get; } = Array.Empty<string>();
    public int? FacultyId { get; }
    public int? DepartmentId { get; }
    public bool IsAuthenticated { get; }

    public CurrentUser(IHttpContextAccessor acc)
    {
        var u = acc.HttpContext?.User;
        if (u?.Identity?.IsAuthenticated != true) return;
        IsAuthenticated = true;
        Id = int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
        Name = u.FindFirstValue(ClaimTypes.Name) ?? "";
        Role = u.FindFirstValue(ClaimTypes.Role) ?? "";
        Roles = (u.FindFirstValue("roles") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (int.TryParse(u.FindFirstValue("fac"), out var f)) FacultyId = f;
        if (int.TryParse(u.FindFirstValue("dept"), out var d)) DepartmentId = d;
    }

    /// <summary>uni | fac | dept | adv | none</summary>
    public string ScopeKind => Role switch
    {
        RoleCodes.ADM or RoleCodes.UAU or RoleCodes.UAM => "uni",
        RoleCodes.FAU or RoleCodes.FAM => "fac",
        RoleCodes.DCO or RoleCodes.HOD => "dept",
        RoleCodes.ADV => "adv",
        _ => "none"
    };

    /// <summary>شرط SQL يقصر البيانات على نطاق المستخدم الحالي</summary>
    public string Scope(P p, string? facCol, string? deptCol, string? advCol = null)
    {
        switch (ScopeKind)
        {
            case "uni": return "1=1";
            case "fac": p["scFac"] = FacultyId ?? -1; return facCol != null ? $"{facCol} = @scFac" : "1=0";
            case "dept": p["scDept"] = DepartmentId ?? -1; return deptCol != null ? $"{deptCol} = @scDept" : "1=0";
            case "adv": p["scAdv"] = Id; return advCol != null ? $"{advCol} = @scAdv" : "1=0";
            default: return "1=0";
        }
    }

    public bool InScope(int? facultyId, int? departmentId, int? advisorId = null) => ScopeKind switch
    {
        "uni" => true,
        "fac" => facultyId != null && facultyId == FacultyId,
        "dept" => departmentId != null && departmentId == DepartmentId,
        "adv" => advisorId != null && advisorId == Id,
        _ => false
    };
}
