<#
  The demo: one made-up firm with a week of work, on this computer or on a server. Needs Docker and Git.

    .\scripts\demo.ps1 start        on this computer, at http://localhost:8090 (about 2 minutes)
    .\scripts\demo.ps1 codes        who can sign in, the password and the codes of this moment
    .\scripts\demo.ps1 reset        everything as it was, with work up to yesterday
    .\scripts\demo.ps1 stop         off; start goes on where it was
    .\scripts\demo.ps1 remove       all of it gone

  The same on a server, with HTTPS. Give the server each time, and the address at the first start:

    .\scripts\demo.ps1 start -Server root@51.15.0.0 -Address demo.midiora.nl

  Your own copy of Midiora (port 8080) and its data are not touched.
#>
param(
    [Parameter(Mandatory)][ValidateSet('start', 'codes', 'reset', 'stop', 'remove')][string]$Do,
    [ValidatePattern('^[A-Za-z0-9._-]+@[A-Za-z0-9.:-]+$')][string]$Server,
    [ValidatePattern('^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$')][string]$Address
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
function Test-Done([string]$What) { if ($LASTEXITCODE -ne 0) { throw "$What did not work." } }

if ($Address -and -not $Server) { throw 'An address is for a server: give -Server too.' }
if ($Do -eq 'remove' -and (Read-Host 'Remove the demo, with its people and passwords? Type yes') -ne 'yes') { return }

if ($Do -eq 'start') {
    Write-Host 'Building Midiora...'
    docker build -q --platform linux/amd64 -f "$root\Maentl\Dockerfile" -t midiora-demo-api $root | Out-Null
    Test-Done 'Building Midiora'
}

if (-not $Server) {
    $bash = Join-Path (Split-Path (Split-Path (Get-Command git).Source)) 'bin\bash.exe' # Git's own, not the one of WSL
    & $bash "$root\demo\demo.sh".Replace('\', '/') $Do
    exit $LASTEXITCODE
}

if ($Do -eq 'start') {
    # Only what runs goes to the server: the built program and these files. No source code, and none of your own settings.
    $box = Join-Path ([IO.Path]::GetTempPath()) ('midiora-demo-' + [guid]::NewGuid().ToString('N') + '.tar')
    try {
        docker save -o $box midiora-demo-api; Test-Done 'Packing Midiora'
        Write-Host 'Sending it to the server (a few minutes)...'
        ssh $Server 'umask 077; mkdir -p midiora/demo midiora/db'; Test-Done 'Connecting to the server'
        scp -q $box "${Server}:midiora/api.tar"; Test-Done 'Sending Midiora'
        scp -q "$root\demo\compose.yml" "$root\demo\compose.local.yml" "$root\demo\Caddyfile" "$root\demo\demo.sh" "$root\demo\keys.sh" "$root\demo\fill.mjs" "$root\demo\firm.mjs" "${Server}:midiora/demo/"; Test-Done 'Sending the demo'
        scp -q -r "$root\db\backup.sh" "$root\db\restore.sh" "$root\db\init" "${Server}:midiora/db/"; Test-Done 'Sending the database scripts'
        ssh $Server 'chmod -R a+rX midiora/db && docker load -q -i midiora/api.tar && rm midiora/api.tar'; Test-Done 'Unpacking Midiora'
    }
    finally { if (Test-Path $box) { Remove-Item $box } }
}
ssh $Server "bash midiora/demo/demo.sh $Do $Address"
exit $LASTEXITCODE
