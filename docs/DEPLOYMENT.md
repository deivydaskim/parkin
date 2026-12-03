# Parkin staging environment (free Azure)

This document describes the staging copy of Parkin that **is running now**, the configuration it uses, and how to rebuild it from scratch. It costs **$0** to run, on Azure's always-free services plus a free Neon Postgres database.

```
 Browser ──► Static Web App: operator console ──(cookie, CORS)──► Container App: Parkin.Api ──► Neon Postgres
 Browser ──► Static Web App: gate simulator ──► managed Function /api/v1/* ──(X-Api-Key)──┘
```

| Piece | Where | Cost |
| --- | --- | --- |
| `backend/` API | Azure Container Apps, Consumption plan, scales to zero | Free within the monthly grant |
| `frontend/` operator console | Azure Static Web Apps, Free plan | Free |
| `gate/` simulator and its API-key proxy | Azure Static Web Apps, Free plan, with a managed Function | Free |
| Database | Neon, free plan | Free |
| Docker images | GitHub Container Registry (`ghcr.io`), public | Free |
| Deployments | GitHub Actions (`.github/workflows/deploy-staging.yml`) | Free |

**Free-tier trade-offs:** after about 15 minutes with no traffic, the API scales to zero. The next request then has a cold start of about 10–20 seconds, and Neon adds about 1 second while it wakes up.

---

## Current staging environment

Set up on 2026-12-03.

### URLs and logins

| App | URL |
| --- | --- |
| Operator console | https://ambitious-pond-0eb88050f.8.azurestaticapps.net |
| Gate simulator | https://witty-river-08c9d2b0f.8.azurestaticapps.net |
| API | https://ca-parkin-api-staging.happybeach-7489c534.germanywestcentral.azurecontainerapps.io |

| Login | Password | Role |
| --- | --- | --- |
| `admin@parkin.local` | same as dev (see root `CLAUDE.md`) | SystemAdmin |
| `operator@parkin.local` | same as dev (see root `CLAUDE.md`) | Operator |

Staging deliberately reuses the dev passwords because it holds only test data. Anyone who finds the URLs can log in, so never put real data in it.

### Where everything lives

| What | Name | Details |
| --- | --- | --- |
| Azure account | Personal account, subscription "Azure subscription 1" | **Not** the work "TestTenantSubscription". Check with `az account show` before running any `az` command. |
| Resource group | `rg-parkin-staging` | Created in Germany West Central. It holds only the four resources below. |
| Operator console | Static Web App `parkin-console-staging` | Free plan, East US 2 (West Europe refuses new free customers; the site is served from a global CDN either way) |
| Gate simulator | Static Web App `parkin-gate-staging` | Free plan, East US 2, with a managed Node 22 Function in `gate/api/` |
| Container Apps environment | `cae-parkin-staging` | Germany West Central (Frankfurt, next to Neon), Consumption profile only, no Log Analytics workspace |
| API | Container App `ca-parkin-api-staging` | 0.25 vCPU / 0.5 GiB, min 0 / max 1 replicas, port 8080, external ingress |
| Database | Neon project `parkin` (`orange-firefly-92014976`) | Branch `production`, database `parkin`, owner `neondb_owner`, Postgres 18, AWS Frankfurt, direct (non-pooled) host |
| Docker image | `ghcr.io/deivydaskim/parkin-api:<commit sha>` | Public, inheriting the repo's visibility, so Azure pulls it without a token |
| Deploy identity | Service principal `parkin-staging-github` | Contributor on `rg-parkin-staging` only. Secret created 2026-12-03, **expires about 2027-12-03**. |
| Budget alert | `parkin-staging-1usd` | $1/month on the subscription. Emails the account owner when actual or forecast cost reaches $1. |

Seeded data: the roles, both logins, the demo lot `Demo Parking - Central` and its three drivers with plates `ONA-001`, `JON-002` and `RUT-003`, plus one API key named "Gate simulator" scoped to the demo lot.

---

## Configuration reference

Secrets are marked 🔒. Their values live only where the table says, never in the repo.

### API: Container App `ca-parkin-api-staging`

