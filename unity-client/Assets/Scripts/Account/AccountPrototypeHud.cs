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
        [SerializeField] private ImmortalApiClient immortalApi;
        [SerializeField] private InGameChatApiClient chatApi;
        [SerializeField] private WorldMapRuntimeRenderer worldRenderer;

        private string apiBaseUrl = "http://localhost:5000";
        private string email = "";
        private string password = "";
        private string nickname = "";
        private string selectedRealmSlug = "";
        private RealmDto[] realms = new RealmDto[0];
        private CharacterDto[] characters = new CharacterDto[0];
        private string message = "Log in or create an account to connect to your realm.";
        private CastleStateDto castleState;
        private Vector2 hudScroll;
        private Vector2 castleScroll;
        private Vector2 worldScroll;
        private Vector2 immortalScroll;
        private ImmortalRosterEntryDto[] immortalRoster = new ImmortalRosterEntryDto[0];
        private WorldMapObjectDto[] worldObjects = new WorldMapObjectDto[0];
        private MarchOverviewDto[] marches = new MarchOverviewDto[0];
        private string selectedTargetId = "";
        private string selectedMarchId = "";
        private MarchJourneyResponseDto activeJourney;
        private bool journeyBattleResolved;
        private string chatDraft = "";
        private ChatMessageDto[] chatMessages = new ChatMessageDto[0];
        private Vector2 chatScroll;
        private BattleReportDetailDto latestBattleReport;

        private void Awake()
        {
            if (accountApi == null) accountApi = GetComponent<AccountApiClient>();
            if (worldApi == null) worldApi = GetComponent<WorldMapApiClient>();
            if (castleApi == null) castleApi = GetComponent<CastleApiClient>();
            if (immortalApi == null) immortalApi = GetComponent<ImmortalApiClient>();
            if (chatApi == null) chatApi = GetComponent<InGameChatApiClient>();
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
            if (immortalApi != null)
            {
                immortalApi.RosterLoaded += OnImmortalRosterLoaded;
                immortalApi.SkillUpgradeCompleted += OnImmortalSkillUpgradeCompleted;
                immortalApi.RequestFailed += OnRequestFailed;
            }
            if (chatApi != null)
            {
                chatApi.MessagesLoaded += OnChatMessagesLoaded;
                chatApi.MessageSent += OnChatMessageSent;
                chatApi.RequestFailed += OnRequestFailed;
            }
            if (worldApi != null)
            {
                worldApi.RequestFailed += OnRequestFailed;
                worldApi.BattleResolved += OnBattleResolved;
                worldApi.BattleReportLoaded += OnBattleReportLoaded;
                worldApi.ResourcesGathered += OnResourcesGathered;
                worldApi.MapLoaded += OnWorldMapLoaded;
                worldApi.MarchesLoaded += OnMarchesLoaded;
                worldApi.JourneyUpdated += OnJourneyUpdated;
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
            if (immortalApi != null)
            {
                immortalApi.RosterLoaded -= OnImmortalRosterLoaded;
                immortalApi.SkillUpgradeCompleted -= OnImmortalSkillUpgradeCompleted;
                immortalApi.RequestFailed -= OnRequestFailed;
            }
            if (chatApi != null)
            {
                chatApi.MessagesLoaded -= OnChatMessagesLoaded;
                chatApi.MessageSent -= OnChatMessageSent;
                chatApi.RequestFailed -= OnRequestFailed;
            }
            if (worldApi != null)
            {
                worldApi.RequestFailed -= OnRequestFailed;
                worldApi.BattleResolved -= OnBattleResolved;
                worldApi.BattleReportLoaded -= OnBattleReportLoaded;
                worldApi.ResourcesGathered -= OnResourcesGathered;
                worldApi.MapLoaded -= OnWorldMapLoaded;
                worldApi.MarchesLoaded -= OnMarchesLoaded;
                worldApi.JourneyUpdated -= OnJourneyUpdated;
            }
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(18f, 178f, 410f, Screen.height - 198f), GUI.skin.box);
            hudScroll = GUILayout.BeginScrollView(hudScroll, GUILayout.Width(390f), GUILayout.Height(Screen.height - 220f));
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
                if (!string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
                {
                    GUILayout.Space(5f);
                    GUILayout.Label("REALM CHAT • WORLD");
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Refresh chat", GUILayout.Width(110f)))
                    {
                        if (chatApi != null && chatApi.ConfigureFromSession()) chatApi.LoadWorldChat();
                    }
                    GUILayout.Label("Commands: /help · /announce (admin) · /mute /unmute (moderator+)");
                    GUILayout.EndHorizontal();
                    chatScroll = GUILayout.BeginScrollView(chatScroll, GUILayout.Height(115f));
                    for (var chatIndex = 0; chatIndex < chatMessages.Length; chatIndex++)
                    {
                        var chatItem = chatMessages[chatIndex];
                        if (chatItem != null)
                            GUILayout.Label("[" + chatItem.senderName + "] " + chatItem.message);
                    }
                    GUILayout.EndScrollView();
                    GUILayout.BeginHorizontal();
                    chatDraft = GUILayout.TextField(chatDraft);
                    if (GUILayout.Button("Send", GUILayout.Width(65f)) && !string.IsNullOrWhiteSpace(chatDraft))
                    {
                        if (chatApi != null && chatApi.ConfigureFromSession())
                            chatApi.SendMessage(chatDraft);
                        chatDraft = string.Empty;
                    }
                    GUILayout.EndHorizontal();
                }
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

                GUILayout.Space(6f);
                GUILayout.BeginHorizontal();
                GUILayout.Label("IMMORTALS", GUILayout.Width(250f));
                if (GUILayout.Button("Load roster")) immortalApi?.LoadRoster();
                GUILayout.EndHorizontal();
                if (immortalRoster.Length > 0)
                {
                    immortalScroll = GUILayout.BeginScrollView(immortalScroll, GUILayout.Height(190f));
                    for (var i = 0; i < immortalRoster.Length; i++)
                    {
                        var immortal = immortalRoster[i];
                        if (immortal == null) continue;
                        GUILayout.Label(immortal.name + " • " + immortal.role + " • Lv." + immortal.level
                            + " • " + immortal.rarity + " • " + immortal.element);
                        GUILayout.Label("ATK " + immortal.attack + "  DEF " + immortal.defense
                            + "  HP " + immortal.health + "  Stars " + immortal.stars
                            + "  XP " + immortal.experience);
                        if (immortal.skills != null)
                        {
                            for (var skillIndex = 0; skillIndex < immortal.skills.Length; skillIndex++)
                            {
                                var skill = immortal.skills[skillIndex];
                                if (skill == null) continue;
                                GUILayout.BeginHorizontal();
                                GUILayout.Label(skill.name + " • Lv." + skill.level + "/" + skill.maxLevel,
                                    GUILayout.MinWidth(245f));
                                GUI.enabled = skill.level < skill.maxLevel
                                    && immortal.level >= skill.unlockImmortalLevel;
                                if (GUILayout.Button("Upgrade", GUILayout.Width(90f)))
                                    immortalApi?.UpgradeSkill(immortal.id, skill.id, Guid.NewGuid().ToString("N"));
                                GUI.enabled = true;
                                GUILayout.EndHorizontal();
                            }
                        }
                    }
                    GUILayout.EndScrollView();
                }
            }

            if (GameSession.IsAuthenticated && !string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId))
            {
                GUILayout.Space(8f);
                GUILayout.Label("WORLD OPERATIONS");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Refresh map")) worldApi?.LoadMap(12);
                if (GUILayout.Button("Refresh Marches")) worldApi?.LoadMarches();
                GUILayout.EndHorizontal();

                GUILayout.Label("Select a target on the server map");
                worldScroll = GUILayout.BeginScrollView(worldScroll, GUILayout.Height(150f));
                if (worldObjects.Length == 0) GUILayout.Label("No map data loaded yet.");
                for (var i = 0; i < worldObjects.Length; i++)
                {
                    var target = worldObjects[i];
                    if (target == null || target.state != "active") continue;
                    var label = target.name + " • " + target.type + " • Lv." + target.level
                        + " (" + target.q + "," + target.r + ")";
                    if (GUILayout.Toggle(selectedTargetId == target.id, label, GUI.skin.button))
                        selectedTargetId = target.id;
                }
                GUILayout.EndScrollView();

                GUILayout.Label("Available Marches");
                for (var i = 0; i < marches.Length; i++)
                {
                    var march = marches[i];
                    if (march == null) continue;
                    var label = march.displayName + (march.isUnlocked ? " • " + march.status : " • locked");
                    GUI.enabled = march.isUnlocked && march.status == "idle";
                    if (GUILayout.Toggle(selectedMarchId == march.id, label, GUI.skin.button))
                        selectedMarchId = march.id;
                    GUI.enabled = true;
                }

                var selectedTarget = FindSelectedTarget();
                var selectedMarch = FindSelectedMarch();
                GUI.enabled = selectedTarget != null && selectedMarch != null
                    && selectedMarch.isUnlocked && selectedMarch.status == "idle";
                if (GUILayout.Button(selectedTarget != null && selectedTarget.type == "resource_node"
                    ? "Dispatch March to gather" : selectedTarget != null && selectedTarget.type == "monster"
                        ? "Dispatch March to hunt" : "Dispatch March to scout"))
                {
                    var mission = selectedTarget.type == "resource_node" ? "gather"
                        : selectedTarget.type == "monster" ? "hunt" : "scout";
                    worldApi?.DispatchMarch(selectedMarch.id, selectedTarget.id, mission, Guid.NewGuid().ToString("N"));
                }
                GUI.enabled = true;

                if (latestBattleReport != null)
                    GUILayout.Label("Last battle: " + latestBattleReport.winnerSide.ToUpperInvariant()
                        + " • " + latestBattleReport.battleType + " • " + latestBattleReport.rounds
                        + " rounds • remaining power " + latestBattleReport.attackerPowerRemaining
                        + " / " + latestBattleReport.defenderPowerRemaining);

                if (activeJourney != null)
                {
                    GUILayout.Label("March: " + activeJourney.state + " • " + activeJourney.targetName
                        + " • ETA " + activeJourney.arrivesAt);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Refresh journey"))
                        worldApi?.RefreshJourney(activeJourney.marchId);
                    var atTarget = activeJourney.state == "at_target";
                    if (activeJourney.mission == "hunt" || activeJourney.mission == "attack")
                    {
                        GUI.enabled = atTarget && !journeyBattleResolved;
                        if (GUILayout.Button("Resolve PvE"))
                        {
                            var target = FindWorldObject(activeJourney.targetObjectId);
                            if (target != null && target.type == "monster")
                                worldApi?.ResolveMonster(activeJourney.marchId, target.id, Guid.NewGuid().ToString("N"));
                        }
                    }
                    else if (activeJourney.mission == "gather")
                    {
                        GUI.enabled = atTarget;
                        if (GUILayout.Button("Gather"))
                            worldApi?.GatherResources(activeJourney.marchId);
                    }
                    GUI.enabled = atTarget;
                    if (GUILayout.Button("Return"))
                        worldApi?.ReturnMarch(activeJourney.marchId);
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.Space(6f);
            GUILayout.Label("Status: " + message, GUI.skin.box);
            GUILayout.EndScrollView();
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
            activeJourney = null;
            journeyBattleResolved = false;
            latestBattleReport = null;
            selectedMarchId = string.Empty;
            selectedTargetId = string.Empty;
            immortalRoster = new ImmortalRosterEntryDto[0];
            if (!string.IsNullOrWhiteSpace(GameSession.ActiveCharacterId)
                && worldApi != null && worldApi.ConfigureFromSession())
            {
                worldApi.LoadMap(12);
                worldApi.LoadMarches();
                castleApi?.LoadCastle();
                immortalApi?.LoadRoster();
                if (chatApi != null && chatApi.ConfigureFromSession()) chatApi.LoadWorldChat();
            }
            message = "Loaded " + characters.Length + " character(s).";
        }

        private void OnCharacterCreated(CharacterDto character)
        {
            if (character == null) return;
            message = "Character created: " + character.nickname;
            accountApi.SelectCharacter(character.id);
        }

        private void OnImmortalRosterLoaded(ImmortalRosterEntryDto[] value)
        {
            immortalRoster = value ?? new ImmortalRosterEntryDto[0];
            message = "Loaded " + immortalRoster.Length + " Immortal(s).";
        }

        private void OnImmortalSkillUpgradeCompleted(ImmortalSkillUpgradeResultDto value)
        {
            if (value == null) return;
            message = "Immortal skill upgraded to level " + value.newLevel
                + " for " + value.goldCost + " Gold.";
            immortalApi?.LoadRoster();
            castleApi?.LoadCastle();
        }


        private void OnChatMessagesLoaded(ChatMessageDto[] value)
        {
            chatMessages = value ?? new ChatMessageDto[0];
        }

        private void OnChatMessageSent(ChatMessageDto value)
        {
            if (chatApi != null) chatApi.LoadWorldChat();
        }

        private void OnWorldMapLoaded(WorldMapResponseDto value)
        {
            worldObjects = value != null && value.objects != null
                ? value.objects : new WorldMapObjectDto[0];
            message = "World map loaded: " + worldObjects.Length + " world object(s).";
        }

        private void OnMarchesLoaded(MarchOverviewDto[] value)
        {
            marches = value ?? new MarchOverviewDto[0];
            for (var i = 0; i < marches.Length; i++)
            {
                var march = marches[i];
                if (march == null || !march.isUnlocked) continue;
                if (string.IsNullOrWhiteSpace(selectedMarchId) && march.status == "idle")
                    selectedMarchId = march.id;

                // Reconnect to a journey already in progress after login or character selection.
                if (activeJourney == null && (march.status == "marching" || march.status == "returning"))
                {
                    selectedMarchId = march.id;
                    worldApi?.RefreshJourney(march.id);
                    break;
                }
            }
            message = "Loaded " + marches.Length + " March slot(s).";
        }

        private void OnJourneyUpdated(MarchJourneyResponseDto value)
        {
            if (value != null && (activeJourney == null || activeJourney.journeyId != value.journeyId))
                journeyBattleResolved = false;
            activeJourney = value;
            if (value != null)
            {
                message = "March " + value.state + ": " + value.targetName
                    + ". Refresh the journey when its arrival time has passed.";
                worldApi?.LoadMarches();
            }
        }

        private WorldMapObjectDto FindSelectedTarget()
        {
            return FindWorldObject(selectedTargetId);
        }

        private WorldMapObjectDto FindWorldObject(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            for (var i = 0; i < worldObjects.Length; i++)
                if (worldObjects[i] != null && worldObjects[i].id == id)
                    return worldObjects[i];
            return null;
        }

        private MarchOverviewDto FindSelectedMarch()
        {
            if (string.IsNullOrWhiteSpace(selectedMarchId)) return null;
            for (var i = 0; i < marches.Length; i++)
                if (marches[i] != null && marches[i].id == selectedMarchId)
                    return marches[i];
            return null;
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
            if (report == null) return;
            journeyBattleResolved = true;
            message = "Battle report saved. Loading battle result…";
            worldApi?.LoadBattleReport(report.reportId);
        }

        private void OnBattleReportLoaded(BattleReportDetailDto report)
        {
            latestBattleReport = report;
            if (report != null)
            {
                message = "Battle finished: " + report.winnerSide + " after "
                    + report.rounds + " rounds.";
                // Battle resolution may award Immortal XP and apply troop casualties.
                immortalApi?.LoadRoster();
                castleApi?.LoadCastle();
                worldApi?.LoadMarches();
                worldApi?.LoadMap(12);
            }
        }

        private void OnResourcesGathered(GatherResultDto result)
        {
            if (result == null) return;
            message = "Gathered " + result.amount + " " + result.resourceType
                + ". Node remaining: " + result.remainingAmount;
            castleApi?.LoadCastle();
            worldApi?.LoadMap(12);
        }
    }
}
