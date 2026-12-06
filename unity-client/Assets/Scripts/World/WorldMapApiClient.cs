using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using RealmsOfAether.Client;

namespace RealmsOfAether.Client.World
{
    [Serializable]
    public sealed class MarchOverviewDto
    {
        public string id;
        public int marchNumber;
        public string displayName;
        public bool isUnlocked;
        public string status;
    }

    [Serializable]
    public sealed class WorldMapTileDto
    {
        public int q;
        public int r;
        public string terrain;
    }

    [Serializable]
    public sealed class WorldMapObjectDto
    {
        public string id;
        public string type;
        public string name;
        public int q;
        public int r;
        public int level;
        public string ownerCharacterId;
        public string state;
        public string resourceType;
        public long resourceAmount;
    }

    [Serializable]
    internal sealed class MarchOverviewArrayEnvelope
    {
        public MarchOverviewDto[] items;
    }

    [Serializable]
    public sealed class WorldMapResponseDto
    {
        public string characterId;
        public int centerQ;
        public int centerR;
        public WorldMapTileDto[] tiles;
        public WorldMapObjectDto[] objects;
    }

    [Serializable]
    public sealed class MarchJourneyResponseDto
    {
        public string journeyId;
        public string marchId;
        public string mission;
        public string state;
        public string targetObjectId;
        public string targetName;
        public int originQ;
        public int originR;
        public int targetQ;
        public int targetR;
        public int distanceHexes;
        public string startedAt;
        public string arrivesAt;
        public string returnedAt;
    }

    [Serializable]
    public sealed class GatherResultDto
    {
        public string journeyId;
        public string worldObjectId;
        public string resourceType;
        public long amount;
        public long remainingAmount;
    }

    [Serializable]
    public sealed class BattleReportResponseDto
    {
        public string reportId;
    }

    [Serializable]
    public sealed class BattleReportDetailDto
    {
        public string id;
        public string battleType;
        public string winnerSide;
        public short rounds;
        public long attackerPowerRemaining;
        public long defenderPowerRemaining;
        public string createdAt;
    }

    [Serializable]
    internal sealed class ResolvePvpPayload
    {
        public string attackerMarchId;
        public string defenderCharacterId;
        public string defenderMarchId;
        public string idempotencyKey;
    }

    [Serializable]
    internal sealed class ResolveMonsterPayload
    {
        public string attackerMarchId;
        public string monsterObjectId;
        public string idempotencyKey;
    }

    [Serializable]
    internal sealed class DispatchMarchPayload
    {
        public string targetObjectId;
        public string mission;
        public string idempotencyKey;
    }

    /// <summary>
    /// Thin UnityWebRequest client for the authenticated world-map and March APIs.
    /// Supply the active API URL, character ID, and session token from the login flow.
    /// </summary>
    public sealed class WorldMapApiClient : MonoBehaviour
    {
        [SerializeField] private string baseUrl = "https://localhost:5001";
        [SerializeField] private string characterId;
        [SerializeField] private string accessToken;

        public event Action<MarchOverviewDto[]> MarchesLoaded;
        public event Action<WorldMapResponseDto> MapLoaded;
        public event Action<MarchJourneyResponseDto> JourneyUpdated;
        public event Action<BattleReportResponseDto> BattleResolved;
        public event Action<BattleReportDetailDto> BattleReportLoaded;
        public event Action<GatherResultDto> ResourcesGathered;
        public event Action<string> RequestFailed;

        public void Configure(string apiBaseUrl, string activeCharacterId, string bearerToken)
        {
            baseUrl = (apiBaseUrl ?? string.Empty).TrimEnd('/');
            characterId = activeCharacterId;
            accessToken = bearerToken;
        }