| Name | Value | Purpose |
| --- | --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Staging` | Loads `appsettings.Staging.json`: seeds demo data and sends the login cookie with `SameSite=None` (the console and the API are on different domains) |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` | The API sees the original `https` request behind Azure's ingress |
| `ConnectionStrings__AppDb` | `secretref:appdb` 🔒 | Neon connection string in Npgsql format (`Host=…;Database=parkin;Username=neondb_owner;Password=…;SSL Mode=Require`) |
| `SeedAdmin__Password` | `secretref:admin-password` 🔒 | Password for `admin@parkin.local`, used only when the user doesn't exist yet |
| `SeedOperator__Password` | `secretref:operator-password` 🔒 | Password for `operator@parkin.local`, same rule |
| `Cors__AllowedOrigins__0` | The console URL | Lets the console call the API with the cookie. Must match exactly: https, no trailing slash. |

Settings in `appsettings.Staging.json` (committed):

| Key | Value |
| --- | --- |
| `DatabaseOptions:SeedDemoData` | `true` |
| `DatabaseOptions:RecreateOnStartup` | `false` |
| `SeedOperator:Email` | `operator@parkin.local` |
| `AuthCookie:SameSite` | `None` |

### Gate: Static Web App `parkin-gate-staging` app settings (server side)

These are read only by the Function in `gate/api/`, never by the browser.

| Name | Value |
| --- | --- |
| `PARKIN_API_URL` | The API URL |
| `GATE_API_KEY` 🔒 | The lot-scoped key from `gate:setup` (a local copy is in the git-ignored `gate/.env.staging.local`) |

### GitHub Actions: repository `deivydaskim/parkin`

| Secret 🔒 | Holds |
| --- | --- |
| `AZURE_CREDENTIALS` | Service principal JSON (`clientId`, `clientSecret`, `subscriptionId`, `tenantId`) from `az ad sp create-for-rbac --json-auth` |
| `AZURE_SWA_FRONTEND_TOKEN` | Deployment token of `parkin-console-staging` |
| `AZURE_SWA_GATE_TOKEN` | Deployment token of `parkin-gate-staging` |

| Variable | Value | Used for |
| --- | --- | --- |
| `STAGING_ENABLED` | `true` | Turns the workflow on. Any other value makes pushes skip the staging jobs. |
| `AZURE_RESOURCE_GROUP` | `rg-parkin-staging` | `az containerapp update` |
| `AZURE_CONTAINER_APP` | `ca-parkin-api-staging` | `az containerapp update` |
| `STAGING_API_URL` | The API URL | `VITE_API_BASE_URL` for the console build |
| `STAGING_GATE_LOT_ID` | Id of `Demo Parking - Central` | `VITE_GATE_LOT_ID` for the gate build |
| `STAGING_GATE_LOT_NAME` | `Demo Parking - Central` | `VITE_GATE_LOT_NAME` |
| `STAGING_GATE_DEMO_PLATES` | JSON array of `{ plate, driverName }` | `VITE_DEMO_PLATES` |

The `VITE_*` values are compiled into the public JavaScript bundles, so they must never hold secrets.

### How a deploy works

Every push to `main`, or a manual run (`gh workflow run deploy-staging.yml`), runs three jobs in parallel:

1. **API:** builds `backend/Dockerfile`, pushes `ghcr.io/deivydaskim/parkin-api:<sha>`, logs in with `AZURE_CREDENTIALS`, and runs `az containerapp update --image …`. On startup the API applies pending EF migrations to Neon and seeds anything missing.
2. **Console:** `pnpm build` in `frontend/` with `VITE_API_BASE_URL`, then uploads `frontend/dist` to `parkin-console-staging`.
3. **Gate:** `pnpm build` in `gate/` with the `VITE_GATE_*` values, then uploads `gate/dist` plus the Function in `gate/api/` to `parkin-gate-staging`.

---

## Rebuilding it from scratch

Follow these steps to recreate staging, for example in a new subscription. Every command is PowerShell, run from the repository root **in one terminal session**, because later steps reuse variables like `$rg` and `$apiUrl`. The names match the current environment; the URLs will differ.

### 0. What you need

