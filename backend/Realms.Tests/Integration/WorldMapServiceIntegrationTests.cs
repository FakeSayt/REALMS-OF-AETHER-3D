using Npgsql;
using Realms.Infrastructure.World;
using Realms.Infrastructure.Military;
using Realms.Infrastructure.Administration;
using Realms.Infrastructure.Chat;
using Realms.Infrastructure.Characters;
using Xunit;

namespace Realms.Tests.Integration;

/// <summary>
/// Runs against the disposable PostgreSQL instance created by backend-ci.yml.
/// The test database must already have all numbered migrations applied.
/// </summary>
public sealed class WorldMapServiceIntegrationTests
{





    [Fact]
    public async Task ChatModeratorCanMuteAndUnmuteAccountWithinRealm()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (moderatorId, moderatorCharacterId, _, realmId) = await CreateCharacterAsync(dataSource);
        var (targetId, targetCharacterId, _, targetRealmId) = await CreateCharacterAsync(dataSource);
        Assert.Equal(realmId, targetRealmId);

        await using (var connection = await dataSource.OpenConnectionAsync())
        await using (var role = new NpgsqlCommand("""
            INSERT INTO account_admin_roles(account_id, role) VALUES (@account, 'moderator'), (@account, 'event_manager');
            """, connection))
        {
            role.Parameters.AddWithValue("account", moderatorId);
            Assert.Equal(2, await role.ExecuteNonQueryAsync());
        }

        var chat = new ChatService(dataSource);
        var notice = await chat.SendAsync(moderatorId, moderatorCharacterId,
            $"/mute {targetId} 30 Integration test moderation mute");
        Assert.NotNull(notice);
        Assert.Equal("system", notice!.MessageType);

        var muted = await Assert.ThrowsAsync<ChatRequestException>(() =>
            chat.SendAsync(targetId, targetCharacterId, "This message should be blocked."));
        Assert.Equal("chat_muted", muted.Code);

        var unmuteNotice = await chat.SendAsync(moderatorId, moderatorCharacterId, $"/unmute {targetId}");
        Assert.NotNull(unmuteNotice);
        var sent = await chat.SendAsync(targetId, targetCharacterId, "Mute has been lifted.");
        Assert.NotNull(sent);
        Assert.Equal("Mute has been lifted.", sent!.Message);

        var announcement = await chat.SendAsync(moderatorId, moderatorCharacterId,
            "/announce Realm event starts now");
        Assert.NotNull(announcement);
        Assert.Equal("world", announcement!.Channel);
        var worldMessages = await chat.GetMessagesAsync(moderatorId, moderatorCharacterId, "world", 0);
        Assert.Contains(worldMessages, message => message.Message == "Realm event starts now"
            && message.SenderName == "Realm Announcement");

