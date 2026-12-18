using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using System.Security.Cryptography;
using System.Security.Claims;

var b = WebApplication.CreateBuilder(args);
var demo = b.Environment.IsDevelopment() && b.Configuration.GetValue<bool>("DemoMode");
var root = demo
    ? Path.Combine(b.Environment.ContentRootPath, "demo-data")
    : Path.GetFullPath(b.Configuration["Storage"]!);
var storage = new Storage(root);
Directory.CreateDirectory(storage.Folder);
long limit = b.Configuration.GetValue<int>("MaxMB") * 1048576L;
b.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = limit + 1048576);
b.Services.AddSingleton(storage);
b.Services.AddSingleton<Monitoring>();
b.Services.AddHostedService(sp => sp.GetRequiredService<Monitoring>());
b.Services.AddHostedService<Cleanup>();
b.Services.AddDbContext<Db>(o => o.UseSqlite($"Data Source={root}/share.db"));
b.Services.AddIdentity<Member, IdentityRole>(o => o.Password.RequiredLength = 8)
.AddEntityFrameworkStores<Db>();
b.Services.ConfigureApplicationCookie(o =>
{
    o.ExpireTimeSpan = TimeSpan.FromHours(1);
    o.SlidingExpiration = false;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
});
b.Services.AddAuthorization();
b.Services.AddEndpointsApiExplorer();
b.Services.AddSwaggerGen();
b.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("ip", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "-",
    _ => new FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1) }));
});
var app = b.Build();
using (var scope = app.Services.CreateScope())
{
    var sp = scope.ServiceProvider;
    sp.GetRequiredService<Db>().Database.EnsureCreated();
    var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
    foreach (var role in new[] { "Admin", "User" })
        if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new(role));
    var users = sp.GetRequiredService<UserManager<Member>>();
    if (demo)
        await DemoAccount.CreateAsync(users, sp.GetRequiredService<Db>(), storage, b.Environment.ContentRootPath);
    var adminPassword = b.Configuration["AdminPassword"] ?? (demo ? "Admin123!" : null);
    if (adminPassword != null && await users.FindByNameAsync("admin") == null)
    {
        var admin = new Member { UserName = "admin" };
        if (!(await users.CreateAsync(admin, adminPassword)).Succeeded || !(await users.AddToRoleAsync(admin, "Admin")).Succeeded)
            throw new Exception("Invalid AdminPassword");
    }
}
if (!app.Environment.IsDevelopment())
{
    app.UseHsts(); app.UseHttpsRedirection();
    app.Use(async (c, next) => { if (!c.Request.IsHttps) { c.Response.StatusCode = 400; return; } await next(); });
}
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI();
app.UseRouting();
var monitor = app.Services.GetRequiredService<Monitoring>();
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (!path.StartsWithSegments("/api") || path.StartsWithSegments("/api/admin/monitor"))
    {
        await next();
        return;
    }
    var start = System.Diagnostics.Stopwatch.GetTimestamp();
    var status = 500;
    try
    {
        await next();
        status = context.Response.StatusCode;
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        status = 499;
        throw;
    }
    finally
    {
        monitor.Record(status, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
});
app.UseRateLimiter();
app.UseAuthentication();
app.Use(async (c, next) =>
{
    c.Response.Headers.CacheControl = "no-store";
    c.Response.Headers["X-Content-Type-Options"] = "nosniff";
    if (c.User.Identity!.IsAuthenticated)
    {
        var member = await c.RequestServices.GetRequiredService<UserManager<Member>>().GetUserAsync(c.User);
        if (member is not { Blocked: false })
        {
            await c.RequestServices.GetRequiredService<SignInManager<Member>>().SignOutAsync();
            c.User = new ClaimsPrincipal(new ClaimsIdentity());
        }
    }
    await next();
});
app.UseAuthorization();
var api = app.MapGroup("/api").RequireRateLimiting("ip");
api.MapPost("/auth/register", async (Credentials a, UserManager<Member> users) =>
{
    if (string.Equals(a.Username?.Trim(), "admin", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(a.Password)) return Results.BadRequest();
    var m = new Member { UserName = a.Username?.Trim() };
    var r = await users.CreateAsync(m, a.Password);
    if (!r.Succeeded) return Results.BadRequest("Проверьте логин и пароль. Возможно, логин занят.");
    await users.AddToRoleAsync(m, "User");
    return Results.Ok();
});
api.MapPost("/auth/login", async (Credentials a, SignInManager<Member> sign) =>
{
    var m = await sign.UserManager.FindByNameAsync(a.Username ?? "");
    if (m == null || m.Blocked || !(await sign.PasswordSignInAsync(m, a.Password ?? "", false, true)).Succeeded) return Results.Unauthorized();
    return Results.Ok();
});
api.MapPost("/auth/logout", async (SignInManager<Member> sign) => { await sign.SignOutAsync(); return Results.Ok(); });
api.MapGet("/me", (ClaimsPrincipal p) => new { name = p.Identity!.Name, admin = p.IsInRole("Admin") }).RequireAuthorization();

IQueryable<Item> Visible(Db db, ClaimsPrincipal p) => db.Items.Where(f => p.IsInRole("Admin") || f.OwnerId == p.FindFirstValue(ClaimTypes.NameIdentifier));
void Audit(Db db, HttpContext c, Item f, string action)
{
    var entry = new Entry { FileId = f.Id, Actor = c.User.Identity?.Name ?? "guest", Action = action, Ip = c.Connection.RemoteIpAddress?.ToString() };
    db.Journal.Add(entry);
    db.SaveChanges();
    app.Logger.LogInformation("{Action} {Id} {Actor} {IP}", action, f.Id, entry.Actor, entry.Ip);
}
var files = api.MapGroup("/files").RequireAuthorization();
files.MapGet("", (Db db, ClaimsPrincipal p, string? q, string? sort, int page = 1) =>
{
    var rows = Visible(db, p).Where(f => f.Name.Contains(q ?? ""));
    var ordered = sort switch { "name" => rows.OrderBy(f => f.Name), "size" => rows.OrderByDescending(f => f.Size), _ => rows.OrderByDescending(f => f.UploadedAt) };
    return new { total = rows.Count(), items = ordered.ThenBy(f => f.Id).Skip((Math.Clamp(page, 1, 1000000) - 1) * 10).Take(10).ToList() };
});
files.MapPost("", async Task<IResult> (HttpContext c, Db db, IFormFile file) =>
{
    if (file.Length > limit || !Storage.Valid(file.FileName)) return Results.BadRequest();
    await using var input = file.OpenReadStream();
    byte[] head = new byte[8];
    await input.ReadExactlyAsync(head.AsMemory(0, (int)Math.Min(8, file.Length)));
    if (!Storage.Matches(file, head)) return Results.BadRequest("Недопустимый формат или содержимое");
    input.Position = 0;
    var f = new Item { OwnerId = c.User.FindFirstValue(ClaimTypes.NameIdentifier)!, Name = file.FileName, Size = file.Length, MimeType = file.ContentType, Sha256 = Convert.ToHexString(await SHA256.HashDataAsync(input)) };
    var path = storage.Disk(f);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    input.Position = 0;
    await using (var output = new FileStream(path + ".tmp", FileMode.CreateNew)) await input.CopyToAsync(output, c.RequestAborted);
    File.Move(path + ".tmp", path);
    db.Items.Add(f);
    Audit(db, c, f, "upload");
    return Results.Ok(f);
}).DisableAntiforgery();
files.MapGet("/{id:guid}", (Guid id, Db db, ClaimsPrincipal p) => Visible(db, p).FirstOrDefault(f => f.Id == id) is Item f ? Results.Ok(f) : Results.NotFound());
files.MapPatch("/{id:guid}", (Guid id, Rename a, Db db, ClaimsPrincipal p) =>
{
    var f = Visible(db, p).FirstOrDefault(x => x.Id == id);
    if (f == null) return Results.NotFound();
    if (string.IsNullOrWhiteSpace(a.Name) || !Storage.Valid(a.Name) || Path.GetExtension(f.Name) != Path.GetExtension(a.Name)) return Results.BadRequest("Сохраните расширение");
    f.Name = a.Name; db.SaveChanges(); return Results.Ok(f);
});
files.MapDelete("/{id:guid}", (Guid id, Db db, HttpContext c) =>
{
    var f = Visible(db, c.User).FirstOrDefault(x => x.Id == id);
    if (f == null) return Results.NotFound();
    db.Remove(f); Audit(db, c, f, "delete"); File.Delete(storage.Disk(f)); return Results.Ok();
});
files.MapPost("/{id:guid}/share", (Guid id, Share a, Db db, ClaimsPrincipal p) =>
{
    var f = Visible(db, p).FirstOrDefault(x => x.Id == id);
    if (f == null) return Results.NotFound();
    if (a.Hours is < 1 or > 8760 || a.Downloads is < 1 or > 10000) return Results.BadRequest();
    f.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    f.ExpiresAt = DateTime.UtcNow.AddHours(a.Hours); f.Remaining = a.Downloads;
    db.SaveChanges(); return Results.Ok(new { url = "/share/" + f.Token });
});
files.MapDelete("/{id:guid}/share", (Guid id, Db db, ClaimsPrincipal p) =>
{
    var count = Visible(db, p).Where(x => x.Id == id).ExecuteUpdate(u => u.SetProperty(x => x.Token, (string?)null).SetProperty(x => x.ExpiresAt, (DateTime?)null).SetProperty(x => x.Remaining, 0));
    return count == 1 ? Results.Ok() : Results.NotFound();
});
IResult Download(Item? f, Db db, HttpContext c)
{
    if (f == null || !File.Exists(storage.Disk(f))) return Results.NotFound();
    Audit(db, c, f, "download");
    return Results.File(storage.Disk(f), f.MimeType, f.Name, enableRangeProcessing: true);
}
files.MapGet("/{id:guid}/download", (Guid id, HttpContext c, Db db) => Download(Visible(db, c.User).FirstOrDefault(x => x.Id == id), db, c));
api.MapGet("/share/{token}", (string token, HttpContext c, Db db) =>
{
    var rows = db.Items.Where(f => f.Token == token && f.ExpiresAt > DateTime.UtcNow && f.Remaining > 0 && !db.Users.Any(u => u.Id == f.OwnerId && u.Blocked));
    var f = rows.FirstOrDefault();
    // Atomic reservation prevents parallel requests exceeding the limit.
    if (f == null || rows.ExecuteUpdate(u => u.SetProperty(x => x.Remaining, x => x.Remaining - 1)) != 1) return Results.NotFound();
    return Download(f, db, c);
});
var adminApi = api.MapGroup("/admin").RequireAuthorization(policy => policy.RequireRole("Admin"));
adminApi.MapGet("/monitor", (Db db) => monitor.Snapshot(db));
adminApi.MapGet("/users", (Db db) => db.Users.OrderBy(u => u.UserName).Select(u => new
{
    u.Id, u.UserName, u.Blocked,
    admin = db.UserRoles.Any(r => r.UserId == u.Id && db.Roles.Any(role => role.Id == r.RoleId && role.Name == "Admin")),
    files = db.Items.Count(f => f.OwnerId == u.Id),
    bytes = db.Items.Where(f => f.OwnerId == u.Id).Sum(f => f.Size)
}).ToList());
adminApi.MapGet("/stats", (Db db) => new { users = db.Users.Count(), files = db.Items.Count(), bytes = db.Items.Sum(f => f.Size), downloads = db.Journal.Count(x => x.Action == "download") });
adminApi.MapGet("/journal", (Db db) => db.Journal.OrderByDescending(x => x.Id).Take(100).Select(x => new
{
    x.Id, x.FileId, x.Actor, x.Ip, x.Action, x.At,
    fileName = db.Items.Where(f => f.Id == x.FileId).Select(f => f.Name).FirstOrDefault()
}).ToList());
adminApi.MapPatch("/users/{id}", (string id, Block a, Db db, ClaimsPrincipal p) =>
{
    if (id == p.FindFirstValue(ClaimTypes.NameIdentifier)) return Results.BadRequest();
    return db.Users.Where(x => x.Id == id).ExecuteUpdate(u => u.SetProperty(x => x.Blocked, a.Blocked)) == 1 ? Results.Ok() : Results.NotFound();
});
app.MapFallbackToFile("index.html");
app.Run();
record Credentials(string Username, string Password);
record Rename(string Name);
record Share(int Hours, int Downloads);
record Block(bool Blocked);