- An **Azure free account** (azure.microsoft.com/free). Signing up asks for a card, but you are not charged unless you upgrade to pay-as-you-go.
- The **Azure CLI**. Install it with `winget install Microsoft.AzureCLI`, or the MSI from Microsoft if `winget` isn't available.
- The **GitHub CLI**. Install it with `winget install GitHub.cli`, or download the Windows zip from https://github.com/cli/cli/releases, check it against the release's `checksums.txt`, and put `bin\gh.exe` on your PATH.
- The **Neon CLI**: `npm i -g neon@latest`.
- Admin access to the GitHub repository.

Sign in to all three:

```powershell
az login
```

```powershell
gh auth login --hostname github.com --git-protocol https --web
```

```powershell
neon login
```

If you have several Azure accounts, check that the right one is active, and switch with `az account set --subscription "<name or id>"`:

```powershell
az account show --query "{subscription:name, user:user.name}" -o table
```

### 1. Budget alert

This sends an email to your account when actual or forecast cost reaches $1 in a month. The JSON goes through a file because Windows PowerShell 5.1 strips quotes from JSON passed as an argument.

```powershell
$subscriptionId = az account show --query id -o tsv
$email = az account show --query user.name -o tsv
$budget = '{"properties":{"category":"Cost","amount":1,"timeGrain":"Monthly","timePeriod":{"startDate":"2026-12-01T00:00:00Z","endDate":"2028-12-01T00:00:00Z"},"notifications":{"actual_over_100":{"enabled":true,"operator":"GreaterThanOrEqualTo","threshold":100,"thresholdType":"Actual","contactEmails":["EMAIL"]},"forecast_over_100":{"enabled":true,"operator":"GreaterThanOrEqualTo","threshold":100,"thresholdType":"Forecasted","contactEmails":["EMAIL"]}}}}'
[IO.File]::WriteAllText("$PWD\budget.json", $budget.Replace('EMAIL', $email))
az rest --method put --url "https://management.azure.com/subscriptions/$subscriptionId/providers/Microsoft.Consumption/budgets/parkin-staging-1usd?api-version=2023-05-01" --body "@budget.json" --output none
Remove-Item budget.json
```

Set `startDate` to the first day of the current month.

### 2. Database: Neon

Create a Neon project in an EU region, for example AWS Frankfurt, then add the `parkin` database:

```powershell
neon databases create --project-id <project-id> --branch production --name parkin --owner-name neondb_owner
```

Use the **direct** connection, whose host does **not** contain `-pooler`. EF Core migrations take a lock that Neon's pooler doesn't support. `neon cs` returns the direct connection by default.

This reads the connection string and converts it to Npgsql format without printing the password:

```powershell
$neonUri = [Uri](neon cs production --project-id <project-id> --database-name parkin | Select-String '^postgres' | Select-Object -Last 1).Line
$neonUser, $neonPassword = $neonUri.UserInfo.Split(':', 2)
$neonConnection = "Host=$($neonUri.Host);Database=parkin;Username=$neonUser;Password=$([Uri]::UnescapeDataString($neonPassword));SSL Mode=Require"
$neonUri.Host
```

### 3. Resource group and Static Web Apps

```powershell
az extension add --name containerapp --upgrade
```

```powershell
az provider register --namespace Microsoft.App --wait; az provider register --namespace Microsoft.Web --wait; az provider register --namespace Microsoft.OperationalInsights --wait
```

```powershell
$rg = "rg-parkin-staging"; $location = "germanywestcentral"; $swaLocation = "eastus2"
```

```powershell
az group create --name $rg --location $location --output none
```

Static Web Apps exist only in a few regions, and West Europe refuses new free customers, hence East US 2:

```powershell
az staticwebapp create --name parkin-console-staging --resource-group $rg --location $swaLocation --sku Free --output none
```

```powershell
az staticwebapp create --name parkin-gate-staging --resource-group $rg --location $swaLocation --sku Free --output none
```

```powershell
$consoleUrl = "https://" + (az staticwebapp show --name parkin-console-staging --resource-group $rg --query defaultHostname -o tsv)
$gateUrl = "https://" + (az staticwebapp show --name parkin-gate-staging --resource-group $rg --query defaultHostname -o tsv)
$consoleUrl; $gateUrl
```

