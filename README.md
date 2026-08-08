# Azure Cost Alert

Minimal Windows tray app that displays current-month Azure cost for one resource group.

## Requirements

- Windows with .NET 8 Desktop Runtime
- An enabled Azure subscription
- `Cost Management Reader` access for the target resource group or subscription

At startup, the setup window opens without contacting Azure. Click **Sign in** to complete interactive browser authentication; the app then loads tenant, subscription, and resource-group dropdowns. Select all three, choose a polling interval (60 seconds by default), and click **Save**. Settings are persisted under `%APPDATA%\AzureCostAlert\settings.json`, and reopening Settings shows the saved selections. Polling begins only after setup is saved. Tokens are managed by `Azure.Identity`; the app does not write tokens or client secrets to disk.

The tooltip displays month-to-date actual cost and today’s actual cost for the selected resource group. Cost Management data can lag. If a refresh fails, the last successful values remain visible and are marked stale until the next successful poll.

Use **Open logs** in the tray menu to open `%APPDATA%\AzureCostAlert\logs`. The daily log includes authentication stages, HTTP status codes and response bodies, polling failures, and lifecycle events. Access tokens are never written to the log.

## Build

```powershell
dotnet restore AzureCostAlert.sln
dotnet build AzureCostAlert.sln --configuration Release
dotnet test AzureCostAlert.Tests\AzureCostAlert.Tests.csproj --configuration Release
```

The current project intentionally omits an installer and auto-start registration.
