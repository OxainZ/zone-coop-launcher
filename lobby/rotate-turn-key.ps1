# Point the lobby at a new Cloudflare TURN key, then check it.
#
# 1. Cloudflare dashboard -> Realtime -> TURN Server -> Create (name it e.g. zone-relay-2).
#    Keep the page open: it shows the Turn Token ID and the API Token once.
# 2. Run:  powershell -ExecutionPolicy Bypass -File rotate-turn-key.ps1
#    and paste the two values when asked (the token is not echoed or saved anywhere).
# 3. When it says the relay works, delete the OLD key ("zone-relay") in the dashboard.
#
# Games already running keep their current relay pass until they reconnect; new
# connections use the new key at once.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$id = Read-Host 'Turn Token ID (new key)'
$secure = Read-Host 'API Token (new key)' -AsSecureString
$secret = [Runtime.InteropServices.Marshal]::PtrToStringBSTR([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
if (-not $id.Trim() -or -not $secret.Trim()) { throw 'Both values are needed.' }

# Check the key works before switching the lobby to it.
$r = Invoke-WebRequest -UseBasicParsing -Method Post `
    -Uri "https://rtc.live.cloudflare.com/v1/turn/keys/$($id.Trim())/credentials/generate-ice-servers" `
    -Headers @{ Authorization = "Bearer $($secret.Trim())" } -ContentType 'application/json' -Body '{"ttl":60}'
if ($r.StatusCode -ne 201 -and $r.StatusCode -ne 200) { throw "Cloudflare refused the key (HTTP $($r.StatusCode))." }
Write-Host 'New key works.' -ForegroundColor Green

# Piped to wrangler: never on the command line, never in a file.
$id.Trim()     | npx wrangler secret put TURN_KEY_ID
$secret.Trim() | npx wrangler secret put TURN_KEY_SECRET
$secret = $null

# Secrets reach the running lobby on its next start; a deploy makes that immediate.
npx wrangler deploy
node test/smoke.mjs https://zone-lobby.oxainz.workers.dev
node test/turn.mjs https://zone-lobby.oxainz.workers.dev
if ($LASTEXITCODE -eq 0) { Write-Host 'Lobby hands out passes from the new key. Now delete the old key in the dashboard.' -ForegroundColor Green }