        await using var verifyConnection = await dataSource.OpenConnectionAsync();
        await using var muteRow = new NpgsqlCommand("""
            SELECT muted_until <= now() FROM realm_chat_mutes
             WHERE realm_id = @realm AND account_id = @target;
            """, verifyConnection);
        muteRow.Parameters.AddWithValue("realm", realmId);
        muteRow.Parameters.AddWithValue("target", targetId);
        Assert.True((bool)(await muteRow.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Mute row was not retained for audit history.")));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND action IN ('chat.player_muted','chat.player_unmuted')
               AND target_id = @target;
            """, verifyConnection);
        audit.Parameters.AddWithValue("actor", moderatorId);
        audit.Parameters.AddWithValue("target", targetId.ToString());
        await using var auditReader = await audit.ExecuteReaderAsync();
        Assert.True(await auditReader.ReadAsync());
        Assert.Equal(2L, auditReader.GetInt64(0));
    }

    [Fact]
    public async Task AdminTroopGrantUpdatesInventoryAndLedgerExactlyOnce()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);
        const string troopId = "infantry_t1";
        const string key = "integration-admin-troop-grant-001";

        var first = await service.GrantTroopsAsync(accountId, characterId, troopId,
            500, key, "Integration test troop grant");
        var retry = await service.GrantTroopsAsync(accountId, characterId, troopId,
            500, key, "Integration test troop grant");

        Assert.False(first.AlreadyProcessed);
        Assert.True(retry.AlreadyProcessed);
        Assert.Equal(500, first.NewQuantity);
        Assert.Equal(first.NewQuantity, retry.NewQuantity);
        Assert.Equal(500, await ReadCharacterTroopQuantityAsync(dataSource, characterId, troopId));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GrantTroopsAsync(accountId, characterId, troopId,
                501, key, "Integration test troop grant"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var ledger = new NpgsqlCommand("""
            SELECT count(*) FROM troop_transactions
             WHERE character_id = @character_id AND idempotency_key = @key;
            """, connection);
        ledger.Parameters.AddWithValue("character_id", characterId);
        ledger.Parameters.AddWithValue("key", $"admin-troop-grant:{accountId:N}:{characterId:N}:{key}");
        Assert.Equal(1, Convert.ToInt32(await ledger.ExecuteScalarAsync()));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND action = 'player.troops_granted'
               AND target_id = @target;
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("target", characterId.ToString());
        Assert.Equal(1, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    private static async Task<long> ReadCharacterTroopQuantityAsync(
        NpgsqlDataSource dataSource, Guid characterId, string troopId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT quantity FROM character_troops
             WHERE character_id = @character_id AND troop_id = @troop_id;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("troop_id", troopId);
        return (long)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Character troop row is missing."));
    }





    [Fact]
    public async Task AdminGameEventSchedulingHasAuditedStateTransitions()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, _, _, _) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);
        var slug = "event-" + Guid.NewGuid().ToString("N")[..8];
        var startsAt = DateTimeOffset.UtcNow.AddDays(1);
        var endsAt = startsAt.AddDays(2);

        var created = await service.CreateGameEventAsync(accountId, slug, "Integration Event",
            "A scheduled event used by automated tests.", "custom", startsAt, endsAt,
            "Integration test event creation");
        Assert.Equal("draft", created.Status);

        var scheduled = await service.UpdateGameEventAsync(accountId, created.Id, "scheduled",
            startsAt, endsAt, "Integration test event schedule");
        Assert.Equal("scheduled", scheduled.Status);

        var activeStart = DateTimeOffset.UtcNow.AddMinutes(-1);
        var activeEnd = DateTimeOffset.UtcNow.AddHours(1);
        var active = await service.UpdateGameEventAsync(accountId, created.Id, "active",
            activeStart, activeEnd, "Integration test event activation");
        Assert.Equal("active", active.Status);

        var ended = await service.UpdateGameEventAsync(accountId, created.Id, "ended",
            activeStart.AddHours(-2), activeStart.AddHours(-1), "Integration test event completion");
        Assert.Equal("ended", ended.Status);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateGameEventAsync(accountId, created.Id, "active",
                activeStart, activeEnd, "Integration test invalid event transition"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND target_type = 'event'
               AND target_id = @event_id
               AND action IN ('event.created','event.updated');
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("event_id", created.Id.ToString());
        Assert.Equal(4, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task AdminTroopAllocationChangesAreAuditedIdempotentAndRespectHealthyArmy()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var admin = new AdminService(dataSource);
        var runKey = Guid.NewGuid().ToString("N")[..8];
        await admin.GrantTroopsAsync(accountId, characterId, "infantry_t1", 1000,
            $"integration-allocation-fund-{runKey}", "Fund allocation integration test");

        var army = await admin.GetCharacterTroopInventoryAsync(characterId);
        Assert.Contains(army, x => x.TroopId == "infantry_t1" && x.HealthyQuantity == 1000 && x.AvailableQuantity == 1000);

        Guid marchId, garrisonId;
        await using (var connection = await dataSource.OpenConnectionAsync())
        {
            await using var march = new NpgsqlCommand("""
                SELECT id FROM character_marches
                 WHERE character_id = @character AND march_number = 1;
                """, connection);
            march.Parameters.AddWithValue("character", characterId);
            marchId = (Guid)(await march.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("Starter march missing."));

            await using var garrison = new NpgsqlCommand("""
                SELECT id FROM character_garrisons WHERE character_id = @character;
                """, connection);
            garrison.Parameters.AddWithValue("character", characterId);
            garrisonId = (Guid)(await garrison.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("Starter garrison missing."));
        }

        var targets = await admin.GetCharacterTroopAssignmentTargetsAsync(characterId);
        Assert.Contains(targets, x => x.Id == marchId && x.AssignmentType == "march" && x.IsAvailable);
        Assert.Contains(targets, x => x.Id == garrisonId && x.AssignmentType == "garrison" && x.IsAvailable);

        var key = $"integration-admin-allocation-{runKey}";
        var first = await admin.SetTroopAllocationAsync(accountId, characterId, "infantry_t1",
            "march", marchId, 700, key, "Integration allocation assignment");
        var retry = await admin.SetTroopAllocationAsync(accountId, characterId, "infantry_t1",
            "march", marchId, 700, key, "Integration allocation assignment");
        Assert.False(first.AlreadyProcessed);
        Assert.True(retry.AlreadyProcessed);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            admin.SetTroopAllocationAsync(accountId, characterId, "infantry_t1",
                "garrison", garrisonId, 400, $"integration-admin-allocation-over-{runKey}",
                "Reject excess garrison assignment"));

        var cleared = await admin.SetTroopAllocationAsync(accountId, characterId, "infantry_t1",
            "march", marchId, 0, $"integration-admin-allocation-clear-{runKey}", "Clear integration allocation");
        Assert.Equal(0, cleared.Quantity);

        await using var verify = await dataSource.OpenConnectionAsync();
        await using var ledger = new NpgsqlCommand("""
            SELECT count(*) FROM admin_troop_allocation_changes
             WHERE character_id = @character AND troop_id = 'infantry_t1';
            """, verify);
        ledger.Parameters.AddWithValue("character", characterId);
        Assert.Equal(2, Convert.ToInt32(await ledger.ExecuteScalarAsync()));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND action = 'player.troop_allocation_changed'
               AND target_id = @target;
            """, verify);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("target", characterId.ToString());
        Assert.Equal(2, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task AdminRewardBundleGrantAppliesAllLedgersOnceAndRollsBackOnInvalidStack()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var admin = new AdminService(dataSource);
        var runKey = Guid.NewGuid().ToString("N")[..8];
        var foodBefore = await ReadResourceBalanceAsync(dataSource, characterId, "food");
        var shieldBefore = await ReadCharacterItemQuantityAsync(dataSource, characterId, "peace_shield_8h");

        var bundle = await admin.CreateRewardBundleAsync(accountId, $"integration-reward-pack-{runKey}",
            "Integration Reward Pack", "Reward bundle used by database integration tests.",
            new AdminRewardBundleEntryInput[]
            {
                new("resource", "food", null, null, 3000),
                new("item", null, "peace_shield_8h", null, 2),
                new("troop", null, null, "infantry_t1", 150)
            }, "Integration test reward bundle creation");

        var key = $"integration-reward-bundle-grant-{runKey}";
        var first = await admin.GrantRewardBundleAsync(accountId, characterId, bundle.Id, key,
            "Integration test reward bundle grant");
        var retry = await admin.GrantRewardBundleAsync(accountId, characterId, bundle.Id, key,
            "Integration test reward bundle grant");
        Assert.False(first.AlreadyProcessed);
        Assert.True(retry.AlreadyProcessed);
        Assert.Equal(first.GrantId, retry.GrantId);
        Assert.Equal(foodBefore + 3000, await ReadResourceBalanceAsync(dataSource, characterId, "food"));
        Assert.Equal(shieldBefore + 2, await ReadCharacterItemQuantityAsync(dataSource, characterId, "peace_shield_8h"));

        await using (var connection = await dataSource.OpenConnectionAsync())
        {
            await using var troops = new NpgsqlCommand("""
                SELECT quantity FROM character_troops
                 WHERE character_id = @character AND troop_id = 'infantry_t1';
                """, connection);
            troops.Parameters.AddWithValue("character", characterId);
            Assert.Equal(150L, (long)(await troops.ExecuteScalarAsync() ?? 0L));

            await using var grants = new NpgsqlCommand("""
                SELECT count(*) FROM admin_reward_bundle_grants
                 WHERE idempotency_key = @key;
                """, connection);
            grants.Parameters.AddWithValue("key", $"admin-reward-bundle:{accountId:N}:{characterId:N}:{key}");
            Assert.Equal(1, Convert.ToInt32(await grants.ExecuteScalarAsync()));
        }

        var maxStack = await ReadItemMaxStackAsync(dataSource, "peace_shield_8h");
        await using (var connection = await dataSource.OpenConnectionAsync())
        await using (var set = new NpgsqlCommand("""
            UPDATE character_items SET quantity = @quantity
             WHERE character_id = @character AND item_id = 'peace_shield_8h';
            """, connection))
        {
            set.Parameters.AddWithValue("quantity", maxStack - 1);
            set.Parameters.AddWithValue("character", characterId);
            await set.ExecuteNonQueryAsync();
        }

        var invalidBundle = await admin.CreateRewardBundleAsync(accountId, $"integration-invalid-pack-{runKey}",
            "Integration Invalid Pack", "Must fail atomically when an item stack would overflow.",
            new AdminRewardBundleEntryInput[]
            {
                new("resource", "wood", null, null, 5000),
                new("item", null, "peace_shield_8h", null, 2)
            }, "Integration invalid reward bundle creation");
        var woodBefore = await ReadResourceBalanceAsync(dataSource, characterId, "wood");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            admin.GrantRewardBundleAsync(accountId, characterId, invalidBundle.Id,
                $"integration-reward-bundle-rollback-{runKey}", "Test atomic reward bundle rollback"));
        Assert.Equal(woodBefore, await ReadResourceBalanceAsync(dataSource, characterId, "wood"));
    }


