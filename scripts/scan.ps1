<#
  The automatic scan (ZAP) of Midiora, on separate copies with made-up people and no internet. About 15 minutes.

    .\scripts\scan.ps1                       everyone: admin, consultant, a device, nobody signed in, and the control
    .\scripts\scan.ps1 -As admin,control     only these

  The control is a small website with three known holes: when those are not found, the scan itself is broken.
  Needs Docker, and 6 GB of memory for all five at once. The first time it downloads ZAP (392 MB).
  The reports are in TestResults\scan. Everything else is removed at the end.
#>
param([string[]]$As = @('control', 'device', 'anonymous', 'consultant', 'admin'))
$ErrorActionPreference = 'Stop'
$As = @($As -split ',' | Where-Object { $_ }) # started with -File, a list arrives as one text
foreach ($who in $As) { if ($who -notin 'admin', 'consultant', 'device', 'anonymous', 'control') { throw "Unknown: $who. Choose from admin, consultant, device, anonymous, control." } }
$root = Split-Path $PSScriptRoot
$compose = "$root\tests\Scan\compose.yml"
$started = Get-Date
# Only for these copies, which are gone afterwards.
$env:SCAN_PASSWORD = 'Scan-' + [guid]::NewGuid().ToString('N')

function Invoke-Compose([string]$Who, [string[]]$Arguments) {
    $env:SCAN_AS = $Who
    $env:SCAN_OUT = "$root\TestResults\scan\$Who"
    # Not the .env of the project: the scan has nothing to do with that copy.
    docker compose --env-file "$root\tests\Scan\empty.env" --progress quiet -p "midiora-scan-$Who" -f $compose @Arguments
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($Arguments[0]) failed for $Who." }
}

docker build -q --build-arg DEV_TOOLS=true -f "$root\Maentl\Dockerfile" -t midiora-scan-api $root
if ($LASTEXITCODE -ne 0) { throw 'Building Midiora failed.' }
$bad = @()
try {
    foreach ($who in $As) {
        $out = New-Item -ItemType Directory -Force "$root\TestResults\scan\$who"
        Get-ChildItem $out -File | Remove-Item
        Invoke-Compose $who 'up', '-d'
        Write-Host "Scanning: $who"
    }
    foreach ($who in $As) {
        $code = docker wait "midiora-scan-$who-zap-1"
        # Through cmd: PowerShell 5 takes any warning line of a program for an error, and stops.
        cmd /c "docker logs midiora-scan-$who-api-1 > `"$root\TestResults\scan\$who\api.log`" 2>&1"
        $report = "$root\TestResults\scan\$who\report.json"
        if (-not (Test-Path $report)) { $bad += "${who}: the scan stopped (code $code)"; cmd /c "docker logs --tail 5 midiora-scan-$who-zap-1 2>&1"; continue }
        $answers = Get-Content "$root\TestResults\scan\$who\answers.json" -Raw | ConvertFrom-Json
        $alerts = @((Get-Content $report -Raw -Encoding utf8 | ConvertFrom-Json).site | ForEach-Object { $_.alerts })
        $total = ($answers.counts.PSObject.Properties | ForEach-Object { $_.Value.PSObject.Properties.Value } | Measure-Object -Sum).Sum
        Write-Host "`n${who}: $total requests"
        foreach ($alert in $alerts) { Write-Host ("  {0,-24} {1} ({2}x)" -f $alert.riskdesc, $alert.name, $alert.count) }
        if ($who -eq 'control') {
            foreach ($hole in '40012', '6', '40018') { if ($alerts.pluginid -notcontains $hole) { $bad += "control: known hole $hole was not found" } }
            continue
        }
        $answers.failures | Group-Object name, status | ForEach-Object { Write-Host "  Error or slow: $($_.Name) ($($_.Count)x)" }
        if ($alerts | Where-Object { [int]$_.riskcode -ge 2 }) { $bad += "${who}: a finding of medium or high risk" }
        if (@($answers.failures).Count -gt 0) { $bad += "${who}: errors of the server, or answers of more than 5 seconds" }
    }
}
finally {
    foreach ($who in $As) { try { Invoke-Compose $who 'down', '-v' } catch { Write-Warning $_ } }
    Remove-Item Env:SCAN_PASSWORD, Env:SCAN_AS, Env:SCAN_OUT -ErrorAction SilentlyContinue
}
Write-Host ("`n{0:0} minutes. Reports: TestResults\scan" -f ((Get-Date) - $started).TotalMinutes)
if ($bad) { $bad | ForEach-Object { Write-Host "Look at $_" -ForegroundColor Yellow }; exit 1 }
Write-Host 'Nothing of medium or high risk.' -ForegroundColor Green
