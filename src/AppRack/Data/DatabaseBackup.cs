using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AppRack.Data;

/// <summary>
/// Copies of app.db in {APP_DATA_DIR}/backup, named app-yyyyMMdd-HHmmss.db (UTC). There is always one from the last
/// <see cref="MaxAge"/>; only the newest <see cref="KeepCount"/> stay.
/// </summary>
public sealed class DatabaseBackup(AppRackSettings settings, TimeProvider time)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    public const int KeepCount = 7;

    private const string Prefix = "app-";
    private const string Extension = ".db";
    private const string TemporaryExtension = ".tmp";
    private const string TimestampFormat = "yyyyMMdd-HHmmss";

    public string BackupDirectory => Path.Combine(settings.DataDirectory, "backup");

    /// <summary>
    /// Makes a backup when there is none younger than <see cref="MaxAge"/> and removes the oldest ones over
    /// <see cref="KeepCount"/>. Returns the path of the new backup, or null when none was needed.
    /// </summary>
    public string? EnsureRecentBackup()
    {
        if (!File.Exists(settings.DatabasePath))
        {
            return null;
        }

        var now = time.GetUtcNow();
        if (List().FirstOrDefault() is { } newest && now - newest.CreatedAt < MaxAge)
        {
            return null;
        }

        Directory.CreateDirectory(BackupDirectory);
        foreach (var leftover in Directory.EnumerateFiles(BackupDirectory, $"{Prefix}*{Extension}{TemporaryExtension}"))
        {
            File.Delete(leftover);
        }

        var path = Path.Combine(BackupDirectory, $"{Prefix}{now.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture)}{Extension}");
        var temporary = path + TemporaryExtension;

        // SQLite's online backup: a consistent copy even while the app writes. Without pooling the files are closed
        // right after, so the copy can be renamed.
        using (var source = new SqliteConnection($"Data Source={settings.DatabasePath};Pooling=False"))
        using (var target = new SqliteConnection($"Data Source={temporary};Pooling=False"))
        {
            source.Open();
            source.BackupDatabase(target);
        }

        // Only a complete copy gets the final name, so a broken one never counts as the latest backup.
        File.Move(temporary, path, overwrite: true);

        foreach (var old in List().Skip(KeepCount))
        {
            File.Delete(old.Path);
        }

        return path;
    }

    /// <summary>Existing backups, newest first. Files with other names are ignored.</summary>
    public IReadOnlyList<(string Path, DateTimeOffset CreatedAt)> List()
    {
        if (!Directory.Exists(BackupDirectory))
        {
            return [];
        }

        var backups = new List<(string Path, DateTimeOffset CreatedAt)>();
        foreach (var path in Directory.EnumerateFiles(BackupDirectory, $"{Prefix}*{Extension}"))
        {
            if (DateTimeOffset.TryParseExact(Path.GetFileNameWithoutExtension(path)[Prefix.Length..], TimestampFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var createdAt))
            {
                backups.Add((path, createdAt));
            }
        }

        return backups.OrderByDescending(backup => backup.CreatedAt).ToList();
    }
}

/// <summary>Checks once an hour (first a minute after start) that a backup from the last 24 hours exists.</summary>
public sealed class DatabaseBackupService(DatabaseBackup backup, TimeProvider time, ILogger<DatabaseBackupService> logger)
    : BackgroundService
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstCheck, time, stoppingToken);
            using var timer = new PeriodicTimer(CheckInterval, time);
            do
            {
                try
                {
                    if (backup.EnsureRecentBackup() is { } path)
                    {
                        logger.LogInformation("Database backup saved to {Path}.", path);
                    }
                }
                catch (Exception exception)
                {
                    // A full disk or a locked file must not stop the app; the next check tries again.
                    logger.LogError(exception, "Database backup failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down.
        }
    }
}
