<#
  Practises losing the database, on a separate copy with made-up people and no internet. About 4 minutes.

    .\scripts\restore-test.ps1

  People work, a backup is made (db\backup.sh), work goes on, the database is destroyed, the backup is put back
  (db\restore.sh, after-restore), and everything is compared: every row, every rule and right, and what people see.
  Needs Docker. Your own database is not touched, and nothing of the copy stays.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path ([IO.Path]::GetTempPath()) ('midiora-restore-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory $out
# Only for this copy, which is gone afterwards.
$env:RESTORE_PASSWORD = 'Restore-' + [guid]::NewGuid().ToString('N')
$env:RESTORE_OUT = $out
$bad = @()

function Invoke-Compose([string[]]$Arguments) {
    # Not the .env of the project: this has nothing to do with that copy. Through cmd: PowerShell 5 takes any warning line for an error.
    $line = ($Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + $_.Replace('"', '\"') + '"' } else { $_ } }) -join ' '
    cmd /c "docker compose --env-file `"$root\tests\Scan\empty.env`" --progress quiet -p midiora-restore -f `"$root\tests\Restore\compose.yml`" $line 2>&1" | Out-Host
    $script:code = $LASTEXITCODE
}
function Step([string]$What, [string[]]$Arguments) { Invoke-Compose $Arguments; if ($code -ne 0) { throw "$What failed." } }
function Check([bool]$Ok, [string]$What) { Write-Host "  $(if ($Ok) { 'ok   ' } else { 'WRONG' }) $What"; if (-not $Ok) { $script:bad += $What } }
function Refused([string]$What, [string]$Command) { Invoke-Compose 'exec', '-T', 'db', 'bash', '-c', $Command; Check ($code -ne 0) "refused: $What" }

docker build -q --build-arg DEV_TOOLS=true -f "$root\Maentl\Dockerfile" -t midiora-restore-api $root
if ($LASTEXITCODE -ne 0) { throw 'Building Midiora failed.' }
try {
    # The certificate of the server's keys: kept apart from the database, so it survives.
    $rsa = [Security.Cryptography.RSACng]::new(3072)
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=practice', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1), [DateTimeOffset]::Now.AddDays(1))
    [IO.File]::WriteAllBytes("$out\keys.pfx", $certificate.Export('Pfx', $env:RESTORE_PASSWORD))

    Write-Host "`n1. People work"
    Step 'Starting the database' 'up', '-d', '--wait', 'db'
    Step 'Starting Midiora' 'up', '-d', 'api'
    Step 'Working' 'run', '--rm', 'people', 'before'
    # Something to time it with.
    Step 'Filling' 'exec', '-T', 'db', 'psql', '-q', '-v', 'ON_ERROR_STOP=1', '-f', '/practice/fill.sql'
    Step 'Stopping Midiora' 'stop', 'api' # so that nothing changes between the backup and what it is compared with

    Write-Host "`n2. The backup"
    Step 'Reading the database' 'exec', '-T', 'db', 'bash', '-c', 'bash /practice/fingerprint.sh > /out/before.txt'
    $clock = [Diagnostics.Stopwatch]::StartNew()
    Step 'The backup' 'exec', '-T', 'db', 'bash', '/db/backup.sh', '/out/midiora.dump'
    $backup = $clock.Elapsed.TotalSeconds
    Refused 'writing over an older backup' 'bash /db/backup.sh /out/midiora.dump'

    Write-Host "`n3. Work goes on, and then the database is gone"
    Step 'Starting Midiora' 'start', 'api'
    Step 'Working on' 'run', '--rm', 'people', 'later'
    Step 'Destroying the database' 'rm', '-sfv', 'api', 'db'

    Write-Host "`n4. The restore, in a new and empty database"
    Step 'Starting a new database' 'up', '-d', '--wait', 'db'
    Refused 'half a backup' 'head -c 200000 /out/midiora.dump > /tmp/half.dump; (cd /tmp && sha256sum half.dump > half.dump.sha256); bash /db/restore.sh /tmp/half.dump'
    Refused 'a file that was changed' 'cp /out/midiora.dump /tmp/x.dump; echo x >> /tmp/x.dump; sed s/midiora/x/ /out/midiora.dump.sha256 > /tmp/x.dump.sha256; bash /db/restore.sh /tmp/x.dump'
    $clock.Restart()
    Step 'The restore' 'exec', '-T', 'db', 'bash', '/db/restore.sh', '/out/midiora.dump'
    $restore = $clock.Elapsed.TotalSeconds
    Step 'Reading the database' 'exec', '-T', 'db', 'bash', '-c', 'bash /practice/fingerprint.sh > /out/after.txt'
    $difference = @(Compare-Object (Get-Content "$out\before.txt") (Get-Content "$out\after.txt"))
    Check ($difference.Count -eq 0) "every row, rule, right and function is the same ($((Get-Content "$out\before.txt").Count) lines compared)"
    $difference | Select-Object -First 20 | Out-Host
    Refused 'a second restore over the first' 'bash /db/restore.sh /out/midiora.dump'
    Step 'after-restore' 'run', '--rm', 'api', 'after-restore'
    Step 'Starting Midiora' 'up', '-d', 'api'
    $total = $clock.Elapsed.TotalSeconds

    Write-Host "`n5. People come back"
    Invoke-Compose 'run', '--rm', 'people', 'after'
    if ($code -ne 0) { $bad += 'what people see after the restore' }
    Write-Host ("`nBackup {0:0} s, {1:0.0} MB. Restore {2:0} s; {3:0} s until Midiora runs again." -f $backup, ((Get-Item "$out\midiora.dump").Length / 1MB), $restore, $total)
}
catch { $bad += "$_"; Invoke-Compose 'logs', '--tail', '15', 'api' }
finally {
    Invoke-Compose 'down', '-v', '--timeout', '1'
    Remove-Item -Recurse -Force $out
    Remove-Item Env:RESTORE_PASSWORD, Env:RESTORE_OUT
}
if ($bad) { $bad | ForEach-Object { Write-Host "Wrong: $_" -ForegroundColor Yellow }; exit 1 }
Write-Host 'Everything came back.' -ForegroundColor Green