### 4. API: Container Apps

The environment goes in Germany West Central, the same city as the Neon database. Logs go to the console only (`--logs-destination none`), so no paid Log Analytics workspace is created.

```powershell
az containerapp env create --name cae-parkin-staging --resource-group $rg --location $location --logs-destination none --output none
```

Choose the staff passwords. The current staging uses the dev passwords. Use strong ones instead if the environment might ever hold anything real. They need an uppercase letter, a lowercase letter, a digit and a symbol.

```powershell
$adminPassword = "<admin password>"
$operatorPassword = "<operator password>"
```

The app starts on Microsoft's public sample image, which also listens on port 8080. The first workflow run replaces it with Parkin.

```powershell
az containerapp create `
  --name ca-parkin-api-staging `
  --resource-group $rg `
  --environment cae-parkin-staging `
  --image mcr.microsoft.com/dotnet/samples:aspnetapp `
  --target-port 8080 --ingress external `
  --min-replicas 0 --max-replicas 1 `
  --cpu 0.25 --memory 0.5Gi `
  --secrets "appdb=$neonConnection" "admin-password=$adminPassword" "operator-password=$operatorPassword" `
  --env-vars "ASPNETCORE_ENVIRONMENT=Staging" "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true" "ConnectionStrings__AppDb=secretref:appdb" "SeedAdmin__Password=secretref:admin-password" "SeedOperator__Password=secretref:operator-password" "Cors__AllowedOrigins__0=$consoleUrl" `
  --output none
```

```powershell
$apiUrl = "https://" + (az containerapp show --name ca-parkin-api-staging --resource-group $rg --query properties.configuration.ingress.fqdn -o tsv)
$apiUrl
```

**Private repository?** A public repo's image is public automatically. For a private repo, either make the package public once after the first workflow run (GitHub → your profile → **Packages → parkin-api → Package settings → Change visibility**), or create a classic token with only `read:packages` and add `--registry-server ghcr.io --registry-username <github user> --registry-password <token>` to the `az containerapp create` command.

### 5. Seed the database and create the gate's API key

The gate needs a lot-scoped API key and the demo lot's id, and both live in the database. The quickest way is to run the API on your machine against the same Neon database: it applies the migrations and seeds exactly what Azure would. Then run the gate's setup script against it. `--out` keeps your local `gate/.env.local` untouched.

Start the API in one terminal:

```powershell
$env:ConnectionStrings__AppDb = $neonConnection; $env:ASPNETCORE_ENVIRONMENT = "Staging"; $env:ASPNETCORE_URLS = "http://localhost:5099"; $env:SeedAdmin__Password = $adminPassword; $env:SeedOperator__Password = $operatorPassword; dotnet run --project backend/src/Parkin.Api --no-launch-profile
```

When it logs `Now listening on: http://localhost:5099`, run this in a second terminal (set `$adminPassword` there too), then stop the API with Ctrl+C:

```powershell
Push-Location gate; $env:PARKIN_API_URL = "http://localhost:5099"; $env:PARKIN_ADMIN_PASSWORD = $adminPassword; pnpm gate:setup --out .env.staging.local; Remove-Item Env:PARKIN_API_URL, Env:PARKIN_ADMIN_PASSWORD; Pop-Location
```

If the API is already running in Azure, you can point `PARKIN_API_URL` at `$apiUrl` instead and skip the local API.

`gate/.env.staging.local` holds a live API key. It is git-ignored; keep it or delete it, but don't commit it.

The API key goes to the gate's **server-side** Function settings, never into the browser bundle:

```powershell
$gateEnv = Get-Content gate/.env.staging.local -Encoding UTF8 | ConvertFrom-StringData
az staticwebapp appsettings set --name parkin-gate-staging --resource-group $rg --setting-names "PARKIN_API_URL=$apiUrl" "GATE_API_KEY=$($gateEnv.GATE_API_KEY)" --output none
```

### 6. Connect GitHub Actions

Create a service principal that can manage **only** the staging resource group, and store it directly as a secret. It goes through a pipe, so it never appears on screen:

