using AppRack.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AppRack.Tests;

/// <summary>There is always a backup of app.db from the last 24 hours, and only the newest few stay.</summary>
public sealed class DatabaseBackupTests : IDisposable
{
    private readonly string dataDirectory = Path.Combine(Path.GetTempPath(), "app-rack-tests", Guid.NewGuid().ToString("N"));
    private readonly ManualTime time = new(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
    private readonly DatabaseBackup backup;

    public DatabaseBackupTests()
    {
        Directory.CreateDirectory(dataDirectory);
        backup = new DatabaseBackup(new AppRackSettings { DataDirectory = dataDirectory }, time);
    }

    [Fact]
    public void FirstCheckCopiesTheDatabase()
    {
        CreateDatabase("hello");

        var path = backup.EnsureRecentBackup();

        Assert.Equal(Path.Combine(dataDirectory, "backup", "app-20261221-100000.db"), path);
        Assert.Equal("hello", ReadValue(path!));
    }

    [Fact]
    public void NewBackupOnlyAfter24Hours()
    {
        CreateDatabase("hello");
        backup.EnsureRecentBackup();

        time.Now += TimeSpan.FromHours(23);
        Assert.Null(backup.EnsureRecentBackup());

        time.Now += TimeSpan.FromHours(1);
        Assert.NotNull(backup.EnsureRecentBackup());
        Assert.Equal(2, backup.List().Count);
    }

    [Fact]
    public void KeepsOnlyTheNewestBackups()
    {
        CreateDatabase("hello");
        for (var day = 0; day < DatabaseBackup.KeepCount + 3; day++)
        {
            Assert.NotNull(backup.EnsureRecentBackup());
            time.Now += TimeSpan.FromDays(1);
        }

        var backups = backup.List();
        Assert.Equal(DatabaseBackup.KeepCount, backups.Count);
        Assert.Equal(time.Now - TimeSpan.FromDays(1), backups[0].CreatedAt);
        Assert.Equal(time.Now - TimeSpan.FromDays(DatabaseBackup.KeepCount), backups[^1].CreatedAt);
    }

    [Fact]
    public void NoDatabaseNoBackup()
    {
        Assert.Null(backup.EnsureRecentBackup());
        Assert.False(Directory.Exists(backup.BackupDirectory));
    }

    [Fact]
    public void OtherFilesInTheBackupFolderAreLeftAlone()
    {
        CreateDatabase("hello");
        Directory.CreateDirectory(backup.BackupDirectory);
        var other = Path.Combine(backup.BackupDirectory, "app-before-upgrade.db");
        File.WriteAllText(other, "mine");

        backup.EnsureRecentBackup();

        Assert.True(File.Exists(other));
        Assert.Single(backup.List());
    }

    [Fact]
    public void TheAppRunsTheBackupService()
    {
        using var factory = new Infrastructure.AppRackFactory();
        Assert.Contains(factory.Services.GetServices<IHostedService>(), service => service is DatabaseBackupService);
    }

    private void CreateDatabase(string value)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(dataDirectory, "app.db")};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Items (Value TEXT); INSERT INTO Items VALUES ($value);";
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static string? ReadValue(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Items";
        return command.ExecuteScalar() as string;
    }

    public void Dispose()
    {
        if (Directory.Exists(dataDirectory))
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
