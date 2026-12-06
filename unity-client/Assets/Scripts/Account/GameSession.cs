using System;

namespace RealmsOfAether.Client
{
    /// <summary>
    /// In-memory client session. Credentials are intentionally not written to PlayerPrefs,
    /// scene assets, or source-controlled files.
    /// </summary>
    public static class GameSession
    {
        public static string ApiBaseUrl { get; private set; }
        public static string AccountId { get; private set; }
        public static string Email { get; private set; }
        public static string AccessToken { get; private set; }
        public static DateTime ExpiresAtUtc { get; private set; }
        public static string ActiveCharacterId { get; private set; }

        public static bool IsAuthenticated =>
            !string.IsNullOrWhiteSpace(AccessToken) && DateTime.UtcNow < ExpiresAtUtc;

        public static void SetApiBaseUrl(string value)
        {
            ApiBaseUrl = (value ?? string.Empty).TrimEnd('/');
        }

        public static void BeginSession(string accountId, string email, string accessToken, DateTime expiresAtUtc)
        {
            AccountId = accountId;
            Email = email;
            AccessToken = accessToken;
            ExpiresAtUtc = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);
            ActiveCharacterId = null;
        }

        public static void SelectCharacter(string characterId)
        {
            ActiveCharacterId = characterId;
        }

        public static void Clear()
        {
            AccountId = null;
            Email = null;
            AccessToken = null;
            ExpiresAtUtc = DateTime.MinValue;
            ActiveCharacterId = null;
        }
    }
}