```powershell
$subscriptionId = az account show --query id -o tsv
az ad sp create-for-rbac --name parkin-staging-github --role contributor --scopes "/subscriptions/$subscriptionId/resourceGroups/$rg" --json-auth --only-show-errors | Out-String | gh secret set AZURE_CREDENTIALS
```

```powershell
gh secret set AZURE_SWA_FRONTEND_TOKEN --body (az staticwebapp secrets list --name parkin-console-staging --resource-group $rg --query properties.apiKey -o tsv)
gh secret set AZURE_SWA_GATE_TOKEN --body (az staticwebapp secrets list --name parkin-gate-staging --resource-group $rg --query properties.apiKey -o tsv)
```

```powershell
gh variable set AZURE_RESOURCE_GROUP --body $rg
gh variable set AZURE_CONTAINER_APP --body ca-parkin-api-staging
gh variable set STAGING_API_URL --body $apiUrl
gh variable set STAGING_GATE_LOT_ID --body $gateEnv.VITE_GATE_LOT_ID
gh variable set STAGING_GATE_LOT_NAME --body $gateEnv.VITE_GATE_LOT_NAME
```

The demo plates are JSON, which Windows PowerShell 5.1 would damage as an argument, so they go through a dotenv file:

```powershell
[IO.File]::WriteAllText("$PWD\plates.env", "STAGING_GATE_DEMO_PLATES=" + $gateEnv.VITE_DEMO_PLATES); gh variable set --env-file plates.env; Remove-Item plates.env
```

Check that the value still has its quotes, then turn the workflow on:

```powershell
gh variable get STAGING_GATE_DEMO_PLATES
```

```powershell
gh variable set STAGING_ENABLED --body true
```

### 7. First deployment

Push to `main`, or start the workflow by hand:

```powershell
gh workflow run deploy-staging.yml
```

```powershell
gh run watch
```

When all three jobs are green, check the API. A `401` is expected and means it's running and you're just not logged in:

