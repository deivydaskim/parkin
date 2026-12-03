# Deploying Parkin to a free Azure staging environment

This guide sets up a staging copy of Parkin that costs **$0** to run, on Azure's always-free services plus a free Neon Postgres database.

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
| Docker images | GitHub Container Registry (`ghcr.io`) | Free |
| Deployments | GitHub Actions (`.github/workflows/deploy-staging.yml`) | Free |

**Free-tier trade-offs:** after about 15 minutes with no traffic, the API scales to zero. The next request then has a cold start of about 10–20 seconds, and Neon adds about 1 second while it wakes up.

---

## 0. What you need

- An **Azure free account** (azure.microsoft.com/free). Signing up asks for a card, but you are not charged unless you upgrade to pay-as-you-go.
- The **Azure CLI** (`winget install Microsoft.AzureCLI`) and the **GitHub CLI** (`winget install GitHub.cli`).
- A **Neon** account (neon.tech), free plan.
- Push access to this GitHub repository.

All commands below are PowerShell, run from the repository root. Run them **in one terminal session**, because later steps reuse variables like `$rg` and `$apiUrl`.

---

## 1. Safety net: budget alert

In the Azure portal, go to **Cost Management → Budgets → Add**. Set the scope to your subscription, the amount to **$1** (monthly), and an alert at 100% of actual cost to your email.

If anything ever starts costing money, you'll get an email within a day.

---

## 2. Database: Neon

**Already done:** Neon project `parkin` (`orange-firefly-92014976`, Frankfurt, Postgres 18), branch `production`, database `parkin` owned by `neondb_owner`. All migrations are applied and the demo lot is seeded. The staff users are created by the API on its first start in Azure, using your staging passwords.

To do it again for a new project:

```powershell
npm i -g neon@latest
```

```powershell
neon login
```

```powershell
neon databases create --project-id <project-id> --branch production --name parkin --owner-name neondb_owner
```

Use the **direct** (non-pooled) connection: its host must **not** contain `-pooler`. EF Core migrations take a lock that Neon's pooler does not support. Step 4.2 fetches it with `neon cs`, which returns the direct connection by default.

---

## 3. Azure resource group and Static Web Apps

```powershell
az login
```

```powershell
az extension add --name containerapp --upgrade
```

```powershell
az provider register --namespace Microsoft.App --wait; az provider register --namespace Microsoft.Web --wait
```

```powershell
$rg = "rg-parkin-staging"; $location = "germanywestcentral"; $swaLocation = "eastus2"
```

```powershell
az group create --name $rg --location $location --output none
```

Create the two Static Web Apps on the **Free** plan:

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

---

## 4. API: Azure Container Apps

### 4.1 A GitHub token so Azure can pull the image

GitHub Actions pushes the API image to `ghcr.io` as a **private** package. Azure needs a token to pull it.

On GitHub, go to **Settings → Developer settings → Personal access tokens → Tokens (classic) → Generate new token**. Select only the **`read:packages`** scope and set an expiry, for example one year. Copy the token.

**Or skip the token** (this is how the current staging is set up): leave out the three `--registry-*` options in 4.3, and make the package public once after the first workflow run. On GitHub, go to **your profile → Packages → parkin-api → Package settings → Change visibility → Public**. The image contains no secrets; all settings come from Azure.

### 4.2 Choose staging passwords

The staging site is on the public internet, so **don't reuse the dev passwords** (`Admin!2345`). Pick two strong passwords. They need an uppercase letter, a lowercase letter, a digit and a symbol.

This reads the Neon connection string and converts it to Npgsql format without printing the password:

```powershell
$neonUri = [Uri](neon cs production --project-id orange-firefly-92014976 --database-name parkin | Select-String '^postgres' | Select-Object -Last 1).Line
$neonUser, $neonPassword = $neonUri.UserInfo.Split(':', 2)
$neonConnection = "Host=$($neonUri.Host);Database=parkin;Username=$neonUser;Password=$([Uri]::UnescapeDataString($neonPassword));SSL Mode=Require"
$neonUri.Host
```

The printed host must not contain `-pooler`.

```powershell
$adminPassword = "<strong admin password>"
$operatorPassword = "<strong operator password>"
$githubUser = "<your GitHub username>"
$ghcrToken = "<the read:packages token>"
```

### 4.3 Create the environment and the app

The environment goes in Germany West Central, the same city (Frankfurt) as the Neon database. The Static Web Apps are in East US 2 because new free subscriptions can't create them in West Europe ("region not accepting new customers"). Their sites are served from a global CDN either way.

Logs go to the console only (`--logs-destination none`), so no paid Log Analytics workspace is created.

