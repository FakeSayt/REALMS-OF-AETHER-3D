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
        [SerializeField] private WorldMapRuntimeRenderer worldRenderer;

        private string email = "";
        private string password = "";
        private string nickname = "";
        private string selectedRealmSlug = "";
        private RealmDto[] realms = new RealmDto[0];
        private CharacterDto[] characters = new CharacterDto[0];
        private string message = "Log in or create an account to connect to your realm.";

        private void Awake()
        {
            if (accountApi == null) accountApi = GetComponent<AccountApiClient>();
            if (worldApi == null) worldApi = GetComponent<WorldMapApiClient>();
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
            GUILayout.Label("API: " + (GameSession.ApiBaseUrl ?? "not configured"));
            GUILayout.Space(4f);

            email = Field("Email", email);
            password = Field("Password", password);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Log in")) accountApi?.Login(email, password);
            if (GUILayout.Button("Register")) accountApi?.Register(email, password);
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
                GUI.enabled = true;
                if (GUILayout.Button("Logout")) accountApi?.Logout();
                GUILayout.EndHorizontal();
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
            }
            message = "Loaded " + characters.Length + " character(s).";
        }

        private void OnCharacterCreated(CharacterDto character)
        {
            if (character == null) return;
            message = "Character created: " + character.nickname;
            accountApi.SelectCharacter(character.id);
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
