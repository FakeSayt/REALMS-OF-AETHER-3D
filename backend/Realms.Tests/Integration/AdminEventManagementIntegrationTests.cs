using Npgsql;
using Realms.Infrastructure.Administration;
using Xunit;

namespace Realms.Tests.Integration;

public sealed class AdminEventManagementIntegrationTests
{
    [Fact]
    public async Task AdminEventLifecycleIsAuditedAndEnforcesTransitions()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var accountId = await CreateAccountAsync(dataSource);
        var service = new AdminService(dataSource);
        var slug = "integration-" + Guid.NewGuid().ToString("N")[..10];
        var startsAt = DateTimeOffset.UtcNow.AddHours(2);
        var endsAt = startsAt.AddHours(3);

        var created = await service.CreateGameEventAsync(accountId, slug, "Integration Event",
            "Event lifecycle integration test", "custom", startsAt, endsAt,
            "Create integration event");
        Assert.Equal("draft", created.Status);

        var events = await service.GetGameEventsAsync();
        Assert.Contains(events, item => item.Id == created.Id && item.Status == "draft");

        var scheduled = await service.UpdateGameEventAsync(accountId, created.Id,
            "scheduled", startsAt, endsAt, "Schedule integration event");
        Assert.Equal("scheduled", scheduled.Status);

        var activeStart = DateTimeOffset.UtcNow.AddMinutes(-1);
        var activeEnd = activeStart.AddHours(3);
        var active = await service.UpdateGameEventAsync(accountId, created.Id,
            "active", activeStart, activeEnd, "Activate integration event");
        Assert.Equal("active", active.Status);

        var ended = await service.UpdateGameEventAsync(accountId, created.Id,
            "ended", activeStart, activeEnd, "End integration event");
        Assert.Equal("ended", ended.Status);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateGameEventAsync(accountId, created.Id, "active",
                activeStart, activeEnd, "Cannot reactivate ended event"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND target_type = 'event'
               AND target_id = @event_id
               AND action IN ('event.created','event.updated');
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("event_id", created.Id.ToString());
        await using var reader = await audit.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(4L, reader.GetInt64(0));
    }

    private static async Task<Guid> CreateAccountAsync(NpgsqlDataSource dataSource)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            INSERT INTO accounts(email) VALUES (@email) RETURNING id;
            """, connection);
        command.Parameters.AddWithValue("email", $"event-admin-test-{Guid.NewGuid():N}@example.invalid");
        return (Guid)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Test account insert failed."));
    }
}
