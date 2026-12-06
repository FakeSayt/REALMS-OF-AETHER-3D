using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RealmsOfAether.Client
{
    [Serializable]
    public sealed class AuthResponseDto
    {
        public string accountId;
        public string email;
        public string accessToken;
        public string expiresAt;
    }

    [Serializable]
    public sealed class RealmDto
    {
        public string id;
        public string slug;
        public string displayName;
    }

    [Serializable]
    public sealed class CharacterDto
    {
        public string id;
        public string realmSlug;
        public string realmName;
        public string nickname;
        public int castleLevel;
        public string createdAt;
        public bool isSelected;
    }

    [Serializable]
    internal sealed class CredentialsPayload
    {
        public string email;
        public string password;
    }

    [Serializable]
    internal sealed class CreateCharacterPayload
    {
        public string realmSlug;
        public string nickname;
    }

    [Serializable]
    internal sealed class RealmArrayEnvelope
    {
        public RealmDto[] items;
    }

    [Serializable]
    internal sealed class CharacterArrayEnvelope
    {
        public CharacterDto[] items;
    }

    /// <summary>
    /// Authentication and account/character API client. Tokens stay in GameSession memory.
    /// </summary>
    public sealed class AccountApiClient : MonoBehaviour
    {
        [SerializeField] private string apiBaseUrl = "http://localhost:5000";

        public event Action<AuthResponseDto> Authenticated;
        public event Action<RealmDto[]> RealmsLoaded;
        public event Action<CharacterDto[]> CharactersLoaded;
        public event Action<CharacterDto> CharacterCreated;
        public event Action<string> RequestFailed;
        public event Action LoggedOut;

        private void Awake()
        {
            apiBaseUrl = (apiBaseUrl ?? string.Empty).TrimEnd('/');
            GameSession.SetApiBaseUrl(apiBaseUrl);
        }

        public void SetApiBaseUrl(string value)
        {
            apiBaseUrl = (value ?? string.Empty).TrimEnd('/');
            GameSession.SetApiBaseUrl(apiBaseUrl);
        }

        public void Register(string email, string password)
        {
            var payload = new CredentialsPayload { email = email, password = password };
            Send("POST", "/api/v1/auth/register", JsonUtility.ToJson(payload), false,
                request => HandleAuthentication(request));
        }

        public void Login(string email, string password)
        {
            var payload = new CredentialsPayload { email = email, password = password };
            Send("POST", "/api/v1/auth/login", JsonUtility.ToJson(payload), false,
                request => HandleAuthentication(request));
        }

        public void LoadRealms()
        {
            Send("GET", "/api/v1/realms", null, false, request =>
            {
                var json = request.downloadHandler.text;
                var wrapped = JsonUtility.FromJson<RealmArrayEnvelope>("{\"items\":" + json + "}");
                RealmsLoaded?.Invoke(wrapped != null && wrapped.items != null ? wrapped.items : new RealmDto[0]);
            });
        }

        public void LoadCharacters()
        {
            if (!RequireSession()) return;
            Send("GET", "/api/v1/characters/", null, true, request =>
            {
                var json = request.downloadHandler.text;
                var wrapped = JsonUtility.FromJson<CharacterArrayEnvelope>("{\"items\":" + json + "}");
                CharactersLoaded?.Invoke(wrapped != null && wrapped.items != null ? wrapped.items : new CharacterDto[0]);
            });
        }

        public void CreateCharacter(string realmSlug, string nickname)
        {
            if (!RequireSession()) return;
            var payload = new CreateCharacterPayload { realmSlug = realmSlug, nickname = nickname };
            Send("POST", "/api/v1/characters/", JsonUtility.ToJson(payload), true,
                request => CharacterCreated?.Invoke(JsonUtility.FromJson<CharacterDto>(request.downloadHandler.text)));
        }

        public void SelectCharacter(string characterId)
        {
            if (!RequireSession()) return;
            Send("POST", "/api/v1/characters/" + Uri.EscapeDataString(characterId) + "/select",
                "{}", true, request =>
                {
                    GameSession.SelectCharacter(characterId);
                    LoadCharacters();
                }, true);
        }

        public void Logout()
        {
            if (!RequireSession()) return;
            Send("POST", "/api/v1/auth/logout", "{}", true, request =>
            {
                GameSession.Clear();
                LoggedOut?.Invoke();
            }, true);
        }

        private void HandleAuthentication(UnityWebRequest request)
        {
            var response = JsonUtility.FromJson<AuthResponseDto>(request.downloadHandler.text);
            if (response == null || string.IsNullOrWhiteSpace(response.accessToken)
                || string.IsNullOrWhiteSpace(response.accountId))
            {
                RequestFailed?.Invoke("Authentication response was incomplete.");
                return;
            }

            if (!DateTime.TryParse(response.expiresAt, null,
                System.Globalization.DateTimeStyles.AdjustToUniversal |
                System.Globalization.DateTimeStyles.AssumeUniversal, out var expiresAt))
            {
                RequestFailed?.Invoke("Authentication response contained an invalid session expiry.");
                return;
            }

            GameSession.BeginSession(response.accountId, response.email, response.accessToken, expiresAt);
            Authenticated?.Invoke(response);
        }

        private bool RequireSession()
        {
            if (GameSession.IsAuthenticated) return true;
            RequestFailed?.Invoke("Log in again before using account or character features.");
            return false;
        }

        private void Send(string method, string path, string body, bool authenticated,
            Action<UnityWebRequest> onSuccess, bool allowNoContent = false)
        {
            StartCoroutine(SendRoutine(method, path, body, authenticated, onSuccess, allowNoContent));
        }

        private IEnumerator SendRoutine(string method, string path, string body, bool authenticated,
            Action<UnityWebRequest> onSuccess, bool allowNoContent)
        {
            if (string.IsNullOrWhiteSpace(apiBaseUrl))
            {
                RequestFailed?.Invoke("Set the backend API URL first.");
                yield break;
            }
            if (authenticated && !RequireSession()) yield break;

            using (var request = new UnityWebRequest(apiBaseUrl + path, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (body != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                if (authenticated)
                    request.SetRequestHeader("Authorization", "Bearer " + GameSession.AccessToken);

                yield return request.SendWebRequest();
                var success = request.result == UnityWebRequest.Result.Success
                    && (request.responseCode >= 200 && request.responseCode < 300);
                if (!success)
                {
                    var detail = request.downloadHandler == null ? request.error : request.downloadHandler.text;
                    RequestFailed?.Invoke("Account API " + request.responseCode + ": " + detail);
                    yield break;
                }
                if (request.responseCode == 204 && !allowNoContent)
                {
                    RequestFailed?.Invoke("The server returned an unexpected empty response.");
                    yield break;
                }
                onSuccess?.Invoke(request);
            }
        }
    }
}
