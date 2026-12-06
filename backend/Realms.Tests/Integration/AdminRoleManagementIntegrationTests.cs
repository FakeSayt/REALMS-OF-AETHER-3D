using Npgsql;
using Realms.Infrastructure.Administration;
using Xunit;

namespace Realms.Tests.Integration;

public sealed class AdminRoleManagementIntegrationTests
{
    [Fact]
    public async Task AdminRoleManagementIsAuditedAndProtectsFinalOwner()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var ownerId = await CreateAccountAsync(dataSource);
        var targetId = await CreateAccountAsync(dataSource);

        await using (var connection = await dataSource.OpenConnectionAsync())
        await using (var seed = new NpgsqlCommand(
            "INSERT INTO account_admin_roles(account_id, role) VALUES (@account, 'owner');", connection))
        {
            seed.Parameters.AddWithValue("account", ownerId);
            await seed.ExecuteNonQueryAsync();
        }

        var service = new AdminService(dataSource);
        Assert.True(await service.ChangeRoleAsync(ownerId, targetId, "moderator", true,
            "Grant moderator for integration test"));
        Assert.False(await service.ChangeRoleAsync(ownerId, targetId, "moderator", true,
            "Duplicate moderator grant"));
        Assert.Contains(await service.GetRolesAsync(targetId), role => role.Role == "moderator");

        Assert.True(await service.ChangeRoleAsync(ownerId, targetId, "moderator", false,
            "Revoke moderator after integration test"));
        Assert.False(await service.ChangeRoleAsync(ownerId, targetId, "moderator", false,
            "Duplicate moderator revoke"));

        Assert.True(await service.ChangeRoleAsync(ownerId, targetId, "owner", true,
            "Temporary owner transfer integration test"));
        Assert.True(await service.ChangeRoleAsync(ownerId, targetId, "owner", false,
            "Restore single owner after integration test"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ChangeRoleAsync(ownerId, ownerId, "owner", false,
                "Attempt to remove the final owner"));

        await using var verify = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor
               AND action IN ('admin.role_granted','admin.role_revoked')
               AND target_type = 'account';
            """, verify);
        audit.Parameters.AddWithValue("actor", ownerId);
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
        command.Parameters.AddWithValue("email", $"admin-role-test-{Guid.NewGuid():N}@example.invalid");
        return (Guid)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Test account insert failed."));
    }
}
