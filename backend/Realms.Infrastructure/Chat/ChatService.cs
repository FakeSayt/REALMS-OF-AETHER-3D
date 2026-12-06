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

        if (normalized.StartsWith('/'))
        {
            if (normalized.Equals("/help", StringComparison.OrdinalIgnoreCase))
                return await InsertAsync(connection, identity.RealmId, "system", null, null,
                    "Aether System", "Commands: /help, /announce <message> (admin/event manager).",
                    "system", ct);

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
