using System.Diagnostics;

// Samples belong to this process. A restart clears the history, not the file journal.
sealed class Monitoring(Storage storage, ILogger<Monitoring> logger) : BackgroundService
{
    private record Sample(DateTime At, double Cpu, long Memory, int Requests, int ClientErrors, int ServerErrors, double Milliseconds);
    private record CleanupResult(DateTime At, bool Success);
    private readonly object gate = new();
    private readonly Queue<Sample> history = new();
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private int requests, clientErrors, serverErrors;
    private double milliseconds;
    private volatile CleanupResult? cleanup;

    public void CleanupFinished(bool success) => cleanup = new(DateTime.UtcNow, success);

    public void Record(int status, double duration)
    {
        lock (gate)
        {
            requests++;
            if (status >= 500) serverErrors++;
            else if (status >= 400) clientErrors++;
            milliseconds += duration;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var process = Process.GetCurrentProcess();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var previous = uptime.Elapsed;
        var lastCpu = process.TotalProcessorTime;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                process.Refresh();
                var elapsed = uptime.Elapsed;
                var total = process.TotalProcessorTime;
                var percent = 100 * (total - lastCpu).TotalSeconds /
                    ((elapsed - previous).TotalSeconds * Environment.ProcessorCount);
                previous = elapsed;
                lastCpu = total;
                var memory = process.WorkingSet64;
                lock (gate)
                {
                    history.Enqueue(new(DateTime.UtcNow, Math.Round(Math.Clamp(percent, 0, 100), 3),
                        memory, requests, clientErrors, serverErrors, milliseconds));
                    while (history.Count > 720) history.Dequeue();
                    requests = clientErrors = serverErrors = 0;
                    milliseconds = 0;
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Could not sample process"); }
        }
    }

    public object Snapshot(Db db)
    {
        var now = DateTime.UtcNow;
        Sample[] samples;
        lock (gate) samples = history.ToArray();
        var recent = samples.Where(s => s.At > now.AddMinutes(-5)).ToArray();
        var count = recent.Sum(s => s.Requests);
        var errors = recent.Sum(s => s.ServerErrors);
        var lastCleanup = cleanup;
        long? available = null, capacity = null;
        try
        {
            var drive = new DriveInfo(storage.Folder);
            available = drive.AvailableFreeSpace;
            capacity = drive.TotalSize;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning(ex, "No drive statistics");
        }

        var folderReady = Directory.Exists(storage.Folder);
        var alerts = new List<string>();
        if (!folderReady) alerts.Add("Каталог загрузок недоступен. Проверьте путь к хранилищу.");
        if (capacity is null or <= 0) alerts.Add("Нет данных о свободном месте на диске.");
        else if (available < capacity * 0.1) alerts.Add("Свободно менее 10% диска. Освободите место для загрузок.");
        if (lastCleanup is { Success: false }) alerts.Add("Последняя очистка завершилась ошибкой. Проверьте журнал сервера.");
        if (lastCleanup?.At < now.AddMinutes(-65)) alerts.Add("Очистка не выполнялась более 65 минут.");
        if (errors > 0) alerts.Add($"Ошибки сервера (5xx) за последние 5 минут — {errors}.");
        if (recent.Length >= 12 && recent.TakeLast(12).Average(s => s.Cpu) > 85)
            alerts.Add("Средняя загрузка CPU приложением за минуту выше 85%.");
        if (uptime.Elapsed.TotalSeconds > 15 && (samples.Length == 0 || samples[^1].At < now.AddSeconds(-15)))
            alerts.Add("Нет свежих измерений процесса.");

        var totals = db.Items.GroupBy(f => 1).Select(g => new { files = g.Count(), bytes = g.Sum(f => f.Size) }).SingleOrDefault();
        var links = db.Items.Where(f => f.Token != null && f.Remaining > 0 && f.ExpiresAt > now
            && !db.Users.Any(u => u.Id == f.OwnerId && u.Blocked));
        return new
        {
            now, uptime = (long)uptime.Elapsed.TotalSeconds, available, capacity, folderReady,
            cleanup = lastCleanup, alerts,
            users = db.Users.Count(), blocked = db.Users.Count(u => u.Blocked),
            files = totals?.files ?? 0, bytes = totals?.bytes ?? 0,
            downloads = db.Journal.Count(e => e.Action == "download"),
            dailyDownloads = db.Journal.Count(e => e.Action == "download" && e.At >= now.AddDays(-1)),
            links = links.Count(), expiring = links.Count(f => f.ExpiresAt <= now.AddDays(1)),
            api = new
            {
                count, clientErrors = recent.Sum(s => s.ClientErrors), serverErrors = errors,
                latency = count > 0 ? Math.Round(recent.Sum(s => s.Milliseconds) / count, 1) : (double?)null
            },
            series = samples.Select(s => new { s.At, s.Cpu, s.Memory, s.Requests })
        };
    }
}
