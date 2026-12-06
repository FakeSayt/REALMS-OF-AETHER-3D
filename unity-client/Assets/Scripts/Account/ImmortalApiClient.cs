using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RealmsOfAether.Client
{
    [Serializable]
    public sealed class ImmortalSkillStateDto
    {
        public string id;
        public string name;
        public string description;
        public string effectKey;
        public float effectPerLevel;
        public int level;
        public int maxLevel;
        public int unlockImmortalLevel;
    }

    [Serializable]
    public sealed class ImmortalRosterEntryDto
    {
        public string id;
        public string definitionId;
        public string name;
        public string role;
        public string rarity;
        public string element;
        public int level;
        public int stars;
        public long experience;
        public int attack;
        public int defense;
        public int health;
        public ImmortalSkillStateDto[] skills;
    }

    [Serializable]
    public sealed class ImmortalSkillUpgradeResultDto
    {
        public string immortalId;
        public string skillId;
        public int previousLevel;
        public int newLevel;
        public long goldCost;
        public bool alreadyProcessed;
    }

    /// <summary>Loads the server-authoritative Immortal roster and role skill progress.</summary>
    public sealed class ImmortalApiClient : MonoBehaviour
    {
        public event Action<ImmortalRosterEntryDto[]> RosterLoaded;
        public event Action<string> RequestFailed;
        public event Action<ImmortalSkillUpgradeResultDto> SkillUpgradeCompleted;

        public void LoadRoster()
        {
            if (!GameSession.IsAuthenticated || string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
            {
                RequestFailed?.Invoke("Log in and select a character before opening the Immortal roster.");
                return;
            }

            var baseUrl = (GameSession.ApiBaseUrl ?? string.Empty).TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                RequestFailed?.Invoke("Set the backend API URL first.");
                return;
            }

            var path = "/api/v1/characters/" + Uri.EscapeDataString(GameSession.ActiveCharacterId) + "/immortals/";
            StartCoroutine(Load(baseUrl + path));
        }

        /// <summary>
        /// Sends a server-authoritative skill upgrade. Reuse the same idempotencyKey
        /// when retrying the same command after a timeout or connection failure.
        /// </summary>
        public void UpgradeSkill(string immortalId, string skillId, string idempotencyKey)
        {
            if (!GameSession.IsAuthenticated || string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
            {
                RequestFailed?.Invoke("Log in and select a character before upgrading an Immortal skill.");
                return;
            }
            if (string.IsNullOrWhiteSpace(immortalId) || string.IsNullOrWhiteSpace(skillId)
                || string.IsNullOrWhiteSpace(idempotencyKey))
            {
                RequestFailed?.Invoke("Immortal id, skill id and idempotency key are required.");
                return;
            }

            var baseUrl = (GameSession.ApiBaseUrl ?? string.Empty).TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                RequestFailed?.Invoke("Set the backend API URL first.");
                return;
            }

            var path = "/api/v1/characters/" + Uri.EscapeDataString(GameSession.ActiveCharacterId)
                + "/immortals/" + Uri.EscapeDataString(immortalId)
                + "/skills/" + Uri.EscapeDataString(skillId) + "/upgrade";
            var payload = JsonUtility.ToJson(new UpgradeImmortalSkillRequest { idempotencyKey = idempotencyKey });
            StartCoroutine(Upgrade(baseUrl + path, payload));
        }

        private IEnumerator Upgrade(string url, string payload)
        {
            using (var request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", "Bearer " + GameSession.AccessToken);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    var detail = request.downloadHandler == null ? request.error : request.downloadHandler.text;
                    RequestFailed?.Invoke("Immortal skill upgrade API " + request.responseCode + ": " + detail);
                    yield break;
                }

                var result = JsonUtility.FromJson<ImmortalSkillUpgradeResultDto>(request.downloadHandler.text);
                if (result == null)
                {
                    RequestFailed?.Invoke("Immortal skill upgrade API returned an invalid response.");
                    yield break;
                }
                SkillUpgradeCompleted?.Invoke(result);
            }
        }

        [Serializable]
        private sealed class UpgradeImmortalSkillRequest
        {
            public string idempotencyKey;
        }

        private IEnumerator Load(string url)
        {
            using (var request = UnityWebRequest.Get(url))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Authorization", "Bearer " + GameSession.AccessToken);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    var detail = request.downloadHandler == null ? request.error : request.downloadHandler.text;
                    RequestFailed?.Invoke("Immortal API " + request.responseCode + ": " + detail);
                    yield break;
                }

                var json = "{\"items\":" + request.downloadHandler.text + "}";
                var wrapper = JsonUtility.FromJson<ImmortalRosterWrapper>(json);
                RosterLoaded?.Invoke(wrapper == null || wrapper.items == null
                    ? Array.Empty<ImmortalRosterEntryDto>() : wrapper.items);
            }
        }

        [Serializable]
        private sealed class ImmortalRosterWrapper
        {
            public ImmortalRosterEntryDto[] items;
        }
    }
}