```powershell
az containerapp env create --name cae-parkin-staging --resource-group $rg --location $location --logs-destination none --output none
```

The app starts on Microsoft's public sample image, which also listens on port 8080. The first GitHub Actions run replaces it with Parkin.

```powershell
az containerapp create `
  --name ca-parkin-api-staging `
  --resource-group $rg `
  --environment cae-parkin-staging `
  --image mcr.microsoft.com/dotnet/samples:aspnetapp `
  --target-port 8080 --ingress external `
  --min-replicas 0 --max-replicas 1 `
  --cpu 0.25 --memory 0.5Gi `
  --registry-server ghcr.io --registry-username $githubUser --registry-password $ghcrToken `
  --secrets "appdb=$neonConnection" "admin-password=$adminPassword" "operator-password=$operatorPassword" `
  --env-vars "ASPNETCORE_ENVIRONMENT=Staging" "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true" "ConnectionStrings__AppDb=secretref:appdb" "SeedAdmin__Password=secretref:admin-password" "SeedOperator__Password=secretref:operator-password" "Cors__AllowedOrigins__0=$consoleUrl" `
  --output none
```

```powershell
$apiUrl = "https://" + (az containerapp show --name ca-parkin-api-staging --resource-group $rg --query properties.configuration.ingress.fqdn -o tsv)
$apiUrl
```

What these settings do:

| Setting | Why |
| --- | --- |
| `--min-replicas 0 --max-replicas 1 --cpu 0.25 --memory 0.5Gi` | Scales to zero when idle, keeping usage inside the free grant |
| `ASPNETCORE_ENVIRONMENT=Staging` | Loads `appsettings.Staging.json`: seeds the demo lot and sends the login cookie with `SameSite=None` (the console and the API are on different domains) |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` | The API sees the original `https` request behind Azure's ingress |
| `Cors__AllowedOrigins__0` | Allows the operator console to call the API with the cookie |
| `SeedAdmin__Password` / `SeedOperator__Password` | Creates `admin@parkin.local` and `operator@parkin.local` with your staging passwords on first start |

---

## 5. Let GitHub Actions deploy

### 5.1 Azure credentials for the workflow

This creates a service principal that can manage **only** the staging resource group:

```powershell
$subscriptionId = az account show --query id -o tsv
az ad sp create-for-rbac --name parkin-staging-github --role contributor --scopes "/subscriptions/$subscriptionId/resourceGroups/$rg" --json-auth > azure-credentials.json
```

### 5.2 Secrets and variables

```powershell
gh auth login
```

```powershell
Get-Content azure-credentials.json -Raw | gh secret set AZURE_CREDENTIALS
Remove-Item azure-credentials.json
```

```powershell
gh secret set AZURE_SWA_FRONTEND_TOKEN --body (az staticwebapp secrets list --name parkin-console-staging --resource-group $rg --query properties.apiKey -o tsv)
gh secret set AZURE_SWA_GATE_TOKEN --body (az staticwebapp secrets list --name parkin-gate-staging --resource-group $rg --query properties.apiKey -o tsv)
```

```powershell
gh variable set AZURE_RESOURCE_GROUP --body $rg
gh variable set AZURE_CONTAINER_APP --body ca-parkin-api-staging
gh variable set STAGING_API_URL --body $apiUrl
gh variable set STAGING_ENABLED --body true
```

`STAGING_ENABLED` turns the workflow on. Until it is `true`, pushes to `main` skip the staging jobs.

### 5.3 First deployment

Push your branch to `main`, or start the workflow by hand:

```powershell
gh workflow run deploy-staging.yml
```

```powershell
gh run watch
```

When the **API** job is green, check that the API is up. A `401` is expected and means the API is running and you're just not logged in:

