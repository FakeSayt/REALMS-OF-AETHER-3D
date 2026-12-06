using System;
using UnityEngine;
using RealmsOfAether.Client.World;

namespace RealmsOfAether.Client
{
    /// <summary>
    /// Temporary development login/realm/character panel. Replace with production UI
    /// after the Unity vertical slice has been validated.
    /// </summary>
    public sealed class AccountPrototypeHud : MonoBehaviour
    {
        [SerializeField] private AccountApiClient accountApi;
        [SerializeField] private WorldMapApiClient worldApi;
        [SerializeField] private CastleApiClient castleApi;
        [SerializeField] private WorldMapRuntimeRenderer worldRenderer;

        private string apiBaseUrl = "https://localhost:5001";
        private string email = "";
        private string password = "";
        private string nickname = "";
        private string selectedRealmSlug = "";
        private RealmDto[] realms = new RealmDto[0];
        private CharacterDto[] characters = new CharacterDto[0];
        private string message = "Log in or create an account to connect to your realm.";
        private CastleStateDto castleState;
        private Vector2 castleScroll;

        private void Awake()
        {
            if (accountApi == null) accountApi = GetComponent<AccountApiClient>();
            if (worldApi == null) worldApi = GetComponent<WorldMapApiClient>();
            if (castleApi == null) castleApi = GetComponent<CastleApiClient>();
            if (worldRenderer == null) worldRenderer = GetComponent<WorldMapRuntimeRenderer>();
        }

        private void OnEnable()
        {
            if (accountApi != null)
            {
                accountApi.Authenticated += OnAuthenticated;
                accountApi.RealmsLoaded += OnRealmsLoaded;
                accountApi.CharactersLoaded += OnCharactersLoaded;
                accountApi.CharacterCreated += OnCharacterCreated;
                accountApi.RequestFailed += OnRequestFailed;
            }
            if (castleApi != null)
            {
                castleApi.CastleLoaded += OnCastleLoaded;
                castleApi.UpgradeStarted += OnUpgradeStarted;
                castleApi.RequestFailed += OnRequestFailed;
            }
            if (worldApi != null)
            {
                worldApi.RequestFailed += OnRequestFailed;
                worldApi.BattleResolved += OnBattleResolved;
                worldApi.ResourcesGathered += OnResourcesGathered;
            }
        }

        private void OnDisable()
        {
            if (accountApi != null)
            {
                accountApi.Authenticated -= OnAuthenticated;
                accountApi.RealmsLoaded -= OnRealmsLoaded;
                accountApi.CharactersLoaded -= OnCharactersLoaded;
                accountApi.CharacterCreated -= OnCharacterCreated;
                accountApi.RequestFailed -= OnRequestFailed;
            }
            if (castleApi != null)
            {
                castleApi.CastleLoaded -= OnCastleLoaded;
                castleApi.UpgradeStarted -= OnUpgradeStarted;
                castleApi.RequestFailed -= OnRequestFailed;
            }
            if (worldApi != null)
            {
                worldApi.RequestFailed -= OnRequestFailed;
                worldApi.BattleResolved -= OnBattleResolved;
                worldApi.ResourcesGathered -= OnResourcesGathered;
            }
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(18f, 178f, 410f, Screen.height - 198f), GUI.skin.box);
            GUILayout.Label("REALMS OF AETHER • ACCOUNT");
            GUILayout.Label("Backend API URL");
            apiBaseUrl = GUILayout.TextField(apiBaseUrl);
            if (GUILayout.Button("Apply API URL"))
            {
                accountApi?.SetApiBaseUrl(apiBaseUrl);
                message = "Backend URL set to " + apiBaseUrl.TrimEnd('/');
            }
            GUILayout.Space(4f);

            email = Field("Email", email);
            password = PasswordField("Password", password);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Log in"))
            {
                accountApi?.Login(email, password);
                password = string.Empty;
            }
            if (GUILayout.Button("Register"))
            {
                accountApi?.Register(email, password);
                password = string.Empty;
            }
            GUILayout.EndHorizontal();

            if (GUILayout.Button("Load realms")) accountApi?.LoadRealms();
            if (realms.Length > 0)
            {
                GUILayout.Label("Select realm");
                for (var i = 0; i < realms.Length; i++)
                {
                    var realm = realms[i];
                    if (GUILayout.Toggle(selectedRealmSlug == realm.slug, realm.displayName + " (" + realm.slug + ")"))
                        selectedRealmSlug = realm.slug;
                }
            }

