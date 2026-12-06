using System.Text.Json;
using Npgsql;
using Realms.Infrastructure.Administration;

namespace Realms.Infrastructure.Chat;

public sealed record ChatMessage(long Id, string Channel, string SenderName, string Message,
    string MessageType, DateTimeOffset CreatedAt);

public sealed class ChatRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class ChatService(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<ChatMessage>> GetMessagesAsync(Guid accountId, Guid characterId,
        string channel, long afterId, CancellationToken ct = default)
    {
        ValidateChannel(channel);
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var realmId = await GetOwnedRealmAsync(connection, accountId, characterId, ct);
        await using var command = new NpgsqlCommand("""
            SELECT id, channel, sender_name, message, message_type, created_at
              FROM realm_chat_messages
             WHERE realm_id = @realm AND channel = @channel AND id > @after
             ORDER BY id DESC LIMIT 100;
            """, connection);
        command.Parameters.AddWithValue("realm", realmId);
        command.Parameters.AddWithValue("channel", channel);
        command.Parameters.AddWithValue("after", Math.Max(0, afterId));
        var items = new List<ChatMessage>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            items.Add(new ChatMessage(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5)));
        items.Reverse();
        return items;
    }

    public async Task<ChatMessage?> SendAsync(Guid accountId, Guid characterId, string message,
        CancellationToken ct = default)
    {
        var normalized = (message ?? string.Empty).Trim();
        if (normalized.Length is < 1 or > 500)
            throw new ChatRequestException("invalid_message", "Chat message must contain 1-500 characters.");

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var identity = await GetOwnedIdentityAsync(connection, accountId, characterId, ct);
        var isAdmin = await IsAdminAsync(connection, accountId, ct);
        var muteUntil = await GetMuteExpiryAsync(connection, identity.RealmId, accountId, ct);
        if (muteUntil is not null && !normalized.Equals("/help", StringComparison.OrdinalIgnoreCase))
            throw new ChatRequestException("chat_muted", $"You are muted in this realm until {muteUntil.Value:O}.");

        if (normalized.StartsWith('/'))
        {
            if (normalized.Equals("/help", StringComparison.OrdinalIgnoreCase))
                return await InsertAsync(connection, identity.RealmId, "world", null, null,
                    "Aether System", "Commands: /help; /announce <message> (owner/admin/event manager); /mute <accountId> <minutes> <reason> and /unmute <accountId> (owner/admin/moderator).",
                    "system", ct);


            if (normalized.StartsWith("/mute ", StringComparison.OrdinalIgnoreCase))
            {
                if (!await CanModerateAsync(connection, accountId, ct))
                    throw new ChatRequestException("permission_denied", "Only owner, administrator, or moderator can mute players.");
                var parts = normalized.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 4 || !Guid.TryParse(parts[1], out var targetAccountId)
                    || !int.TryParse(parts[2], out var minutes) || minutes is < 1 or > 10080)
                    throw new ChatRequestException("invalid_mute", "Usage: /mute <accountId> <minutes 1-10080> <reason>");
                var reason = parts[3].Trim();
                if (reason.Length is < 5 or > 500)
                    throw new ChatRequestException("invalid_mute", "Mute reason must contain 5-500 characters.");
                if (targetAccountId == accountId)
                    throw new ChatRequestException("invalid_mute", "You cannot mute your own account.");
                if (!await IsCharacterInRealmAsync(connection, identity.RealmId, targetAccountId, ct))
                    throw new ChatRequestException("target_not_in_realm", "Target account has no active character in this realm.");
                if (await IsPrivilegedTargetAsync(connection, targetAccountId, ct))
                    throw new ChatRequestException("permission_denied", "Owner and administrator accounts cannot be muted by chat commands.");

                await using var transaction = await connection.BeginTransactionAsync(ct);
                DateTimeOffset expiresAt;
                await using (var mute = new NpgsqlCommand("""
                    INSERT INTO realm_chat_mutes(realm_id, account_id, muted_by, reason, muted_until)
                    VALUES (@realm, @target, @actor, @reason, now() + (@minutes * interval '1 minute'))
                    ON CONFLICT (realm_id, account_id) DO UPDATE
                       SET muted_by = EXCLUDED.muted_by, reason = EXCLUDED.reason,
                           muted_until = EXCLUDED.muted_until, created_at = now()
                    RETURNING muted_until;
                    """, connection, transaction))
                {
                    mute.Parameters.AddWithValue("realm", identity.RealmId);
                    mute.Parameters.AddWithValue("target", targetAccountId);
                    mute.Parameters.AddWithValue("actor", accountId);
                    mute.Parameters.AddWithValue("reason", reason);
                    mute.Parameters.AddWithValue("minutes", minutes);
                    await using var muteReader = await mute.ExecuteReaderAsync(ct);
                    if (!await muteReader.ReadAsync(ct))
                        throw new InvalidOperationException("Mute operation returned no expiry.");
                    expiresAt = muteReader.GetFieldValue<DateTimeOffset>(0);
                }
                await AdminService.WriteAuditAsync(connection, transaction, accountId, "chat.player_muted",
                    "account", targetAccountId.ToString(), reason,
                    JsonSerializer.Serialize(new { realmId = identity.RealmId, minutes, expiresAt }), ct);
                var notice = await InsertInTransactionAsync(connection, transaction, identity.RealmId,
                    "world", null, null, "Aether Moderation",
                    $"A player has been muted for {minutes} minute(s).", "system", ct);
                await transaction.CommitAsync(ct);
                return notice;
            }

            if (normalized.StartsWith("/unmute ", StringComparison.OrdinalIgnoreCase))
            {
                if (!await CanModerateAsync(connection, accountId, ct))
                    throw new ChatRequestException("permission_denied", "Only owner, administrator, or moderator can unmute players.");
                var parts = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !Guid.TryParse(parts[1], out var targetAccountId))
                    throw new ChatRequestException("invalid_unmute", "Usage: /unmute <accountId>");
                await using var transaction = await connection.BeginTransactionAsync(ct);
                await using (var unmute = new NpgsqlCommand("""
                    UPDATE realm_chat_mutes SET muted_until = now()
                     WHERE realm_id = @realm AND account_id = @target AND muted_until > now();
                    """, connection, transaction))
                {
                    unmute.Parameters.AddWithValue("realm", identity.RealmId);
                    unmute.Parameters.AddWithValue("target", targetAccountId);
                    if (await unmute.ExecuteNonQueryAsync(ct) == 0)
                        throw new ChatRequestException("mute_not_found", "No active mute exists for this account in this realm.");
                }
                await AdminService.WriteAuditAsync(connection, transaction, accountId, "chat.player_unmuted",
                    "account", targetAccountId.ToString(), "Mute removed by chat command",
                    JsonSerializer.Serialize(new { realmId = identity.RealmId }), ct);
                var notice = await InsertInTransactionAsync(connection, transaction, identity.RealmId,
                    "world", null, null, "Aether Moderation",
                    "A player mute has been lifted.", "system", ct);
                await transaction.CommitAsync(ct);
                return notice;
            }

            if (normalized.StartsWith("/announce ", StringComparison.OrdinalIgnoreCase))
            {
                if (!await CanAnnounceAsync(connection, accountId, ct))
                    throw new ChatRequestException("permission_denied", "Only owner, administrator, or event manager can announce.");
                var announcement = normalized[10..].Trim();
                if (announcement.Length is < 1 or > 400)
                    throw new ChatRequestException("invalid_announcement", "Announcement must contain 1-400 characters.");
                await using var transaction = await connection.BeginTransactionAsync(ct);
                var inserted = await InsertInTransactionAsync(connection, transaction, identity.RealmId,
                    "system", null, null, "Realm Announcement", announcement, "system", ct);
                await AdminService.WriteAuditAsync(connection, transaction, accountId, "chat.announce",
                    "realm", identity.RealmId.ToString(), "Announcement sent from in-game chat",
                    JsonSerializer.Serialize(new { characterId, length = announcement.Length }), ct);
                await transaction.CommitAsync(ct);
                return inserted;
            }

            throw new ChatRequestException("unknown_command", "Unknown command. Type /help.");
        }

        return await InsertAsync(connection, identity.RealmId, "world", accountId, characterId,
            identity.Nickname, normalized, isAdmin ? "admin" : "player", ct);
    }


    private static async Task<DateTimeOffset?> GetMuteExpiryAsync(
        NpgsqlConnection connection, Guid realmId, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT muted_until FROM realm_chat_mutes
             WHERE realm_id = @realm AND account_id = @account AND muted_until > now();
            """, connection);
        command.Parameters.AddWithValue("realm", realmId);
        command.Parameters.AddWithValue("account", accountId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? reader.GetFieldValue<DateTimeOffset>(0) : null;
    }

    private static async Task<bool> CanModerateAsync(
        NpgsqlConnection connection, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM account_admin_roles
             WHERE account_id = @account AND role IN ('owner','administrator','moderator'));
            """, connection);
        command.Parameters.AddWithValue("account", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    private static async Task<bool> IsPrivilegedTargetAsync(
        NpgsqlConnection connection, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM account_admin_roles
             WHERE account_id = @account AND role IN ('owner','administrator'));
            """, connection);
        command.Parameters.AddWithValue("account", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    private static async Task<bool> IsCharacterInRealmAsync(
        NpgsqlConnection connection, Guid realmId, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM player_characters
             WHERE realm_id = @realm AND account_id = @account AND deleted_at IS NULL);
            """, connection);
        command.Parameters.AddWithValue("realm", realmId);
        command.Parameters.AddWithValue("account", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    private static async Task<(Guid RealmId, string Nickname)> GetOwnedIdentityAsync(
        NpgsqlConnection connection, Guid accountId, Guid characterId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT realm_id, nickname FROM player_characters
             WHERE id = @character AND account_id = @account AND deleted_at IS NULL;
            """, connection);
        command.Parameters.AddWithValue("character", characterId);
        command.Parameters.AddWithValue("account", accountId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            throw new ChatRequestException("character_not_found", "Character not found.");
        return (reader.GetGuid(0), reader.GetString(1));
    }

    private static async Task<Guid> GetOwnedRealmAsync(
        NpgsqlConnection connection, Guid accountId, Guid characterId, CancellationToken ct)
        => (await GetOwnedIdentityAsync(connection, accountId, characterId, ct)).RealmId;

    private static async Task<bool> IsAdminAsync(NpgsqlConnection connection, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM account_admin_roles
              WHERE account_id = @account AND role IN ('owner','administrator','moderator','support','event_manager'));
            """, connection);
        command.Parameters.AddWithValue("account", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }



    private static async Task<bool> CanModerateAsync(NpgsqlConnection connection, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM account_admin_roles
              WHERE account_id = @account AND role IN ('owner','administrator','moderator'));
            """, connection);
        command.Parameters.AddWithValue("account", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    private static async Task<Guid> ResolveModerationTargetAsync(NpgsqlConnection connection, Guid realmId, string nickname, CancellationToken ct)
    {
        if (nickname.Length is < 3 or > 16)
            throw new ChatRequestException("invalid_target", "Nickname must contain 3-16 characters.");
        await using var command = new NpgsqlCommand("""
            SELECT pc.account_id FROM player_characters pc
             WHERE pc.realm_id = @realm AND pc.deleted_at IS NULL
               AND lower(pc.nickname) = lower(@nickname)
               AND NOT EXISTS (SELECT 1 FROM account_admin_roles roles WHERE roles.account_id = pc.account_id)
             LIMIT 2;
            """, connection);
        command.Parameters.AddWithValue("realm", realmId);
        command.Parameters.AddWithValue("nickname", nickname);
        var ids = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetGuid(0));
        if (ids.Count == 0) throw new ChatRequestException("target_not_found", "Player not found or protected staff account.");
        if (ids.Count > 1) throw new ChatRequestException("ambiguous_target", "More than one player uses this nickname in the realm.");
        return ids[0];
    }

    private static async Task MutePlayerAsync(NpgsqlConnection connection, Guid realmId, Guid actorId, string nickname, int minutes, string reason, CancellationToken ct)
    {
        var cleanReason = reason.Trim();
        if (cleanReason.Length is < 5 or > 500) throw new ChatRequestException("invalid_reason", "Mute reason must contain 5-500 characters.");
        var targetId = await ResolveModerationTargetAsync(connection, realmId, nickname, ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var command = new NpgsqlCommand("""
            INSERT INTO realm_chat_mutes(realm_id, account_id, muted_by, reason, muted_until)
            VALUES (@realm, @target, @actor, @reason, now() + (@minutes * interval '1 minute'))
            ON CONFLICT (realm_id, account_id) DO UPDATE
                SET muted_by = EXCLUDED.muted_by, reason = EXCLUDED.reason,
                    muted_until = EXCLUDED.muted_until, created_at = now();
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("realm", realmId);
            command.Parameters.AddWithValue("target", targetId);
            command.Parameters.AddWithValue("actor", actorId);
            command.Parameters.AddWithValue("reason", cleanReason);
            command.Parameters.AddWithValue("minutes", minutes);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AdminService.WriteAuditAsync(connection, transaction, actorId, "chat.player_muted",
            "account", targetId.ToString(), cleanReason, JsonSerializer.Serialize(new { realmId, nickname, minutes }), ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task UnmutePlayerAsync(NpgsqlConnection connection, Guid realmId, Guid actorId, string nickname, string reason, CancellationToken ct)
    {
        var cleanReason = reason.Trim();
        if (cleanReason.Length is < 5 or > 500) throw new ChatRequestException("invalid_reason", "Unmute reason must contain 5-500 characters.");
        var targetId = await ResolveModerationTargetAsync(connection, realmId, nickname, ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var command = new NpgsqlCommand("""
            DELETE FROM realm_chat_mutes WHERE realm_id = @realm AND account_id = @target;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("realm", realmId);
            command.Parameters.AddWithValue("target", targetId);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AdminService.WriteAuditAsync(connection, transaction, actorId, "chat.player_unmuted",
            "account", targetId.ToString(), cleanReason, JsonSerializer.Serialize(new { realmId, nickname }), ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task<bool> CanAnnounceAsync(
        NpgsqlConnection connection, Guid accountId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM account_admin_roles
              WHERE account_id = @account AND role IN ('owner','administrator','event_manager'));
            """, connection);
        command.Parameters.AddWithValue("account", accountId);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    private static async Task<ChatMessage> InsertAsync(NpgsqlConnection connection, Guid realmId,
        string channel, Guid? accountId, Guid? characterId, string senderName, string message,
        string type, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO realm_chat_messages(realm_id, channel, sender_account_id, sender_character_id,
                sender_name, message, message_type)
            VALUES (@realm, @channel, @account, @character, @name, @message, @type)
            RETURNING id, created_at;
            """, connection);
        AddMessageParameters(command, realmId, channel, accountId, characterId, senderName, message, type);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new ChatMessage(reader.GetInt64(0), channel, senderName, message, type,
            reader.GetFieldValue<DateTimeOffset>(1));
    }

    private static async Task<ChatMessage> InsertInTransactionAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid realmId, string channel, Guid? accountId,
        Guid? characterId, string senderName, string message, string type, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO realm_chat_messages(realm_id, channel, sender_account_id, sender_character_id,
                sender_name, message, message_type)
            VALUES (@realm, @channel, @account, @character, @name, @message, @type)
            RETURNING id, created_at;
            """, connection, transaction);
        AddMessageParameters(command, realmId, channel, accountId, characterId, senderName, message, type);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new ChatMessage(reader.GetInt64(0), channel, senderName, message, type,
            reader.GetFieldValue<DateTimeOffset>(1));
    }

    private static void AddMessageParameters(NpgsqlCommand command, Guid realmId, string channel,
        Guid? accountId, Guid? characterId, string senderName, string message, string type)
    {
        command.Parameters.AddWithValue("realm", realmId);
        command.Parameters.AddWithValue("channel", channel);
        command.Parameters.AddWithValue("account", (object?)accountId ?? DBNull.Value);
        command.Parameters.AddWithValue("character", (object?)characterId ?? DBNull.Value);
        command.Parameters.AddWithValue("name", senderName);
        command.Parameters.AddWithValue("message", message);
        command.Parameters.AddWithValue("type", type);
    }

    private static void ValidateChannel(string channel)
    {
        if (channel is not ("world" or "alliance" or "system"))
            throw new ChatRequestException("invalid_channel", "Unsupported chat channel.");
        if (channel == "alliance")
            throw new ChatRequestException("channel_not_available", "Alliance chat is not available until alliance membership is implemented.");
    }
}