```powershell
curl.exe -s -o NUL -w "%{http_code}`n" "$apiUrl/auth/me"
```

The first request can take about 20 seconds (cold start plus database migrations).

At this point the **operator console works**: open `$consoleUrl` and log in as `admin@parkin.local` with your staging admin password. The gate simulator still needs step 6.

---

## 6. Connect the gate simulator

The gate needs a lot-scoped API key and the demo lot's id. The existing setup script creates both. `--out` writes the values to a separate file, so your local `gate/.env.local` stays untouched.

```powershell
Push-Location gate; $env:PARKIN_API_URL = $apiUrl; $env:PARKIN_ADMIN_PASSWORD = $adminPassword; pnpm gate:setup --out .env.staging.local; Remove-Item Env:PARKIN_API_URL, Env:PARKIN_ADMIN_PASSWORD; Pop-Location
```

```powershell
$gateEnv = Get-Content gate/.env.staging.local -Encoding UTF8 | ConvertFrom-StringData
```

The API key goes to the gate's **server-side** Function settings, never into the browser bundle:

```powershell
az staticwebapp appsettings set --name parkin-gate-staging --resource-group $rg --setting-names "PARKIN_API_URL=$apiUrl" "GATE_API_KEY=$($gateEnv.GATE_API_KEY)" --output none
```

The lot id, lot name and demo plates are public build-time values:

```powershell
gh variable set STAGING_GATE_LOT_ID --body $gateEnv.VITE_GATE_LOT_ID
gh variable set STAGING_GATE_LOT_NAME --body $gateEnv.VITE_GATE_LOT_NAME
[IO.File]::WriteAllText("$PWD\plates.env", "STAGING_GATE_DEMO_PLATES=" + $gateEnv.VITE_DEMO_PLATES); gh variable set --env-file plates.env; Remove-Item plates.env
```

```powershell
gh workflow run deploy-staging.yml
```

When the run finishes, open `$gateUrl`. Open the operator console first if the API has been idle, so it is awake before the gate's 5-second request timeout.

`gate/.env.staging.local` holds a live API key. It is git-ignored; keep it or delete it, but don't commit it.

---

## 7. Day to day

- **Deploy:** push to `main`. The workflow builds and deploys all three apps.
- **API logs:**

  ```powershell
  az containerapp logs show --name ca-parkin-api-staging --resource-group rg-parkin-staging --follow
  ```

- **Change a setting:**

  ```powershell
  az containerapp update --name ca-parkin-api-staging --resource-group rg-parkin-staging --set-env-vars "Cors__AllowedOrigins__0=https://example.com"
  ```

- **Change a secret:** run `az containerapp secret set ...`, then restart the app with `az containerapp revision restart ...`.
- **Reset the data:** delete and recreate the `parkin` database in Neon. The API runs migrations and seeds again on its next start.
- **Delete everything in Azure:**

  ```powershell
  az group delete --name rg-parkin-staging
  ```

### Things that expire

| What | When | Fix |
| --- | --- | --- |
| Service principal secret (`AZURE_CREDENTIALS`) | 1 year | `az ad sp credential reset --id <appId> --json-auth`, then update the secret |
| GitHub `read:packages` token | The expiry you chose | `az containerapp registry set --name ca-parkin-api-staging --resource-group rg-parkin-staging --server ghcr.io --username <user> --password <new token>` |

---

## 8. Staying at $0

Already set up by this guide:

- Container Apps on the Consumption plan, min replicas `0`, `0.25` vCPU, with no Log Analytics workspace.
- Images in `ghcr.io`, **not** Azure Container Registry (about $5/month).
- Postgres on Neon, **not** an Azure Postgres server (free for 12 months, then about $15/month).

Don't add these without checking the price:

- An Azure Container Registry, Azure Database for PostgreSQL, Front Door, Application Insights, or a Container Apps "Dedicated" workload profile.
- `azd up` with `Parkin.AspireHost`. It provisions a container registry and runs Postgres as an always-on container.
- `--min-replicas 1` on the API, which keeps it billed 24/7.

Check **Cost Management → Cost analysis** after the first few days. It should show $0.00.

---

## 9. Troubleshooting

| Symptom | Cause / fix |
| --- | --- |
| First request takes about 20 seconds | Cold start after scale-to-zero. Normal on the free setup. |
| Gate shows "Request timed out" | The API was asleep. Retry, or open the operator console first to wake it. |
| Console shows a CORS error | `Cors__AllowedOrigins__0` must exactly match `$consoleUrl` (https, no trailing slash). |
| Login succeeds but you land back on the login page | The browser blocked the cross-site cookie. Safari blocks these, so use Chrome, Edge or Firefox. A custom domain with `console.` and `api.` subdomains of one domain avoids this. |
| Login fails with 401 | Seed users are created only on the **first** start. If you changed `SeedAdmin__Password` later, reset the data (see section 7) or change the password from an existing admin account. |
| API job fails at `az containerapp update` | `AZURE_CREDENTIALS` is wrong or expired, or the resource group or app name in the variables doesn't match. |
| Container won't start (`ImagePullBackOff` in logs) | The `ghcr.io` token is missing, expired or lacks `read:packages`. |
| Gate returns "Gate proxy is not configured" | `PARKIN_API_URL` / `GATE_API_KEY` are missing in the gate Static Web App's settings (section 6). |
| Gate returns 401 from the API | The API key was revoked or belongs to another lot. Run section 6 again. |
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