    [Fact]
    public async Task AdminGlobalMaintenanceModeIsPersistentAndAudited()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, _, _, _) = await CreateCharacterAsync(dataSource);
        var admin = new AdminService(dataSource);

        var initial = await admin.GetMaintenanceStateAsync();
        Assert.False(initial.Enabled);

        var enabled = await admin.SetMaintenanceStateAsync(accountId, true,
            "The realm is undergoing a scheduled update.", "Integration test enable maintenance");
        Assert.True(enabled.Enabled);
        Assert.Equal(accountId, enabled.UpdatedBy);

        var persisted = await admin.GetMaintenanceStateAsync();
        Assert.True(persisted.Enabled);
        Assert.Equal(enabled.Message, persisted.Message);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            admin.SetMaintenanceStateAsync(accountId, true, "x", "Reject short message"));

        var disabled = await admin.SetMaintenanceStateAsync(accountId, false,
            "The realm is undergoing a scheduled update.", "Integration test disable maintenance");
        Assert.False(disabled.Enabled);
        Assert.False((await admin.GetMaintenanceStateAsync()).Enabled);

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND target_type = 'game' AND target_id = 'global'
               AND action IN ('game.maintenance_enabled','game.maintenance_disabled');
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        Assert.Equal(2, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    public async Task AdminAnalyticsSnapshotReturnsOperationalDatabaseCounts()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await CreateCharacterAsync(dataSource);
        var snapshot = await new AdminService(dataSource).GetAnalyticsSnapshotAsync();

        Assert.True(snapshot.TotalAccounts >= 1);
        Assert.True(snapshot.ActiveAccounts >= 1);
        Assert.True(snapshot.ActiveCharacters >= 1);
        Assert.True(snapshot.OpenRealms >= 1);
        Assert.True(snapshot.ChatMessagesLast24Hours >= 0);
        Assert.True(snapshot.AdminActionsLast24Hours >= 0);
        Assert.NotEqual(default, snapshot.GeneratedAt);
    }

    [Fact]
    public async Task AdminRealmLifecycleProtectsPopulatedAndLastOpenRealms()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, _, _, populatedRealmId) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);
        var slug = "integration-" + Guid.NewGuid().ToString("N")[..8];

        var created = await service.CreateRealmAsync(accountId, slug, "Integration Realm",
            "Integration test realm creation");
        Assert.Equal("planned", created.Status);
        Assert.Equal(0, created.ActiveCharacters);

        var opened = await service.SetRealmStatusAsync(accountId, created.Id, "open",
            "Integration test realm opening");
        Assert.Equal("open", opened.Status);

        var maintenance = await service.SetRealmStatusAsync(accountId, created.Id, "maintenance",
            "Integration test realm maintenance");
        Assert.Equal("maintenance", maintenance.Status);

        var closed = await service.SetRealmStatusAsync(accountId, created.Id, "closed",
            "Integration test empty realm closure");
        Assert.Equal("closed", closed.Status);
        await Assert.ThrowsAsync<CharacterRequestException>(() =>
            new CharacterService(dataSource).CreateCharacterAsync(accountId, slug, "LatePlayer"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetRealmStatusAsync(accountId, created.Id, "open",
                "Integration test cannot reopen closed realm"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetRealmStatusAsync(accountId, populatedRealmId, "maintenance",
                "Integration test cannot take the last open realm offline"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetRealmStatusAsync(accountId, populatedRealmId, "closed",
                "Integration test cannot close populated realm"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND target_type = 'realm'
               AND target_id = @realm_id
               AND action IN ('realm.created','realm.status_changed');
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("realm_id", created.Id.ToString());
        Assert.Equal(4, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task AdminCanEditImmortalAndDragonProgressWithAudit()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);
        var immortalCatalog = await service.GetImmortalCatalogAsync();
        Assert.NotEmpty(immortalCatalog);
        const string immortalGrantKey = "integration-admin-immortal-grant-001";
        var firstImmortalGrant = await service.GrantImmortalAsync(accountId, characterId,
            immortalCatalog[0].Id, immortalGrantKey, "Integration test Immortal grant");
        var retryImmortalGrant = await service.GrantImmortalAsync(accountId, characterId,
            immortalCatalog[0].Id, immortalGrantKey, "Integration test Immortal grant");
        Assert.False(firstImmortalGrant.AlreadyProcessed);
        Assert.True(retryImmortalGrant.AlreadyProcessed);
        Assert.Equal(firstImmortalGrant.ImmortalId, retryImmortalGrant.ImmortalId);

        var immortals = await service.GetCharacterImmortalsAsync(characterId);
        Assert.NotNull(immortals);
        Assert.Contains(immortals!, x => x.Id == firstImmortalGrant.ImmortalId);
        var immortal = immortals!.Single(x => x.Id == firstImmortalGrant.ImmortalId);

        var updatedImmortal = await service.SetImmortalProgressAsync(accountId, characterId,
            immortal.Id, 12, 3, 1234, "Integration test Immortal progression");
        Assert.Equal((short)12, updatedImmortal.Level);
        Assert.Equal((short)3, updatedImmortal.Stars);
        Assert.Equal(1234L, updatedImmortal.Experience);

        const string dragonGrantKey = "integration-admin-dragon-grant-001";
        var firstGrant = await service.GrantDragonAsync(accountId, characterId, "ignar",
            dragonGrantKey, "Integration test Dragon grant");
        var retryGrant = await service.GrantDragonAsync(accountId, characterId, "ignar",
            dragonGrantKey, "Integration test Dragon grant");
        Assert.False(firstGrant.AlreadyProcessed);
        Assert.True(retryGrant.AlreadyProcessed);
        Assert.Equal(firstGrant.DragonId, retryGrant.DragonId);
        Guid dragonId = firstGrant.DragonId;

        var dragons = await service.GetCharacterDragonsAsync(characterId);
        Assert.NotNull(dragons);
        Assert.Contains(dragons!, x => x.Id == dragonId);
        var updatedDragon = await service.SetDragonProgressAsync(accountId, characterId,
            dragonId, 15, 4, 2345, "Integration test Dragon progression");
        Assert.Equal((short)15, updatedDragon.Level);
        Assert.Equal((short)4, updatedDragon.Stars);
        Assert.Equal(2345L, updatedDragon.Experience);

        await using var verify = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor
               AND action IN ('player.immortal_granted','player.immortal_progress_changed','player.dragon_progress_changed','player.dragon_granted')
               AND target_type IN ('immortal','dragon');
            """, verify);
        audit.Parameters.AddWithValue("actor", accountId);
        Assert.Equal(4, Convert.ToInt32(await audit.ExecuteScalarAsync()));

        await using var grantLedger = new NpgsqlCommand("""
            SELECT count(*) FROM admin_dragon_grants
             WHERE character_id = @character_id AND idempotency_key = @key;
            """, verify);
        grantLedger.Parameters.AddWithValue("character_id", characterId);
        grantLedger.Parameters.AddWithValue("key", $"admin-dragon-grant:{accountId:N}:{characterId:N}:integration-admin-dragon-grant-001");
        Assert.Equal(1, Convert.ToInt32(await grantLedger.ExecuteScalarAsync()));

        await using var immortalLedger = new NpgsqlCommand("""
            SELECT count(*) FROM admin_immortal_grants
             WHERE character_id = @character_id AND idempotency_key = @key;
            """, verify);
        immortalLedger.Parameters.AddWithValue("character_id", characterId);
        immortalLedger.Parameters.AddWithValue("key", $"admin-immortal-grant:{accountId:N}:{characterId:N}:integration-admin-immortal-grant-001");
        Assert.Equal(1, Convert.ToInt32(await immortalLedger.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task AdminCastleLevelOverrideKeepsCastleRowsConsistentAndRejectsUnsafeDowngrade()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);

        var changed = await service.SetCastleLevelAsync(accountId, characterId, 10,
            "Integration test progression adjustment");
        Assert.Equal((short)1, changed.PreviousLevel);
        Assert.Equal((short)10, changed.NewLevel);

        await using (var connection = await dataSource.OpenConnectionAsync())
        {
            await using var seed = new NpgsqlCommand("""
                UPDATE character_buildings SET level = 6
                 WHERE character_id = @character_id AND building_id = 'academy';
                """, connection);
            seed.Parameters.AddWithValue("character_id", characterId);
            Assert.Equal(1, await seed.ExecuteNonQueryAsync());
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetCastleLevelAsync(accountId, characterId, 5,
                "Unsafe downgrade integration test"));

        await using (var connection = await dataSource.OpenConnectionAsync())
        {
            await using var verify = new NpgsqlCommand("""
                SELECT pc.castle_level, b.level
                  FROM player_characters pc
                  JOIN character_buildings b ON b.character_id = pc.id AND b.building_id = 'main_castle'
                 WHERE pc.id = @character_id;
                """, connection);
            verify.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await verify.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal((short)10, reader.GetInt16(0));
            Assert.Equal((short)10, reader.GetInt16(1));
        }
    }



    [Fact]
    public async Task ChatMuteAndUnmuteCommandsAreRoleCheckedAndAudited()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (moderatorId, moderatorCharacterId, _, realmId) = await CreateCharacterAsync(dataSource);
        var (targetId, targetCharacterId, _, targetRealmId) = await CreateCharacterAsync(dataSource);
        Assert.Equal(realmId, targetRealmId);

        await using (var connection = await dataSource.OpenConnectionAsync())
        await using (var role = new NpgsqlCommand("""
            INSERT INTO account_admin_roles(account_id, role) VALUES (@account, 'moderator');
            """, connection))
        {
            role.Parameters.AddWithValue("account", moderatorId);
            await role.ExecuteNonQueryAsync();
        }

        var chat = new ChatService(dataSource);
        await chat.SendAsync(moderatorId, moderatorCharacterId,
            $"/mute {targetId} 15 Integration test moderation");
        var muted = await Assert.ThrowsAsync<ChatRequestException>(() =>
            chat.SendAsync(targetId, targetCharacterId, "This message should be blocked."));
        Assert.Equal("chat_muted", muted.Code);

        await chat.SendAsync(moderatorId, moderatorCharacterId,
            $"/unmute {targetId}");
        var accepted = await chat.SendAsync(targetId, targetCharacterId, "This message should now pass.");
        Assert.NotNull(accepted);
        Assert.Equal("player", accepted!.MessageType);

        await using var auditConnection = await dataSource.OpenConnectionAsync();
        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor
               AND action IN ('chat.player_muted','chat.player_unmuted')
               AND target_id = @target;
            """, auditConnection);
        audit.Parameters.AddWithValue("actor", moderatorId);
        audit.Parameters.AddWithValue("target", targetId.ToString());
        await using var auditReader = await audit.ExecuteReaderAsync();
        Assert.True(await auditReader.ReadAsync());
        Assert.Equal(2L, auditReader.GetInt64(0));
    }

    [Fact]
    public async Task AdminTroopGrantIsAuditedAndIdempotent()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);
        const string key = "integration-admin-troop-grant-001";
        const string troopId = "infantry_t1";
        var before = await ReadCharacterTroopQuantityAsync(dataSource, characterId, troopId);

        var first = await service.GrantTroopsAsync(accountId, characterId, troopId,
            500, key, "Integration test troop grant");
        var retry = await service.GrantTroopsAsync(accountId, characterId, troopId,
            500, key, "Integration test troop grant");

        Assert.False(first.AlreadyProcessed);
        Assert.True(retry.AlreadyProcessed);
        Assert.Equal(before + 500, first.NewQuantity);
        Assert.Equal(first.NewQuantity, retry.NewQuantity);
        Assert.Equal(before + 500, await ReadCharacterTroopQuantityAsync(dataSource, characterId, troopId));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GrantTroopsAsync(accountId, characterId, troopId,
                501, key, "Integration test troop grant"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var ledger = new NpgsqlCommand("""
            SELECT count(*) FROM troop_transactions
             WHERE character_id = @character_id AND idempotency_key = @key;
            """, connection);
        ledger.Parameters.AddWithValue("character_id", characterId);
        ledger.Parameters.AddWithValue("key", $"admin-troop-grant:{accountId:N}:{characterId:N}:{key}");
        Assert.Equal(1, Convert.ToInt32(await ledger.ExecuteScalarAsync()));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND action = 'player.troops_granted'
               AND target_id = @target;
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("target", characterId.ToString());
        Assert.Equal(1, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task AdminCustomItemGrantCreatesInventoryAndIsIdempotent()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new AdminService(dataSource);
        var starterInventoryCount = await CountCharacterItemsAsync(dataSource, characterId);
        Assert.Equal(10, starterInventoryCount);

        const string itemId = "integration_event_token";
        await service.CreateItemDefinitionAsync(accountId, itemId, "Integration Event Token",
            "Temporary item used by the automated integration test.", "misc", 500,
            "Integration test item definition");

        const string key = "integration-admin-item-grant-001";
        var first = await service.GrantItemsAsync(accountId, characterId, itemId,
            12, key, "Integration test item grant");
        var retry = await service.GrantItemsAsync(accountId, characterId, itemId,
            12, key, "Integration test item grant");

        Assert.False(first.AlreadyProcessed);
        Assert.True(retry.AlreadyProcessed);
        Assert.Equal(12, first.NewQuantity);
        Assert.Equal(first.NewQuantity, retry.NewQuantity);
        Assert.Equal(12, await ReadCharacterItemQuantityAsync(dataSource, characterId, itemId));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GrantItemsAsync(accountId, characterId, itemId,
                13, key, "Integration test item grant"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var ledger = new NpgsqlCommand("""
            SELECT count(*) FROM item_transactions
             WHERE character_id = @character_id AND idempotency_key = @key;
            """, connection);
        ledger.Parameters.AddWithValue("character_id", characterId);
        ledger.Parameters.AddWithValue("key", $"admin-item-grant:{accountId:N}:{characterId:N}:{key}");
        Assert.Equal(1, Convert.ToInt32(await ledger.ExecuteScalarAsync()));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND action = 'player.items_granted'
               AND target_id = @target;
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("target", characterId.ToString());
        Assert.Equal(1, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    private static async Task<int> CountCharacterItemsAsync(NpgsqlDataSource dataSource, Guid characterId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM character_items WHERE character_id = @character_id;", connection);
        command.Parameters.AddWithValue("character_id", characterId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }


    private static async Task<long> ReadItemMaxStackAsync(NpgsqlDataSource dataSource, string itemId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT max_stack FROM item_definitions WHERE id = @id;", connection);
        command.Parameters.AddWithValue("id", itemId);
        return (long)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Item definition missing."));
    }

    private static async Task<long> ReadCharacterItemQuantityAsync(
        NpgsqlDataSource dataSource, Guid characterId, string itemId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT quantity FROM character_items
             WHERE character_id = @character_id AND item_id = @item_id;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("item_id", itemId);
        return (long)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Character item row is missing."));
    }

    [Fact]
    public async Task AdminResourceGrantIsAuditedAndIdempotent()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var before = await ReadResourceBalanceAsync(dataSource, characterId, "crystals");
        var service = new AdminService(dataSource);
        const string key = "integration-admin-grant-001";

        var first = await service.GrantResourcesAsync(accountId, characterId, "crystals",
            2500, key, "Integration test grant");
        var retry = await service.GrantResourcesAsync(accountId, characterId, "crystals",
            2500, key, "Integration test grant");

        Assert.False(first.AlreadyProcessed);
        Assert.True(retry.AlreadyProcessed);
        Assert.Equal(before + 2500, first.NewBalance);
        Assert.Equal(first.NewBalance, retry.NewBalance);
        Assert.Equal(before + 2500, await ReadResourceBalanceAsync(dataSource, characterId, "crystals"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GrantResourcesAsync(accountId, characterId, "crystals",
                2501, key, "Integration test grant"));

        await using var connection = await dataSource.OpenConnectionAsync();
        await using var ledger = new NpgsqlCommand("""
            SELECT count(*) FROM resource_transactions
             WHERE character_id = @character_id AND idempotency_key = @key;
            """, connection);
        ledger.Parameters.AddWithValue("character_id", characterId);
        ledger.Parameters.AddWithValue("key", $"admin-grant:{accountId:N}:{characterId:N}:{key}");
        Assert.Equal(1, Convert.ToInt32(await ledger.ExecuteScalarAsync()));

        await using var audit = new NpgsqlCommand("""
            SELECT count(*) FROM admin_audit_log
             WHERE actor_account_id = @actor AND action = 'player.resources_granted'
               AND target_id = @target;
            """, connection);
        audit.Parameters.AddWithValue("actor", accountId);
        audit.Parameters.AddWithValue("target", characterId.ToString());
        Assert.Equal(1, Convert.ToInt32(await audit.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task ImmortalSkillUpgradeSpendsGoldOnceAndIsIdempotent()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        Guid immortalId;
        string skillId;
        await using (var connection = await dataSource.OpenConnectionAsync())
        {
            await using (var fund = new NpgsqlCommand("""
                UPDATE character_resources SET amount = 10000
                 WHERE character_id = @character_id AND resource_type = 'gold';
                """, connection))
            {
                fund.Parameters.AddWithValue("character_id", characterId);
                Assert.Equal(1, await fund.ExecuteNonQueryAsync());
            }
            await using (var seed = new NpgsqlCommand("""
                SELECT ci.id, skill.id
                  FROM character_immortals ci
                  JOIN immortal_definitions definition
                    ON definition.id = ci.immortal_definition_id
                  JOIN immortal_skill_definitions skill
                    ON skill.role = definition.role AND skill.unlock_immortal_level <= ci.level
                 WHERE ci.character_id = @character_id
                 ORDER BY ci.acquired_at, skill.id
                 LIMIT 1;
                """, connection))
            {
                seed.Parameters.AddWithValue("character_id", characterId);
                await using var reader = await seed.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                immortalId = reader.GetGuid(0);
                skillId = reader.GetString(1);
            }
        }

        var service = new ImmortalSkillUpgradeService(dataSource);
        const string key = "integration-immortal-skill-upgrade-008";
        var first = await service.UpgradeSkillAsync(accountId, characterId, immortalId, skillId, key);
        var retry = await service.UpgradeSkillAsync(accountId, characterId, immortalId, skillId, key);

        Assert.Equal((short)0, first.PreviousLevel);
        Assert.Equal((short)1, first.NewLevel);
        Assert.True(retry.AlreadyProcessed);
        Assert.Equal(first.NewLevel, retry.NewLevel);
        Assert.Equal(1, await ReadImmortalSkillLevelAsync(dataSource, characterId, immortalId, skillId));
        Assert.Equal(10000 - first.GoldCost, await ReadResourceBalanceAsync(dataSource, characterId, "gold"));
        Assert.Equal(1, await CountImmortalSkillUpgradeLedgerEntriesAsync(dataSource, characterId, key));
    }

    private static async Task<int> CountImmortalExperienceAwardsAsync(
        NpgsqlDataSource dataSource, Guid reportId, Guid characterId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM immortal_experience_ledger
             WHERE battle_report_id = @report_id AND character_id = @character_id;
            """, connection);
        command.Parameters.AddWithValue("report_id", reportId);
        command.Parameters.AddWithValue("character_id", characterId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<long> SumImmortalExperienceAwardsAsync(
        NpgsqlDataSource dataSource, Guid reportId, Guid characterId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT COALESCE(sum(amount), 0) FROM immortal_experience_ledger
             WHERE battle_report_id = @report_id AND character_id = @character_id;
            """, connection);
        command.Parameters.AddWithValue("report_id", reportId);
        command.Parameters.AddWithValue("character_id", characterId);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<int> ReadImmortalSkillLevelAsync(
        NpgsqlDataSource dataSource, Guid characterId, Guid immortalId, string skillId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT level FROM character_immortal_skills
             WHERE character_id = @character_id AND immortal_id = @immortal_id AND skill_id = @skill_id;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("immortal_id", immortalId);
        command.Parameters.AddWithValue("skill_id", skillId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountImmortalSkillUpgradeLedgerEntriesAsync(
        NpgsqlDataSource dataSource, Guid characterId, string idempotencyKey)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM resource_transactions
             WHERE character_id = @character_id AND reason = 'immortal_skill_upgrade'
               AND idempotency_key = @key;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("key", $"immortal-skill:{characterId:N}:{idempotencyKey}:gold");
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task ImmortalAttackSkillChangesTheServerBattleSnapshot()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, marchId, realmId) = await CreateCharacterAsync(dataSource);
        Guid immortalId;
        string skillId;
        int baseAttack;
        await using (var connection = await dataSource.OpenConnectionAsync())
        {
            await using (var fund = new NpgsqlCommand("""
                UPDATE character_resources SET amount = 10000
                 WHERE character_id = @character_id AND resource_type = 'gold';
                """, connection))
            {
                fund.Parameters.AddWithValue("character_id", characterId);
                Assert.Equal(1, await fund.ExecuteNonQueryAsync());
            }
            await using var selection = new NpgsqlCommand("""
                SELECT ci.id, skill.id, definition.base_attack
                  FROM character_immortals ci
                  JOIN immortal_definitions definition
                    ON definition.id = ci.immortal_definition_id
                  JOIN immortal_skill_definitions skill
                    ON skill.role = definition.role AND skill.unlock_immortal_level <= ci.level
                 WHERE ci.character_id = @character_id
                   AND definition.id = 'darius'
                   AND skill.effect_key = 'attack_pct'
                 LIMIT 1;
                """, connection);
            selection.Parameters.AddWithValue("character_id", characterId);
            await using var reader = await selection.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            immortalId = reader.GetGuid(0);
            skillId = reader.GetString(1);
            baseAttack = reader.GetInt32(2);
        }

        var upgrades = new ImmortalSkillUpgradeService(dataSource);
        await upgrades.UpgradeSkillAsync(accountId, characterId, immortalId, skillId,
            "integration-immortal-combat-skill-009");

        var world = new WorldMapService(dataSource);
        var monsterId = await FindActiveMonsterAsync(dataSource, realmId);
        var journey = await world.DispatchAsync(accountId, characterId, marchId, monsterId,
            "hunt", "integration-immortal-combat-dispatch-010");
        await SetJourneyDueAsync(dataSource, journey.JourneyId);
        Assert.Equal("at_target",
            (await world.ProcessJourneyAsync(accountId, characterId, marchId))?.State);

        var reports = new BattleReportService(dataSource);
        var battles = new MarchBattleService(dataSource, reports, new BattleCasualtyService(dataSource));
        var reportId = await battles.ResolveMonsterAsync(accountId, characterId, marchId, monsterId,
            "integration-immortal-combat-report-011");
        var detail = await reports.GetDetailAsync(accountId, characterId, reportId);
        Assert.NotNull(detail);
        var immortalSnapshot = detail.AttackerSnapshot.GetProperty("immortals")
            .EnumerateArray()
            .Single(unit => unit.GetProperty("id").GetString() == $"immortal:{immortalId}");
        Assert.True(immortalSnapshot.GetProperty("attack").GetInt32() > baseAttack);
    }

    [Fact]
    public async Task ImmortalRosterReturnsOwnedImmortalsAndRoleSkills()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new ImmortalProgressionService(dataSource);

        var roster = await service.GetRosterAsync(accountId, characterId);

        Assert.NotNull(roster);
        Assert.Equal(5, roster.Count);
        Assert.All(roster, immortal =>
        {
            Assert.Equal(1, immortal.Level);
            Assert.Equal(1, immortal.Stars);
            Assert.Equal(2, immortal.Skills.Count);
            Assert.All(immortal.Skills, skill =>
            {
                Assert.Equal(0, skill.Level);
                Assert.Equal(10, skill.MaxLevel);
            });
        });

        Assert.Null(await service.GetRosterAsync(Guid.NewGuid(), characterId));
    }

    [Fact]
    public async Task MarchOverviewReturnsOnlyTheOwnedCharactersFiveMarchSlots()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, _, _) = await CreateCharacterAsync(dataSource);
        var service = new WorldMapService(dataSource);

        var marches = await service.GetMarchesAsync(accountId, characterId);

        Assert.NotNull(marches);
        Assert.Equal(5, marches.Count);
        Assert.Equal(1, marches.Count(march => march.IsUnlocked));
        Assert.Equal("idle", marches.Single(march => march.IsUnlocked).Status);
        Assert.Null(await service.GetMarchesAsync(Guid.NewGuid(), characterId));
        Assert.Null(await service.GetMarchesAsync(accountId, Guid.NewGuid()));
    }

    [Fact]
    public async Task MarchCanDispatchGatherReturnAndRetryWithoutDuplicatingResources()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return; // Local unit-test runs remain self-contained; CI always supplies PostgreSQL.

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, marchId, realmId) = await CreateCharacterAsync(dataSource);
        var service = new WorldMapService(dataSource);
        var targetId = await FindActiveResourceNodeAsync(dataSource, realmId);
        const string key = "integration-gather-roundtrip-001";

        var dispatched = await service.DispatchAsync(
            accountId, characterId, marchId, targetId, "gather", key);
        var retry = await service.DispatchAsync(
            accountId, characterId, marchId, targetId, "gather", key);

        Assert.Equal(dispatched.JourneyId, retry.JourneyId);
        Assert.Equal("outbound", retry.State);

        await SetJourneyDueAsync(dataSource, dispatched.JourneyId);
        var arrived = await service.ProcessJourneyAsync(accountId, characterId, marchId);
        Assert.NotNull(arrived);
        Assert.Equal("at_target", arrived.State);

        var resourceType = await ReadJourneyResourceTypeAsync(dataSource, dispatched.JourneyId);
        var before = await ReadResourceBalanceAsync(dataSource, characterId, resourceType);
        // Competing requests must serialize on the journey/node locks. Both callers
        // receive the same claim, while stock and the resource ledger are updated once.
        var gatherResults = await Task.WhenAll(
            service.GatherAsync(accountId, characterId, marchId),
            service.GatherAsync(accountId, characterId, marchId));
        var firstGather = gatherResults[0];
        var secondGather = gatherResults[1];
        var after = await ReadResourceBalanceAsync(dataSource, characterId, resourceType);

        Assert.Equal(firstGather, secondGather);
        Assert.Equal(5000, firstGather.Amount);
        Assert.Equal(before + firstGather.Amount, after);
        Assert.Equal(1, await CountGatherClaimsAsync(dataSource, dispatched.JourneyId));
        Assert.Equal(1, await CountGatherLedgerEntriesAsync(dataSource, dispatched.JourneyId));

        var returning = await service.ReturnAsync(accountId, characterId, marchId);
        Assert.Equal("returning", returning.State);
        await SetJourneyDueAsync(dataSource, dispatched.JourneyId);
        var completed = await service.ProcessJourneyAsync(accountId, characterId, marchId);

        Assert.NotNull(completed);
        Assert.Equal("completed", completed.State);
        Assert.Equal("idle", await ReadMarchStatusAsync(dataSource, marchId));
    }

    [Fact]
    public async Task PvEMonsterBattlePersistsReportAndAppliesRewardsAtMostOnce()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, marchId, realmId) = await CreateCharacterAsync(dataSource);
        await using (var seedExperience = await dataSource.OpenConnectionAsync())
        await using (var seed = new NpgsqlCommand("""
            UPDATE character_immortals SET experience = 90 WHERE character_id = @character_id;
            """, seedExperience))
        {
            seed.Parameters.AddWithValue("character_id", characterId);
            Assert.Equal(5, await seed.ExecuteNonQueryAsync());
        }
        var monsterId = await FindActiveMonsterAsync(dataSource, realmId);
        var world = new WorldMapService(dataSource);
        var reports = new BattleReportService(dataSource);
        var casualties = new BattleCasualtyService(dataSource);
        var battles = new MarchBattleService(dataSource, reports, casualties);
        const string key = "integration-pve-monster-battle-004";

        var journey = await world.DispatchAsync(
            accountId, characterId, marchId, monsterId, "hunt", "integration-pve-dispatch-004");
        await SetJourneyDueAsync(dataSource, journey.JourneyId);
        var arrived = await world.ProcessJourneyAsync(accountId, characterId, marchId);
        Assert.NotNull(arrived);
        Assert.Equal("at_target", arrived.State);

        // Run identical commands concurrently to exercise the March row lock,
        // report idempotency constraint, casualty marker, and reward claim.
        var resolutions = await Task.WhenAll(
            battles.ResolveMonsterAsync(accountId, characterId, marchId, monsterId, key),
            battles.ResolveMonsterAsync(accountId, characterId, marchId, monsterId, key));
        var reportId = resolutions[0];
        var retryReportId = resolutions[1];

        Assert.Equal(reportId, retryReportId);
        Assert.Equal(1, await CountBattleReportsAsync(dataSource, characterId, key));
        Assert.Equal(1, await CountCasualtyApplicationsAsync(dataSource, reportId, characterId));
        Assert.Equal(1, await CountBattleReportDetailsAsync(dataSource, reportId));

        var winner = await ReadBattleWinnerAsync(dataSource, reportId);
        var rewardClaims = await CountMonsterRewardClaimsAsync(dataSource, reportId);
        Assert.Equal(winner == "attacker" ? 1 : 0, rewardClaims);
        if (winner == "attacker")
            Assert.Equal(3, await CountMonsterRewardLedgerEntriesAsync(dataSource, reportId));
        else
            Assert.Equal(0, await CountMonsterRewardLedgerEntriesAsync(dataSource, reportId));

        Assert.Equal(5, await CountImmortalExperienceAwardsAsync(dataSource, reportId, characterId));
        Assert.Equal(winner == "attacker" ? 375 : 250,
            await SumImmortalExperienceAwardsAsync(dataSource, reportId, characterId));
        var roster = await new ImmortalProgressionService(dataSource).GetRosterAsync(accountId, characterId);
        Assert.NotNull(roster);
        Assert.All(roster, immortal =>
        {
            Assert.Equal(90L + (winner == "attacker" ? 75L : 50L), immortal.Experience);
            Assert.Equal((short)2, immortal.Level);
        });
    }

    [Fact]
    public async Task ConcurrentPvpRetryPersistsOneReportAndAppliesEachSideOnce()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (attackerAccount, attackerCharacter, attackerMarch, realmId) =
            await CreateCharacterAsync(dataSource);
        var (defenderAccount, defenderCharacter, defenderMarch, defenderRealmId) =
            await CreateCharacterAsync(dataSource);
        Assert.Equal(realmId, defenderRealmId);

        var world = new WorldMapService(dataSource);
        var nodeId = await FindActiveResourceNodeAsync(dataSource, realmId);
        var attackerJourney = await world.DispatchAsync(attackerAccount, attackerCharacter,
            attackerMarch, nodeId, "gather", "integration-pvp-attacker-dispatch-005");
        var defenderJourney = await world.DispatchAsync(defenderAccount, defenderCharacter,
            defenderMarch, nodeId, "gather", "integration-pvp-defender-dispatch-006");
        await SetJourneyDueAsync(dataSource, attackerJourney.JourneyId);
        await SetJourneyDueAsync(dataSource, defenderJourney.JourneyId);
        Assert.Equal("at_target",
            (await world.ProcessJourneyAsync(attackerAccount, attackerCharacter, attackerMarch))?.State);
        Assert.Equal("at_target",
            (await world.ProcessJourneyAsync(defenderAccount, defenderCharacter, defenderMarch))?.State);

        var battles = new MarchBattleService(dataSource,
            new BattleReportService(dataSource), new BattleCasualtyService(dataSource));
        const string key = "integration-pvp-same-command-007";
        var results = await Task.WhenAll(
            battles.ResolveAsync(attackerAccount, attackerCharacter, attackerMarch,
                defenderCharacter, defenderMarch, key),
            battles.ResolveAsync(attackerAccount, attackerCharacter, attackerMarch,
                defenderCharacter, defenderMarch, key));

        Assert.Equal(results[0], results[1]);
        Assert.Equal(1, await CountBattleReportsAsync(dataSource, attackerCharacter, key));
        Assert.Equal(1, await CountCasualtyApplicationsAsync(dataSource, results[0], attackerCharacter));
        Assert.Equal(1, await CountCasualtyApplicationsAsync(dataSource, results[0], defenderCharacter));

        var winner = await ReadBattleWinnerAsync(dataSource, results[0]);
        Assert.Equal(5, await CountImmortalExperienceAwardsAsync(dataSource, results[0], attackerCharacter));
        Assert.Equal(5, await CountImmortalExperienceAwardsAsync(dataSource, results[0], defenderCharacter));
        Assert.Equal(winner == "attacker" ? 375 : 250,
            await SumImmortalExperienceAwardsAsync(dataSource, results[0], attackerCharacter));
        Assert.Equal(winner == "defender" ? 375 : 250,
            await SumImmortalExperienceAwardsAsync(dataSource, results[0], defenderCharacter));
    }

    [Fact]
    public async Task MarchCommandRejectsAnIdempotencyKeyReusedForAnotherTarget()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (accountId, characterId, marchId, realmId) = await CreateCharacterAsync(dataSource);
        var service = new WorldMapService(dataSource);
        var targets = await FindTwoActiveResourceNodesAsync(dataSource, realmId);
        const string key = "integration-gather-key-reuse-002";

        await service.DispatchAsync(accountId, characterId, marchId, targets.First,
            "gather", key);

        var exception = await Assert.ThrowsAsync<WorldMapRequestException>(() =>
            service.DispatchAsync(accountId, characterId, marchId, targets.Second,
                "gather", key));

        Assert.Equal("idempotency_key_reused", exception.Code);
    }

    [Fact]
    public async Task MarchCannotBeDispatchedByAnAccountThatDoesNotOwnCharacter()
    {
        var connectionString = Environment.GetEnvironmentVariable("REALMS_TEST_DATABASE");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        var (_, characterId, marchId, realmId) = await CreateCharacterAsync(dataSource);
        var service = new WorldMapService(dataSource);
        var targetId = await FindActiveResourceNodeAsync(dataSource, realmId);

        var exception = await Assert.ThrowsAsync<WorldMapRequestException>(() =>
            service.DispatchAsync(Guid.NewGuid(), characterId, marchId,
                targetId, "gather", "integration-wrong-owner-003"));

        Assert.Equal("character_not_found", exception.Code);
    }

    private static async Task<(Guid AccountId, Guid CharacterId, Guid MarchId, Guid RealmId)>
        CreateCharacterAsync(NpgsqlDataSource dataSource)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        Guid accountId;
        await using (var account = new NpgsqlCommand("""
            INSERT INTO accounts (email)
            VALUES (@email)
            RETURNING id;
            """, connection))
        {
            account.Parameters.AddWithValue("email",
                $"world-map-test-{Guid.NewGuid():N}@example.invalid");
            accountId = (Guid)(await account.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("Test account insert failed."));
        }

        Guid characterId;
        Guid realmId;
        await using (var character = new NpgsqlCommand("""
            INSERT INTO player_characters (account_id, realm_id, nickname)
            SELECT @account_id, id, @nickname
              FROM realms WHERE slug = 'aether-001'
            RETURNING id, realm_id;
            """, connection))
        {
            character.Parameters.AddWithValue("account_id", accountId);
            character.Parameters.AddWithValue("nickname", "Map" + Guid.NewGuid().ToString("N")[..10]);
            await using var reader = await character.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                throw new InvalidOperationException("Seed realm aether-001 is missing.");
            characterId = reader.GetGuid(0);
            realmId = reader.GetGuid(1);
        }

        Guid marchId;
        await using (var march = new NpgsqlCommand("""
            SELECT id FROM character_marches
             WHERE character_id = @character_id AND march_number = 1;
            """, connection))
        {
            march.Parameters.AddWithValue("character_id", characterId);
            marchId = (Guid)(await march.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("Starter March I was not initialized."));
        }

        return (accountId, characterId, marchId, realmId);
    }

    private static async Task<Guid> FindActiveMonsterAsync(
        NpgsqlDataSource dataSource, Guid realmId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT id FROM world_objects
             WHERE realm_id = @realm_id AND object_type = 'monster'
               AND state = 'active'
             ORDER BY id
             LIMIT 1;
            """, connection);
        command.Parameters.AddWithValue("realm_id", realmId);
        return (Guid)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("No active monster is seeded for the test realm."));
    }

    private static async Task<int> CountBattleReportsAsync(
        NpgsqlDataSource dataSource, Guid characterId, string key)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM battle_reports
             WHERE attacker_character_id = @character_id AND idempotency_key = @key;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("key", key);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountCasualtyApplicationsAsync(
        NpgsqlDataSource dataSource, Guid reportId, Guid characterId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM battle_casualty_applications
             WHERE report_id = @report_id AND character_id = @character_id;
            """, connection);
        command.Parameters.AddWithValue("report_id", reportId);
        command.Parameters.AddWithValue("character_id", characterId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountBattleReportDetailsAsync(
        NpgsqlDataSource dataSource, Guid reportId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM battle_reports WHERE id = @report_id AND jsonb_typeof(round_log) = 'array';",
            connection);
        command.Parameters.AddWithValue("report_id", reportId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<string> ReadBattleWinnerAsync(
        NpgsqlDataSource dataSource, Guid reportId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT winner_side FROM battle_reports WHERE id = @report_id;", connection);
        command.Parameters.AddWithValue("report_id", reportId);
        return (string)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Battle report is missing."));
    }

    private static async Task<int> CountMonsterRewardClaimsAsync(
        NpgsqlDataSource dataSource, Guid reportId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM monster_reward_claims WHERE report_id = @report_id;", connection);
        command.Parameters.AddWithValue("report_id", reportId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountMonsterRewardLedgerEntriesAsync(
        NpgsqlDataSource dataSource, Guid reportId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM resource_transactions
             WHERE reference_id = @report_id AND reason = 'monster_defeat_reward';
            """, connection);
        command.Parameters.AddWithValue("report_id", reportId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<Guid> FindActiveResourceNodeAsync(
        NpgsqlDataSource dataSource, Guid realmId)
    {
        var pair = await FindTwoActiveResourceNodesAsync(dataSource, realmId);
        return pair.First;
    }

    private static async Task<(Guid First, Guid Second)> FindTwoActiveResourceNodesAsync(
        NpgsqlDataSource dataSource, Guid realmId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT id FROM world_objects
             WHERE realm_id = @realm_id AND object_type = 'resource_node'
               AND state = 'active' AND resource_amount > 0
             ORDER BY id
             LIMIT 2;
            """, connection);
        command.Parameters.AddWithValue("realm_id", realmId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("No active resource nodes are seeded for the test realm.");
        var first = reader.GetGuid(0);
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("Two active resource nodes are required for the test.");
        return (first, reader.GetGuid(0));
    }

    private static async Task SetJourneyDueAsync(NpgsqlDataSource dataSource, Guid journeyId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            UPDATE march_journeys
               SET started_at = now() - interval '2 seconds',
                   arrives_at = now() - interval '1 second'
             WHERE id = @journey_id;
            """, connection);
        command.Parameters.AddWithValue("journey_id", journeyId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private static async Task<string> ReadJourneyResourceTypeAsync(
        NpgsqlDataSource dataSource, Guid journeyId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT o.resource_type
              FROM march_journeys j
              JOIN world_objects o ON o.id = j.target_object_id
             WHERE j.id = @journey_id;
            """, connection);
        command.Parameters.AddWithValue("journey_id", journeyId);
        return (string)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Journey resource type is missing."));
    }

    private static async Task<long> ReadResourceBalanceAsync(
        NpgsqlDataSource dataSource, Guid characterId, string resourceType)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT amount FROM character_resources
             WHERE character_id = @character_id AND resource_type = @resource_type;
            """, connection);
        command.Parameters.AddWithValue("character_id", characterId);
        command.Parameters.AddWithValue("resource_type", resourceType);
        return (long)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Resource row is missing."));
    }

    private static async Task<int> CountGatherClaimsAsync(NpgsqlDataSource dataSource, Guid journeyId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM march_gather_claims WHERE journey_id = @journey_id;", connection);
        command.Parameters.AddWithValue("journey_id", journeyId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountGatherLedgerEntriesAsync(
        NpgsqlDataSource dataSource, Guid journeyId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM resource_transactions
             WHERE reference_id = @journey_id AND reason = 'world_gather';
            """, connection);
        command.Parameters.AddWithValue("journey_id", journeyId);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<string> ReadMarchStatusAsync(
        NpgsqlDataSource dataSource, Guid marchId)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT status FROM character_marches WHERE id = @march_id;", connection);
        command.Parameters.AddWithValue("march_id", marchId);
        return (string)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("March row is missing."));
    }
}
