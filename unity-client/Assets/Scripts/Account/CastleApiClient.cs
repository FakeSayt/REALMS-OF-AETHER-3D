using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RealmsOfAether.Client
{
    [Serializable]
    public sealed class CastleResourcesDto
    {
        public long food;
        public long wood;
        public long stone;
        public long gold;
        public long crystals;
    }

    [Serializable]
    public sealed class CastleBuildingDto
    {
        public string id;
        public string name;
        public int level;
        public int requiredCastleLevel;
    }

    [Serializable]
    public sealed class CastleConstructionDto
    {
        public string id;
        public string buildingId;
        public int targetLevel;
        public int queueSlot;
        public string completesAt;
    }

    [Serializable]
    public sealed class CastleStateDto
    {
        public string characterId;
        public int castleLevel;
        public CastleResourcesDto resources;
        public CastleBuildingDto[] buildings;
        public CastleConstructionDto[] construction;
        public string productionCalculatedAt;
    }

    [Serializable]
    public sealed class BuildingUpgradeDto
    {
        public string queueId;
        public string buildingId;
        public int targetLevel;
        public int queueSlot;
        public string completesAt;
        public bool alreadyProcessed;
    }

    [Serializable]
    internal sealed class StartUpgradePayload
    {
        public string idempotencyKey;
    }

    /// <summary>Authenticated castle state and construction commands.</summary>
    public sealed class CastleApiClient : MonoBehaviour
    {
        public event Action<CastleStateDto> CastleLoaded;
        public event Action<BuildingUpgradeDto> UpgradeStarted;
        public event Action<string> RequestFailed;

        public void LoadCastle()
        {
            if (!RequireSession()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(GameSession.ActiveCharacterId) + "/castle/";
            StartCoroutine(Send("GET", path, null, request =>
                CastleLoaded?.Invoke(JsonUtility.FromJson<CastleStateDto>(request.downloadHandler.text))));
        }

        public void StartUpgrade(string buildingId)
        {
            if (!RequireSession()) return;
            var payload = new StartUpgradePayload { idempotencyKey = Guid.NewGuid().ToString("N") };
            var json = JsonUtility.ToJson(payload);
            var path = "/api/v1/characters/" + Uri.EscapeDataString(GameSession.ActiveCharacterId)
                + "/castle/buildings/" + Uri.EscapeDataString(buildingId) + "/upgrade";
            StartCoroutine(Send("POST", path, json, request =>
            {
                var result = JsonUtility.FromJson<BuildingUpgradeDto>(request.downloadHandler.text);
                UpgradeStarted?.Invoke(result);
                LoadCastle();
            }));
        }

        private bool RequireSession()
        {
            if (!GameSession.IsAuthenticated || string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
            {
                RequestFailed?.Invoke("Log in and select a character before opening the castle.");
                return false;
            }
            return true;
        }

        private IEnumerator Send(string method, string path, string body, Action<UnityWebRequest> onSuccess)
        {
            var baseUrl = (GameSession.ApiBaseUrl ?? string.Empty).TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                RequestFailed?.Invoke("Set the backend API URL first.");
                yield break;
            }

            using (var request = new UnityWebRequest(baseUrl + path, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (body != null)
                {
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                request.SetRequestHeader("Authorization", "Bearer " + GameSession.AccessToken);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    var detail = request.downloadHandler == null ? request.error : request.downloadHandler.text;
                    RequestFailed?.Invoke("Castle API " + request.responseCode + ": " + detail);
                    yield break;
                }
                onSuccess?.Invoke(request);
            }
        }
    }
}
