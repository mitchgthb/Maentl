<#
.SYNOPSIS
  Runs the tests in three levels (README, "Checks").

    .\scripts\test.ps1                                  quick: a fixed set about access, firms and the rules for code
    .\scripts\test.ps1 -Also SignInTests,TeamTests      quick, plus the tests of what you changed
    .\scripts\test.ps1 browser                          the browser and connection tests, the web app and the extension
    .\scripts\test.ps1 all                              everything, as GitHub does at every push

  Needs the database of docker compose, and the passwords in .env.
#>
param(
    [ValidateSet('quick', 'browser', 'all')][string]$Level = 'quick',
    [string[]]$Also = @()
)
$ErrorActionPreference = 'Stop'
$Also = @($Also -split ',' | Where-Object { $_ }) # started with -File, a list arrives as one text
$root = Split-Path $PSScriptRoot
$started = Get-Date

# Always run: who may do what, firms kept apart, the database's own rules, and the rules for code.
$fixed = 'PermissionMatrixTests', 'SecurityTests', 'DatabaseRulesTests', 'InputValidationTests', 'InputLimitsTests', 'RawSqlTests', 'ProductionBuildTests'
# Heavy: a real browser and hundreds of connections. For changes to the web app, signing in or the server's settings.
$browser = 'WorkingDayTests', 'BrowserAttackTests', 'OriginAttackTests', 'LiveUpdateTests', 'HttpHardeningTests', 'WrongSuggestionTests'

function Stop-WhenFailed([string]$What) {
    if ($LASTEXITCODE -ne 0) { throw "$What failed." }
}

function Invoke-Backend([string[]]$Classes) {
    $filter = @()
    foreach ($class in $Classes) {
        # A renamed or mistyped class would otherwise run nothing without a word.
        if (-not (Get-ChildItem "$root\tests\Maentl.Tests" -Recurse -Filter "$class.cs" | Where-Object FullName -NotMatch '\\(bin|obj)\\')) {
            throw "There is no test class $class."
        }
        $filter += '--filter-class', "*.$class"
    }
    # A skipped test counts as failed: without the database nearly everything would be skipped.
    # Release: its own folder, so that a backend you have running (Debug) does not hold the files.
    dotnet test --project "$root\tests\Maentl.Tests" -c Release --fail-skips on @filter
    Stop-WhenFailed 'The backend tests'
}

function Invoke-Npm([string]$Folder, [string[]]$Scripts) {
    foreach ($script in $Scripts) {
        npm --prefix "$root\$Folder" run $script
        Stop-WhenFailed "$Folder, npm run $script"
    }
}

$settings = @{}
if (Test-Path "$root\.env") {
    foreach ($line in Get-Content "$root\.env") {
        if ($line -match '^\s*([A-Z0-9_]+)\s*=\s*(.*?)\s*$') { $settings[$Matches[1]] = $Matches[2].Trim('"', "'") }
    }
}

$before = $env:MAENTL_TEST_PG
try {
    if (-not $env:MAENTL_TEST_PG) {
        if (-not $settings['POSTGRES_PASSWORD']) { throw 'Set POSTGRES_PASSWORD in .env (see .env.example).' }
        $user = if ($settings['POSTGRES_USER']) { $settings['POSTGRES_USER'] } else { 'maentl' }
        $password = $settings['POSTGRES_PASSWORD'].Replace("'", "''")
        $env:MAENTL_TEST_PG = "Host=localhost;Port=5432;Database=postgres;Username=$user;Password='$password'"

        $probe = New-Object Net.Sockets.TcpClient
        try { $probe.Connect('127.0.0.1', 5432) }
        catch { throw 'The database is not running. Start it with: docker compose up -d db' }
        finally { $probe.Dispose() }
    }

    switch ($Level) {
        'quick' {
            Invoke-Backend (@($fixed + $Also) | Select-Object -Unique)
        }
        'browser' {
            Invoke-Npm 'Maentl.SPA' 'test', 'build'
            Invoke-Npm 'clients\extension' 'test', 'test:browser'
            Invoke-Backend (@($browser + $Also) | Select-Object -Unique)
        }
        'all' {
            Invoke-Npm 'Maentl.SPA' 'lint', 'test', 'build'
            Invoke-Npm 'clients\extension' 'typecheck', 'test', 'test:browser', 'build'
            dotnet test --project "$root\clients\desktop\Midiora.Desktop.Tests" -c Release
            Stop-WhenFailed 'The tray app tests'
            Invoke-Backend @()
        }
    }
    Write-Host ("Level '{0}' passed in {1:0.0} minutes." -f $Level, ((Get-Date) - $started).TotalMinutes) -ForegroundColor Green
}
finally {
    $env:MAENTL_TEST_PG = $before
}