```powershell
curl.exe -s -o NUL -w "%{http_code}`n" "$apiUrl/auth/me"
```

Then open `$consoleUrl` and log in, and open `$gateUrl` and send a car through.

---

## Day to day

- **Deploy:** push to `main`. The workflow builds and deploys all three apps.
- **Redeploy without a code change:**

  ```powershell
  gh workflow run deploy-staging.yml
  ```

- **API logs:**

  ```powershell
  az containerapp logs show --name ca-parkin-api-staging --resource-group rg-parkin-staging --follow
  ```

- **Change a setting:**

  ```powershell
  az containerapp update --name ca-parkin-api-staging --resource-group rg-parkin-staging --set-env-vars "Cors__AllowedOrigins__0=https://example.com"
  ```

- **Change a secret:** run `az containerapp secret set ...`, then restart the app with `az containerapp revision restart ...`.
- **Reset the data:** delete and recreate the `parkin` database in Neon, then repeat step 5. The API key and the lot id change, so update `GATE_API_KEY` and `STAGING_GATE_LOT_ID`, then redeploy.
- **Delete everything in Azure:**

  ```powershell
  az group delete --name rg-parkin-staging
  ```

  Also delete the budget and the service principal if you're removing staging for good.

### Things that expire

| What | When | Fix |
| --- | --- | --- |
| Service principal secret (`AZURE_CREDENTIALS`) | About 2027-12-03 (1 year) | Run the `az ad sp create-for-rbac ... \| gh secret set AZURE_CREDENTIALS` line from step 6 again. It resets the secret. |
| Budget `parkin-staging-1usd` | 2028-12-01 | Run step 1 again with new dates |
| GitHub `read:packages` token (private repo only) | The expiry you chose | `az containerapp registry set --name ca-parkin-api-staging --resource-group rg-parkin-staging --server ghcr.io --username <user> --password <new token>` |

---

## Staying at $0

Already set up:

- Container Apps on the Consumption plan, min replicas `0`, `0.25` vCPU, with no Log Analytics workspace.
- Images in `ghcr.io`, **not** Azure Container Registry (about $5/month).
- Postgres on Neon, **not** an Azure Postgres server (free for 12 months, then about $15/month).

Don't add these without checking the price:

- An Azure Container Registry, Azure Database for PostgreSQL, Front Door, Application Insights, or a Container Apps "Dedicated" workload profile.
- `azd up` with `Parkin.AspireHost`. It provisions a container registry and runs Postgres as an always-on container.
- `--min-replicas 1` on the API, which keeps it billed 24/7.

Check **Cost Management → Cost analysis** after the first few days. It should show $0.00.

---

## Troubleshooting

| Symptom | Cause / fix |
| --- | --- |
| First request takes about 20 seconds | Cold start after scale-to-zero. Normal on the free setup. |
| Gate shows "Request timed out" | The API was asleep. Retry, or open the operator console first to wake it. |
| Console shows a CORS error | `Cors__AllowedOrigins__0` must exactly match the console URL (https, no trailing slash). |
| Login succeeds but you land back on the login page | The browser blocked the cross-site cookie. Safari blocks these, so use Chrome, Edge or Firefox. A custom domain with `console.` and `api.` subdomains of one domain avoids this. |
| Login fails with 401 | Seed users are created only when they don't exist yet. If you changed `SeedAdmin__Password` later, reset the data or change the password from an existing admin account. |
| `az staticwebapp create` fails with "region is currently not accepting new customers" | Use another Static Web Apps region: `eastus2`, `centralus`, `westus2` or `eastasia`. |
| API job fails at `azure/login` with "Not all values are present" | `AZURE_CREDENTIALS` is empty or isn't valid JSON. Run the `create-for-rbac` line from step 6 again. |
| API job fails at `az containerapp update` | The service principal expired, or `AZURE_RESOURCE_GROUP` / `AZURE_CONTAINER_APP` don't match. |
| Container won't start (`ImagePullBackOff` in logs) | The image is private. Make the package public, or add a `read:packages` token (step 4). |
| Gate returns "Gate proxy is not configured" | `PARKIN_API_URL` / `GATE_API_KEY` are missing in the gate Static Web App's settings (step 5). |
| Gate returns 401 from the API | The API key was revoked or belongs to another lot. Repeat step 5 and update `GATE_API_KEY`. |
| A GitHub variable holding JSON lost its quotes (`[{plate:ONA-001,…}]`) | Windows PowerShell 5.1 strips quotes from arguments to programs. Use the dotenv-file command from step 6, or PowerShell 7. |
| `az` in **Git Bash** returns nothing or "MissingSubscription" for `--scopes /subscriptions/...` | Git Bash rewrites arguments that start with `/` into Windows paths. Run `export MSYS_NO_PATHCONV=1` first, or use PowerShell. |
| Logs show `libgssapi_krb5.so.2: cannot open shared object file` | Harmless. Npgsql probes for Kerberos support and falls back to normal password login. |

---

## What the project changes for staging

- `backend/Dockerfile` and `backend/.dockerignore`: builds the API image, which listens on port 8080 and runs as a non-root user.
- `backend/src/Parkin.Api/appsettings.Staging.json`: staging defaults (demo data, `SameSite=None` cookie).
- `AuthCookie:SameSite` setting (`AuthConfig.cs`): outside Development the cookie stays `Strict` unless configured otherwise.
- Data Protection keys are stored in Postgres (`DataProtectionKeys` table, migration `AddDataProtectionKeys`), so logins survive container restarts and scale-to-zero.
- `System.Security.Cryptography.Pkcs` pinned to a patched version: a vulnerability advisory on the version pulled in by `Microsoft.EntityFrameworkCore.Design` was failing restore.
- `gate/pnpm-workspace.yaml`: allows esbuild's install script, which pnpm 12 otherwise blocks with `ERR_PNPM_IGNORED_BUILDS`, failing CI installs.
- `frontend/public/staticwebapp.config.json` and `gate/public/staticwebapp.config.json`: SPA fallback routing, plus the gate's Function runtime.
- `gate/api/`: the Azure Function that replaces the Vite dev proxy and adds `X-Api-Key` on the server side.
- `gate/scripts/setup.ts`: new `--out <file>` option.
- `.github/workflows/deploy-staging.yml`: the deployment workflow.