        public bool ConfigureFromSession()
        {
            if (!GameSession.IsAuthenticated || string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
            {
                RequestFailed?.Invoke("Log in and select a character before connecting the world map.");
                return false;
            }

            Configure(GameSession.ApiBaseUrl, GameSession.ActiveCharacterId, GameSession.AccessToken);
            return true;
        }

        public void LoadMarches()
        {
            if (!IsConfigured()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId) + "/world/marches";
            StartCoroutine(Send("GET", path, null,
                response =>
                {
                    var wrapped = JsonUtility.FromJson<MarchOverviewArrayEnvelope>("{\"items\":" + response + "}");
                    MarchesLoaded?.Invoke(wrapped != null && wrapped.items != null
                        ? wrapped.items : new MarchOverviewDto[0]);
                }));
        }

        public void LoadMap(int radius = 12)
        {
            if (!IsConfigured()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/world?radius=" + Mathf.Clamp(radius, 1, 20);
            StartCoroutine(Send("GET", path, null,
                response => MapLoaded?.Invoke(JsonUtility.FromJson<WorldMapResponseDto>(response))));
        }

        public void DispatchMarch(string marchId, string targetObjectId,
            string mission, string idempotencyKey)
        {
            if (!IsConfigured()) return;
            var payload = new DispatchMarchPayload
            {
                targetObjectId = targetObjectId,
                mission = mission,
                idempotencyKey = idempotencyKey
            };
            var json = JsonUtility.ToJson(payload);
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/world/marches/" + Uri.EscapeDataString(marchId) + "/dispatch";
            StartCoroutine(Send("POST", path, json,
                response => JourneyUpdated?.Invoke(JsonUtility.FromJson<MarchJourneyResponseDto>(response))));
        }

        public void LoadBattleReport(string reportId)
        {
            if (!IsConfigured() || string.IsNullOrWhiteSpace(reportId)) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/battles/" + Uri.EscapeDataString(reportId);
            StartCoroutine(Send("GET", path, null,
                response => BattleReportLoaded?.Invoke(JsonUtility.FromJson<BattleReportDetailDto>(response))));
        }

        public void ResolvePvpBattle(string attackerMarchId, string defenderCharacterId,
            string defenderMarchId, string idempotencyKey)
        {
            if (!IsConfigured()) return;
            var payload = new ResolvePvpPayload
            {
                attackerMarchId = attackerMarchId,
                defenderCharacterId = defenderCharacterId,
                defenderMarchId = defenderMarchId,
                idempotencyKey = idempotencyKey
            };
            var json = JsonUtility.ToJson(payload);
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/battles/resolve";
            StartCoroutine(Send("POST", path, json,
                response => BattleResolved?.Invoke(JsonUtility.FromJson<BattleReportResponseDto>(response))));
        }

        public void ResolveMonster(string marchId, string monsterObjectId, string idempotencyKey)
        {
            if (!IsConfigured()) return;
            var payload = new ResolveMonsterPayload
            {
                attackerMarchId = marchId,
                monsterObjectId = monsterObjectId,
                idempotencyKey = idempotencyKey
            };
            var json = JsonUtility.ToJson(payload);
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/battles/resolve-monster";
            StartCoroutine(Send("POST", path, json,
                response => BattleResolved?.Invoke(JsonUtility.FromJson<BattleReportResponseDto>(response))));
        }

        public void RefreshJourney(string marchId)
        {
            if (!IsConfigured()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/world/marches/" + Uri.EscapeDataString(marchId);
            StartCoroutine(Send("GET", path, null,
                response => JourneyUpdated?.Invoke(JsonUtility.FromJson<MarchJourneyResponseDto>(response))));
        }

        public void GatherResources(string marchId)
        {
            if (!IsConfigured()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/world/marches/" + Uri.EscapeDataString(marchId) + "/gather";
            StartCoroutine(Send("POST", path, "{}", 
                response => ResourcesGathered?.Invoke(JsonUtility.FromJson<GatherResultDto>(response))));
        }

        public void ReturnMarch(string marchId)
        {
            if (!IsConfigured()) return;
            var path = "/api/v1/characters/" + Uri.EscapeDataString(characterId)
                + "/world/marches/" + Uri.EscapeDataString(marchId) + "/return";
            StartCoroutine(Send("POST", path, "{}", 
                response => JourneyUpdated?.Invoke(JsonUtility.FromJson<MarchJourneyResponseDto>(response))));
        }

        private bool IsConfigured()
        {
            if (string.IsNullOrWhiteSpace(baseUrl)
                || string.IsNullOrWhiteSpace(characterId)
                || string.IsNullOrWhiteSpace(accessToken))
            {
                RequestFailed?.Invoke("Configure the world map API URL, active character ID, and bearer token first.");
                return false;
            }
            return true;
        }

        private IEnumerator Send(string method, string path, string body, Action<string> onSuccess)
        {
            if (string.IsNullOrWhiteSpace(characterId) || string.IsNullOrWhiteSpace(accessToken))
            {
                RequestFailed?.Invoke("World map API requires an active character ID and access token.");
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
                request.SetRequestHeader("Authorization", "Bearer " + accessToken);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    var detail = request.downloadHandler == null ? request.error : request.downloadHandler.text;
                    RequestFailed?.Invoke("World map API " + request.responseCode + ": " + detail);
                    yield break;
                }

                onSuccess?.Invoke(request.downloadHandler.text);
            }
        }
    }
}
