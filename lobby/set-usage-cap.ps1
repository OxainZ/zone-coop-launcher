# Turn on the relay spending cap: the lobby stops handing out relay passes once this
# month's relay traffic passes TURN_CAP_GB (wrangler.jsonc, default 800 of the 1,000 GB
# free allowance). Direct connections are never affected.
#
# 1. Cloudflare dashboard -> My Profile -> API Tokens -> Create Token -> Custom token.
#    Permission: Account / Account Analytics / Read. Account Resources: your account.
# 2. Run:  powershell -ExecutionPolicy Bypass -File set-usage-cap.ps1
#    and paste the token when asked (not echoed, not saved anywhere but the lobby's secrets).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$account = 'e6da71f05e8f26371c62d52d8ffab248'
$secure = Read-Host 'Analytics API token' -AsSecureString
$token = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)).Trim()
if (-not $token) { throw 'No token given.' }

# The same query the lobby makes: this month's relay egress for the account.
$now  = (Get-Date).ToUniversalTime()
$from = $now.ToString('yyyy-MM-01'); $to = $now.ToString('yyyy-MM-dd')
$query = "{ viewer { accounts(filter: { accountTag: `"$account`" }) { callsTurnUsageAdaptiveGroups(limit: 1, filter: { date_geq: `"$from`", date_leq: `"$to`" }) { sum { egressBytes } } } } }"
$body = @{ query = $query } | ConvertTo-Json -Compress
$r = Invoke-RestMethod -Method Post -Uri 'https://api.cloudflare.com/client/v4/graphql' `
    -Headers @{ Authorization = "Bearer $token" } -ContentType 'application/json' -Body $body
if ($r.errors) { throw "Cloudflare refused the usage query: $($r.errors | ConvertTo-Json -Compress)" }
$bytes = 0
foreach ($row in $r.data.viewer.accounts[0].callsTurnUsageAdaptiveGroups) { $bytes += [double]$row.sum.egressBytes }
Write-Host ("Token works. Relay traffic this month: {0:N2} GB" -f ($bytes / 1e9)) -ForegroundColor Green

$token | npx wrangler secret put CF_ANALYTICS_TOKEN
$token = $null
npx wrangler deploy
$status = Invoke-RestMethod 'https://zone-lobby.oxainz.workers.dev/relay'
Write-Host "Lobby relay status: $($status.relay)" -ForegroundColor $(if ($status.relay -eq 'on') { 'Green' } else { 'Yellow' })
if ($status.relay -eq 'on') { Write-Host 'Spending cap is active.' -ForegroundColor Green }
