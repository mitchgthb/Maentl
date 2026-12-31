<#
  Many users at once, on a separate copy with made-up people and no internet. About 5 minutes.

    .\scripts\load-test.ps1

  Two firms of 100 people with half a year of work behind them, on a server of 2 processors and 1 GB: they sign in,
  work, and click at the same moment. Checks that nobody is refused or waits long, sees something of someone else, or
  loses anything. Needs Docker. Your own database is not touched, and nothing of the copy stays.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
# Only for this copy, which is gone afterwards.
$env:LOAD_PASSWORD = 'Load-' + [guid]::NewGuid().ToString('N')
$ok = $false

function Invoke-Compose([string]$Arguments) {
    # Not the .env of the project. Through cmd: PowerShell 5 takes any warning line for an error.
    cmd /c "docker compose --env-file `"$root\tests\Scan\empty.env`" --progress quiet -p midiora-load -f `"$root\tests\Load\compose.yml`" $Arguments 2>&1" | Out-Host
    $script:code = $LASTEXITCODE
}
function Step([string]$What, [string]$Arguments) { Invoke-Compose $Arguments; if ($code -ne 0) { throw "$What failed." } }

docker build -q --build-arg DEV_TOOLS=true -f "$root\Maentl\Dockerfile" -t midiora-load-api $root
if ($LASTEXITCODE -ne 0) { throw 'Building Midiora failed.' }
try {
    Step 'Starting the database' 'up -d --wait db'
    Step 'Starting Midiora' 'up -d api'
    # The demo team is the last thing Midiora makes when it starts.
    for ($i = 0; ; $i++) {
        cmd /c "docker exec midiora-load-db-1 psql -Atc `"select 1 from \`"TeamMembers\`" limit 1`" 2>nul" | Set-Variable ready
        if ($ready -eq '1') { break }
        if ($i -gt 90) { throw 'Midiora does not start.' }
        Start-Sleep 1
    }
    Step 'Making two firms' 'exec -T db psql -q -o /dev/null -f /fill.sql'
    Invoke-Compose 'run --rm people'
    $ok = $code -eq 0
    docker stats --no-stream --format '  {{.Name}}: {{.MemUsage}}' midiora-load-api-1 midiora-load-db-1
    Invoke-Compose 'logs --no-log-prefix --tail 40 api'
    Invoke-Compose 'exec -T db sh -c "cat /sys/fs/cgroup/memory.peak"'
}
catch { Write-Host "$_" -ForegroundColor Yellow; Invoke-Compose 'logs --tail 15' }
finally {
    Invoke-Compose 'down -v --timeout 1'
    docker rmi midiora-load-api | Out-Null
    Remove-Item Env:LOAD_PASSWORD
}
if (-not $ok) { Write-Host 'Something went wrong with many users at once.' -ForegroundColor Yellow; exit 1 }
Write-Host 'Everyone could work.' -ForegroundColor Green
