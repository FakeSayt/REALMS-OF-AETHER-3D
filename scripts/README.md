# Local playtest scripts

Run PowerShell from the repository root.

## Start the backend and local database

```powershell
.\scripts\Start-Local-Playtest.ps1
```

This starts an isolated PostgreSQL 17 container, applies the repository migrations on first database initialization, and runs the API on `http://localhost:5000`. Keep the PowerShell window open while playing. Docker Desktop and the .NET 10 SDK must be installed. To use an existing database instead, pass `-SkipDatabase -DatabaseConnectionString "Host=...;Database=...;Username=...;Password=..."`.

The database is development-only and bound to localhost. Do not expose it or the HTTP API to the public internet. The local database password in the compose file is intentionally non-production.

## Build the Windows game

Install Unity 6 (the project baseline is 6000.0.0f1) with Windows Build Support, activate the Editor, and run:

```powershell
.\scripts\Build-Windows-Playtest.ps1
```

If Unity is installed outside the standard Unity Hub folder:

```powershell
.\scripts\Build-Windows-Playtest.ps1 -UnityEditorPath "C:\Path\To\Unity.exe"
```

The script generates the world-map scene, then asks Unity to build a Windows x86_64 player at `unity-client/Builds/Windows/REALMS_OF_AETHER_3D.exe`. The Unity Editor log is written to `unity-windows-build.log` in the repository root.

The first Unity import/build can take several minutes. A valid Unity Editor license and Windows Build Support module are required. The executable is only considered test-ready after the build succeeds and the checklist in `docs/PLAYTEST_GUIDE.md` is completed on Windows.

## Stop the local database

After closing the game and stopping the API with Ctrl+C, stop PostgreSQL while preserving the local test data:

```powershell
.\\scripts\\Stop-Local-Playtest.ps1
```

This stops/removes the container but deliberately preserves the named Docker volume. It does not delete your local test account or characters.
