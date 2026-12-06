using System.Text.RegularExpressions;
using Npgsql;

namespace Realms.Infrastructure.Characters;

public sealed record RealmSummary(Guid Id, string Slug, string DisplayName);

public sealed record CharacterSummary(
    Guid Id,
    string RealmSlug,
    string RealmName,
    string Nickname,
    short CastleLevel,
    DateTimeOffset CreatedAt,
    bool IsSelected);

public sealed class CharacterRequestException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class CharacterService(NpgsqlDataSource dataSource)
{
    private static readonly Regex NicknamePattern = new(
        @"^[\p{L}\p{N}_]{3,16}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task<IReadOnlyList<RealmSummary>> GetOpenRealmsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, slug, display_name
              FROM realms
             WHERE status = 'open'
             ORDER BY created_at, slug;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var realms = new List<RealmSummary>();
        while (await reader.ReadAsync(cancellationToken))
            realms.Add(new RealmSummary(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));

        return realms;
    }

    public async Task<IReadOnlyList<CharacterSummary>> GetCharactersAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT pc.id, r.slug, r.display_name, pc.nickname, pc.castle_level,
                   pc.created_at, (selection.character_id = pc.id) AS is_selected
              FROM player_characters pc
              JOIN realms r ON r.id = pc.realm_id
              LEFT JOIN account_character_selection selection
                ON selection.account_id = pc.account_id
             WHERE pc.account_id = @account_id
               AND pc.deleted_at IS NULL
             ORDER BY pc.created_at, pc.nickname;
            """, connection);
        command.Parameters.AddWithValue("account_id", accountId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var characters = new List<CharacterSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            characters.Add(new CharacterSummary(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt16(4),
                reader.GetFieldValue<DateTimeOffset>(5),
                !reader.IsDBNull(6) && reader.GetBoolean(6)));
        }

        return characters;
    }

    public async Task<CharacterSummary> CreateCharacterAsync(
        Guid accountId,
        string realmSlug,
        string nickname,
        CancellationToken cancellationToken = default)
    {
        var normalizedSlug = realmSlug?.Trim().ToLowerInvariant();
        var normalizedNickname = nickname?.Trim();

        if (string.IsNullOrWhiteSpace(normalizedSlug) || normalizedSlug.Length > 64)
            throw new CharacterRequestException("invalid_realm", "Select an available realm.");
        if (string.IsNullOrWhiteSpace(normalizedNickname) || !NicknamePattern.IsMatch(normalizedNickname))
            throw new CharacterRequestException(
                "invalid_nickname",
                "Nickname must contain 3–16 letters, numbers, or underscores.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid realmId;
        string realmName;
        await using (var realmCommand = new NpgsqlCommand("""
            SELECT id, display_name
              FROM realms
             WHERE slug = @slug
               AND status = 'open'
             LIMIT 1
             FOR SHARE;
            """, connection, transaction))
        {
            realmCommand.Parameters.AddWithValue("slug", normalizedSlug);
            await using var realmReader = await realmCommand.ExecuteReaderAsync(cancellationToken);
            if (!await realmReader.ReadAsync(cancellationToken))
                throw new CharacterRequestException("realm_unavailable", "This realm is not available.");
            realmId = realmReader.GetGuid(0);
            realmName = realmReader.GetString(1);
        }

        Guid characterId;
        DateTimeOffset createdAt;
        try
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO player_characters (account_id, realm_id, nickname)
                VALUES (@account_id, @realm_id, @nickname)
                RETURNING id, created_at;
                """, connection, transaction);
            insert.Parameters.AddWithValue("account_id", accountId);
            insert.Parameters.AddWithValue("realm_id", realmId);
            insert.Parameters.AddWithValue("nickname", normalizedNickname);
            await using var reader = await insert.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            characterId = reader.GetGuid(0);
            createdAt = reader.GetFieldValue<DateTimeOffset>(1);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new CharacterRequestException("nickname_taken", "This nickname is already used in the selected realm.");
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.CheckViolation &&
            exception.MessageText.Contains("maximum of 3 active characters", StringComparison.Ordinal))
        {
            throw new CharacterRequestException(
                "character_limit_reached",
                "You can have a maximum of 3 active characters on this realm.");
        }

        await using (var select = new NpgsqlCommand("""
            INSERT INTO account_character_selection (account_id, character_id)
            VALUES (@account_id, @character_id)
            ON CONFLICT (account_id) DO UPDATE
                SET character_id = EXCLUDED.character_id,
                    selected_at = now();
            """, connection, transaction))
        {
            select.Parameters.AddWithValue("account_id", accountId);
            select.Parameters.AddWithValue("character_id", characterId);
            await select.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new CharacterSummary(
            characterId, normalizedSlug, realmName, normalizedNickname, 1, createdAt, true);
    }

    public async Task<bool> SelectCharacterAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO account_character_selection (account_id, character_id)
            SELECT @account_id, pc.id
              FROM player_characters pc
             WHERE pc.id = @character_id
               AND pc.account_id = @account_id
               AND pc.deleted_at IS NULL
            ON CONFLICT (account_id) DO UPDATE
                SET character_id = EXCLUDED.character_id,
                    selected_at = now();
            """, connection);
        command.Parameters.AddWithValue("account_id", accountId);
        command.Parameters.AddWithValue("character_id", characterId);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }
}
