using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Frakeeper.IntegrationTests;

public sealed class OnlineBackupTests
{
    [Fact]
    public async Task Snapshots_survive_other_connections_opening_and_closing_the_write_ahead_log()
    {
        await using var host = new LibraryHost();
        using var owner = await host.SignIn();
        await using var db = host.OpenDatabase();
        var connectionString = db.Database.GetConnectionString()!;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var changes = Task.Run(async () =>
        {
            var writes = 0;
            while (!stop.IsCancellationRequested)
            {
                // Short sessions exercise WAL recovery as the last open connection closes.
                await using (var connection = new SqliteConnection(connectionString))
                {
                    await connection.OpenAsync();
                    await using var command = connection.CreateCommand();
                    command.CommandText = "UPDATE Settings SET BurstGapSeconds = 5 - BurstGapSeconds WHERE Id = 1;";
                    writes += await command.ExecuteNonQueryAsync();
                }
                await Task.Delay(2);
            }
            return writes;
        });
        const int rounds = 16;
        try
        {
            for (var i = 0; i < rounds; i++)
            {
                using var result = await owner.PostAsJsonAsync("/api/storage/snapshot", new { });
                result.EnsureSuccessStatusCode();
                await host.IdleAsync();
            }
        }
        finally
        {
            await stop.CancelAsync();
            await changes;
        }
        Assert.True(await changes > 0);
        var directory = Path.Combine(host.Home, "state", "snapshots");
        Assert.Empty(Directory.GetFiles(directory, "*.partial"));
        var snapshots = Directory.GetFiles(directory, "*.sqlite");
        Assert.Equal(rounds, snapshots.Length);
        foreach (var snapshot in snapshots)
        {
            var source = new SqliteConnectionStringBuilder { DataSource = snapshot, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            await using var connection = new SqliteConnection(source.ToString());
            await connection.OpenAsync();
            await using var check = connection.CreateCommand();
            check.CommandText = "PRAGMA integrity_check;";
            Assert.Equal("ok", await check.ExecuteScalarAsync());
        }
    }
}
