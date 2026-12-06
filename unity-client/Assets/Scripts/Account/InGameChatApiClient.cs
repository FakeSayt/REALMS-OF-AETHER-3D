using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RealmsOfAether.Client
{
    [Serializable]
    public sealed class ChatMessageDto
    {
        public long id;
        public string channel;
        public string senderName;
        public string message;
        public string messageType;
        public string createdAt;
    }

    [Serializable]
    internal sealed class ChatMessageArrayEnvelope
    {
        public ChatMessageDto[] items;
    }

    [Serializable]
    internal sealed class SendChatMessagePayload
    {
        public string message;
    }

    public sealed class InGameChatApiClient : MonoBehaviour
    {
        [SerializeField] private string baseUrl = "http://localhost:5000";
        [SerializeField] private string characterId;
        [SerializeField] private string accessToken;

        public event Action<ChatMessageDto[]> MessagesLoaded;
        public event Action<ChatMessageDto> MessageSent;
        public event Action<string> RequestFailed;

        public bool ConfigureFromSession()
        {
            if (!GameSession.IsAuthenticated || string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
            {
                RequestFailed?.Invoke("Log in and select a character before using chat.");
                return false;
            }
            baseUrl = GameSession.ApiBaseUrl.TrimEnd('/');
            characterId = GameSession.ActiveCharacterId;
            accessToken = GameSession.AccessToken;
            return true;
        }

        public void LoadWorldChat(long afterId = 0)
        {
            if (!EnsureConfigured()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/chat?channel=world&afterId=" + Math.Max(0, afterId);
            StartCoroutine(Send("GET", path, null, response =>
            {
                var wrapped = JsonUtility.FromJson<ChatMessageArrayEnvelope>("{\"items\":" + response + "}");
                MessagesLoaded?.Invoke(wrapped != null && wrapped.items != null
                    ? wrapped.items : new ChatMessageDto[0]);
            }));
        }

        public new void SendMessage(string message)
        {
            if (!EnsureConfigured()) return;
            var payload = JsonUtility.ToJson(new SendChatMessagePayload { message = message });
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId) + "/chat";
            StartCoroutine(Send("POST", path, payload,
                response => MessageSent?.Invoke(JsonUtility.FromJson<ChatMessageDto>(response))));
        }

        private bool EnsureConfigured()
        {
            if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(characterId)
                || string.IsNullOrWhiteSpace(accessToken))
            {
                RequestFailed?.Invoke("Chat requires an authenticated account and selected character.");
                return false;
            }
            return true;
        }

        private IEnumerator Send(string method, string path, string body, Action<string> onSuccess)
        {
            using (var request = new UnityWebRequest(baseUrl + path, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (body != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                request.SetRequestHeader("Authorization", "Bearer " + accessToken);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    var detail = request.downloadHandler == null ? request.error : request.downloadHandler.text;
                    RequestFailed?.Invoke("Chat API " + request.responseCode + ": " + detail);
                    yield break;
                }
                onSuccess?.Invoke(request.downloadHandler.text);
            }
        }
    }
}