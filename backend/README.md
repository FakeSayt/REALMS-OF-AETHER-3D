# Backend development

## Requirements

- .NET 10 SDK
- Windows, macOS, or Linux

## Restore, build, and test

From the repository root:

```bash
dotnet restore backend/REALMS-OF-AETHER.sln
dotnet build backend/REALMS-OF-AETHER.sln --no-restore
dotnet test backend/REALMS-OF-AETHER.sln --no-build
```

## Run the API

```bash
dotnet run --project backend/Realms.Api/Realms.Api.csproj
```

Open the /health endpoint on the local URL printed by ASP.NET Core.

## Current scope

The initial API currently exposes a root information endpoint and a health endpoint. The Core project contains the first resource wallet value object. PostgreSQL, authentication, game endpoints, and Unity connectivity are not wired up yet.