            if (GameSession.IsAuthenticated)
            {
                GUILayout.Space(4f);
                GUILayout.Label("Signed in: " + GameSession.Email);
                if (GUILayout.Button("Refresh characters")) accountApi?.LoadCharacters();
                nickname = Field("New character nickname", nickname);
                if (GUILayout.Button("Create character") && !string.IsNullOrWhiteSpace(selectedRealmSlug))
                    accountApi?.CreateCharacter(selectedRealmSlug, nickname);

                if (characters.Length > 0)
                {
                    GUILayout.Label("Your characters");
                    for (var i = 0; i < characters.Length; i++)
                    {
                        var character = characters[i];
                        var label = character.nickname + " • " + character.realmName
                            + " • Castle " + character.castleLevel
                            + (character.isSelected ? " • selected" : "");
                        if (GUILayout.Button(label))
                            accountApi?.SelectCharacter(character.id);
                    }
                }

                GUILayout.BeginHorizontal();
                GUI.enabled = !string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId);
                if (GUILayout.Button("Load server map"))
                {
                    if (worldApi != null && worldApi.ConfigureFromSession())
                        worldApi.LoadMap(12);
                }
                if (GUILayout.Button("Load castle")) castleApi?.LoadCastle();
                GUI.enabled = true;
                if (GUILayout.Button("Logout")) accountApi?.Logout();
                GUILayout.EndHorizontal();

                if (castleState != null)
                {
                    GUILayout.Space(4f);
                    GUILayout.Label("Castle level " + castleState.castleLevel);
                    if (castleState.resources != null)
                        GUILayout.Label("Food " + castleState.resources.food
                            + "  Wood " + castleState.resources.wood
                            + "  Stone " + castleState.resources.stone
                            + "  Gold " + castleState.resources.gold);
                    GUILayout.Label("Buildings • press Upgrade to start a server-timed queue");
                    castleScroll = GUILayout.BeginScrollView(castleScroll, GUILayout.Height(170f));
                    if (castleState.buildings != null)
                    {
                        for (var i = 0; i < castleState.buildings.Length; i++)
                        {
                            var building = castleState.buildings[i];
                            GUILayout.BeginHorizontal();
                            GUILayout.Label(building.name + " • Lv." + building.level, GUILayout.MinWidth(210f));
                            if (GUILayout.Button("Upgrade", GUILayout.Width(90f)))
                                castleApi?.StartUpgrade(building.id);
                            GUILayout.EndHorizontal();
                        }
                    }
                    GUILayout.EndScrollView();
                    if (castleState.construction != null)
                        GUILayout.Label("Active construction queues: " + castleState.construction.Length + " / 3");
                }
            }

            GUILayout.Space(6f);
            GUILayout.Label("Status: " + message, GUI.skin.box);
            GUILayout.EndArea();
        }

        private static string Field(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(110f));
            var result = GUILayout.TextField(value);
            GUILayout.EndHorizontal();
            return result;
        }

        private static string PasswordField(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(110f));
            var result = GUILayout.PasswordField(value, '*');
            GUILayout.EndHorizontal();
            return result;
        }

        private void OnAuthenticated(AuthResponseDto response)
        {
            message = "Login successful. Loading realms and characters…";
            accountApi.LoadRealms();
            accountApi.LoadCharacters();
        }

        private void OnRealmsLoaded(RealmDto[] value)
        {
            realms = value ?? new RealmDto[0];
            if (realms.Length > 0 && string.IsNullOrWhiteSpace(selectedRealmSlug))
                selectedRealmSlug = realms[0].slug;
            message = "Loaded " + realms.Length + " available realm(s).";
        }

        private void OnCharactersLoaded(CharacterDto[] value)
        {
            characters = value ?? new CharacterDto[0];
            if (!string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId)
                && worldApi != null && worldApi.ConfigureFromSession())
            {
                worldApi.LoadMap(12);
                castleApi?.LoadCastle();
            }
            message = "Loaded " + characters.Length + " character(s).";
        }

        private void OnCharacterCreated(CharacterDto character)
        {
            if (character == null) return;
            message = "Character created: " + character.nickname;
            accountApi.SelectCharacter(character.id);
        }

        private void OnCastleLoaded(CastleStateDto value)
        {
            castleState = value;
            if (castleState != null)
                message = "Castle state loaded. " + (castleState.buildings == null ? 0 : castleState.buildings.Length) + " buildings.";
        }

        private void OnUpgradeStarted(BuildingUpgradeDto value)
        {
            if (value != null)
                message = "Upgrade started: " + value.buildingId + " to level "
                    + value.targetLevel + ", queue " + value.queueSlot + ".";
        }

        private void OnRequestFailed(string error)
        {
            message = error;
        }

        private void OnBattleResolved(BattleReportResponseDto report)
        {
            if (report != null) message = "Battle report saved: " + report.reportId;
        }

        private void OnResourcesGathered(GatherResultDto result)
        {
            if (result != null)
                message = "Gathered " + result.amount + " " + result.resourceType
                    + ". Node remaining: " + result.remainingAmount;
        }
    }
}
