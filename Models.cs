using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

class Member : IdentityUser { public bool Blocked { get; set; } }
class Item
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string OwnerId { get; set; }
    public required string Name { get; set; }
    public required string MimeType { get; set; }
    public required string Sha256 { get; set; }
    public long Size { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    public string? Token { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public int Remaining { get; set; }
}
class Entry
{
    public int Id { get; set; }
    public Guid FileId { get; set; }
    public string? Actor { get; set; }
    public string? Ip { get; set; }
    public required string Action { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}
class Db(DbContextOptions<Db> options) : IdentityDbContext<Member>(options)
{
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Entry> Journal => Set<Entry>();
}
class Storage(string root)
{
    public string Folder => Path.Combine(root, "uploads");
    public string Disk(Item f) => Path.Combine(Folder, f.OwnerId, f.Id.ToString());
    public static bool Valid(string name) => name.Length is > 0 and <= 180 && !name.Any(char.IsControl)
    && !name.Contains('/') && !name.Contains('\\') && !name.Contains("..");
    public static bool Matches(IFormFile file, byte[] header)
    {
        var (mime, hex) = Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ("image/jpeg", "FFD8FF"),
            ".pdf" => ("application/pdf", "255044462D"),
            ".png" => ("image/png", "89504E470D0A1A0A"),
            ".zip" => ("application/zip", "504B0304"),
            _ => ("", "")
        };
        return mime != "" && (file.ContentType == mime || mime == "application/zip" && file.ContentType == "application/x-zip-compressed")
        && file.Length >= hex.Length / 2 && header.AsSpan().StartsWith(Convert.FromHexString(hex));
    }
}
class Cleanup(IServiceScopeFactory scopes, Storage storage, Monitoring monitor, ILogger<Cleanup> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Db>();
                var keep = new HashSet<string>();
                foreach (var f in await db.Items.ToListAsync(ct))
                {
                    var path = storage.Disk(f);
                    if (!File.Exists(path) || f.ExpiresAt <= DateTime.UtcNow)
                    {
                        // Recheck expiration in SQL in case the owner renewed the link.
                        var row = db.Items.Where(x => x.Id == f.Id);
                        if (File.Exists(path)) row = row.Where(x => x.ExpiresAt <= DateTime.UtcNow);
                        if (await row.ExecuteDeleteAsync(ct) > 0) { File.Delete(path); continue; }
                    }
                    keep.Add(path);
                }
                foreach (var path in Directory.EnumerateFiles(storage.Folder, "*", SearchOption.AllDirectories))
                    if (!keep.Contains(path) && File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddHours(-1)
                    && Guid.TryParse(Path.GetFileNameWithoutExtension(path), out _) && Path.GetExtension(path) is "" or ".tmp") File.Delete(path);
                monitor.CleanupFinished(true);
                log.LogInformation("Cleanup completed. Active files: {Count}", keep.Count);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                monitor.CleanupFinished(false);
                log.LogError(e, "Cleanup failed");
            }
            await Task.Delay(TimeSpan.FromHours(1), ct);
        }
    }
}
