using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;

static class DemoAccount
{
    public static async Task CreateAsync(UserManager<Member> users, Db db, Storage storage, string project)
    {
        // Preserve changes to the account and its files across local restarts.
        if (await users.FindByNameAsync("demo") != null) return;

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = new Member { UserName = "demo" };
        if (!(await users.CreateAsync(user, "Demo123!")).Succeeded ||
            !(await users.AddToRoleAsync(user, "User")).Succeeded)
            throw new InvalidOperationException("Не удалось создать тестовую учётную запись.");

        Directory.CreateDirectory(Path.Combine(storage.Folder, user.Id));
        foreach (var path in new[] { "report.pdf", "docs/screenshots/login.png", "docs/screenshots/register.png" })
        {
            var source = Path.Combine(project, path);
            if (!File.Exists(source)) continue;
            await using var stream = File.OpenRead(source);
            var item = new Item
            {
                OwnerId = user.Id,
                Name = Path.GetFileName(path),
                Size = stream.Length,
                MimeType = path.EndsWith(".pdf") ? "application/pdf" : "image/png",
                Sha256 = Convert.ToHexString(await SHA256.HashDataAsync(stream))
            };
            stream.Position = 0;
            await using var output = File.Open(storage.Disk(item), FileMode.CreateNew, FileAccess.Write);
            await stream.CopyToAsync(output);
            db.Items.Add(item);
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
