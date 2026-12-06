# Unity client setup

1. Install Unity Hub and a Unity 6 editor (the project baseline is 6000.0.0f1).
2. In Unity Hub, choose Add project from disk and select the unity-client folder.
3. Wait for the editor to import scripts.
4. In the Unity menu, choose REALMS OF AETHER > Generate Castle Prototype Scene to create the castle view.
5. Choose REALMS OF AETHER > Generate World Map Prototype Scene to create a separate hex-world view.
6. Open Assets/Scenes/WorldMapPrototype.unity (or CastlePrototype.unity) and press Play.

The CastlePrototype scene is a separate offline greybox preview with an orbit camera and placeholder HUD. The WorldMapPrototype scene is the connected development vertical slice: its account panel logs in, selects a character, loads castle/Immortal/world data, and controls March missions. Hold the right mouse button to rotate, middle mouse to pan, and use the wheel to zoom in the world scene. Generated scenes and materials are created inside Unity Editor and are not present in the repository until saved/committed from the editor.


## World map prototype

The world-map scene generator creates a pointy-top axial hex field, terrain variations, a player castle, neutral monster markers, resource nodes, and ruins. The camera supports right-mouse orbit, middle-mouse pan, and wheel zoom. `HexWorldLayout` is the shared coordinate conversion used for tile and marker placement.

The scene generator creates an offline greybox preview and also attaches the authenticated account HUD, server map renderer, March API client, and March journey token binding. After login and character selection, the HUD loads the character's server map and March slots. On the first successful server map response, the renderer hides the local preview group and replaces it with the server tiles rendered as shared pointy-top hex meshes plus server world objects. It can dispatch hunt/gather/scout missions, restore an in-progress March after login, refresh journeys, resolve monster battles at the destination, gather resources, and return Marches. After battle/gather it refreshes server rewards, Immortal progression, castle resources and map objects. Generated scene, mesh, and material assets are created by the Unity Editor menu command and must be saved/committed from Unity if they are to appear in the repository.


## Connecting the Unity world map to the backend

`WorldMapApiClient` uses UnityWebRequest with the active character ID and bearer session token. Configure it at runtime after login using `Configure(apiBaseUrl, characterId, bearerToken)`, then call `LoadMap(radius)`. It exposes map and journey events and supports March dispatch, journey refresh, resource gathering, return commands, PvE monster battle resolution, and co-located PvP March battles. `WorldMapRuntimeRenderer` renders returned server tiles as shared hex-prism meshes and server objects; the generated scene assigns its terrain/object materials automatically. `MarchJourneyAnimator` interpolates a March token along the server-provided axial coordinates and timestamps; `WorldMapMarchBinding` connects API events to the map center and token animator.

The client scripts are committed, but no Unity Editor import, scene generation, backend connection, or Windows build has been run in this environment. Use a development API URL reachable from the machine running Unity; do not put production bearer tokens in source control or serialized scene assets.


## Account login and character selection

- `AccountApiClient` implements email/password registration and login, realm listing, character listing/creation/selection, and logout.
- `GameSession` holds the access token and selected character in memory only. It deliberately does not save credentials in PlayerPrefs or serialized Unity assets.
- After login, load realms and characters, select a character, then call `WorldMapApiClient.ConfigureFromSession()` and `LoadMap()`.
- Set the API base URL on the AccountApiClient to the development backend reachable from the Unity machine. The default `http://localhost:5000` matches the local playtest API command in `docs/PLAYTEST_GUIDE.md`; a remote Unity device cannot use its own localhost to reach another machine.
- The generated world-map scene now attaches the account API, in-memory session, development login/character HUD, server map renderer and March journey animator binding. It remains a prototype scene until opened and validated in Unity Editor.
- These scripts have been committed but have not yet been imported or compiled by Unity Editor. HTTPS development certificate trust and cross-origin policy must be checked when a Unity client connects from a different machine.


## Castle API and construction prototype

`CastleApiClient` loads the selected character's server-authoritative castle state and starts building upgrades using a fresh idempotency key. The temporary AccountPrototypeHud displays castle level, resource balances, building levels and active construction queue count. The generated world-map scene attaches this client automatically. The server remains authoritative for costs, queue slots, completion times and building levels.


## Immortal roster API client

`Assets/Scripts/Account/ImmortalApiClient.cs` loads the authenticated character's server-authoritative Immortal roster from `GET /api/v1/characters/{characterId}/immortals` and submits skill upgrades to `POST /api/v1/characters/{characterId}/immortals/{immortalId}/skills/{skillId}/upgrade`. The upgrade method accepts a caller-supplied idempotency key; reuse that same key when retrying the same command after a timeout. The development HUD displays Immortal stats, levels, stars, XP and role skills, and can submit skill upgrades. After a successful battle, it refreshes the roster so battle XP and level changes appear. The client script and HUD are committed but have not yet been imported or exercised in Unity Editor.


## Local playtest

See [docs/PLAYTEST_GUIDE.md](../docs/PLAYTEST_GUIDE.md) for PostgreSQL migration, API startup, Unity scene generation, login, and the first gameplay loop. The current build is a development vertical slice: Unity Editor compilation and Windows build validation are still outstanding.
