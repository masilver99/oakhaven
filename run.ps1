<#
.SYNOPSIS
    Runs the Oakhaven web host from the command line.

.DESCRIPTION
    Builds (unless -NoBuild) and runs src/Oakhaven.Web with `dotnet run`.
    The host listens on IPv4 loopback only. Configuration is passed through
    the same environment variables the host reads: Oakhaven__Port,
    Oakhaven__Data, Oakhaven__Provider and ConnectionStrings__Oakhaven.
    Parameters take precedence over variables already set in the shell.

.PARAMETER Port
    Loopback port to listen on. Default 5188, or $env:Oakhaven__Port if set.

.PARAMETER Data
    Writable data directory (SQLite database and data-protection keys).
    Default: the repository App_Data folder, or $env:Oakhaven__Data if set.
    Point it at a fresh folder to start a separate, empty site.

.PARAMETER Provider
    Database provider: Sqlite (default), SqlServer, Postgres or MySql.

.PARAMETER ConnectionString
    Connection string for a server provider. Required unless Provider is
    Sqlite. Equivalent to $env:ConnectionStrings__Oakhaven.

.PARAMETER OptionalStaffMfa
    Allow password-only staff sign-in for this local test run.

.PARAMETER OpenBrowser
    Open the admin editor in the default browser once the server listens.

.PARAMETER NoBuild
    Skip the build step (`dotnet run --no-build`).

.PARAMETER ExtraArgs
    Extra arguments forwarded to the host after `--`, e.g. --manifest to
    print the page-definition manifest and exit.

.EXAMPLE
    ./run.ps1
    Runs on port 5188 with the repository database.

.EXAMPLE
    ./run.ps1 -Port 5190 -OpenBrowser
    Runs on port 5190 and opens http://127.0.0.1:5190/admin.

.EXAMPLE
    ./run.ps1 -Data C:\sites\demo
    Starts a separate site backed by C:\sites\demo.

.EXAMPLE
    $env:Oakhaven__Port = 5200; ./run.ps1
    The existing environment variable is honoured when -Port is omitted.
#>
[CmdletBinding()]
param(
    [int]$Port = 5188,
    [string]$Data,
    [ValidateSet('Sqlite', 'SqlServer', 'Postgres', 'MySql')]
    [string]$Provider = 'Sqlite',
    [string]$ConnectionString,
    [switch]$OptionalStaffMfa,
    [switch]$OpenBrowser,
    [switch]$NoBuild,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = 'Stop'

$repoRoot = $PSScriptRoot
$project = Join-Path $repoRoot 'src\Oakhaven.Web\Oakhaven.Web.csproj'
if (-not (Test-Path -LiteralPath $project)) {
    throw "Web project not found at '$project'. Run this script from the Oakhaven repository root."
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK was not found on PATH. Install the .NET 10 SDK (or a compatible later SDK) and re-open the shell.'
}
$sdkVersion = (& dotnet --version).Trim()
$sdkMajor = [int]($sdkVersion -split '\.')[0]
if ($sdkMajor -lt 10) {
    throw "dotnet SDK $sdkVersion is too old. Oakhaven targets .NET 10; install the .NET 10 SDK or a compatible later SDK."
}

# Parameters win; an already-set environment variable is the fallback.
if (-not $PSBoundParameters.ContainsKey('Port') -and $env:Oakhaven__Port) {
    $Port = [int]$env:Oakhaven__Port
}
if ($Port -lt 1 -or $Port -gt 65535) {
    throw "Invalid port $Port. Choose a port between 1 and 65535."
}
if (-not $PSBoundParameters.ContainsKey('Data') -and $env:Oakhaven__Data) {
    $Data = $env:Oakhaven__Data
}
if (-not $Data) {
    $Data = Join-Path $repoRoot 'App_Data'
}
$Data = [System.IO.Path]::GetFullPath($Data)
if (-not $PSBoundParameters.ContainsKey('Provider') -and $env:Oakhaven__Provider) {
    $Provider = $env:Oakhaven__Provider
}
if (-not $ConnectionString -and $env:ConnectionStrings__Oakhaven) {
    $ConnectionString = $env:ConnectionStrings__Oakhaven
}
if ($Provider -ne 'Sqlite' -and -not $ConnectionString) {
    throw "Provider $Provider needs a database. Pass -ConnectionString or set `$env:ConnectionStrings__Oakhaven."
}

$isManifest = $ExtraArgs -contains '--manifest'
if (-not $isManifest) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Port)
    try {
        $listener.Start()
    }
    catch {
        throw "Port $Port on 127.0.0.1 is already in use. Stop the other process or choose another port with -Port."
    }
    finally {
        $listener.Stop()
    }
    New-Item -ItemType Directory -Force -Path $Data | Out-Null
}

$savedEnv = @{
    Oakhaven__OptionalStaffMfa = $env:Oakhaven__OptionalStaffMfa
    Oakhaven__Port            = $env:Oakhaven__Port
    Oakhaven__Data            = $env:Oakhaven__Data
    Oakhaven__Provider        = $env:Oakhaven__Provider
    ConnectionStrings__Oakhaven = $env:ConnectionStrings__Oakhaven
}

try {
    if ($OptionalStaffMfa) { $env:Oakhaven__OptionalStaffMfa = "true" }
    $env:Oakhaven__Port = "$Port"
    $env:Oakhaven__Data = $Data
    $env:Oakhaven__Provider = $Provider
    if ($ConnectionString) {
        $env:ConnectionStrings__Oakhaven = $ConnectionString
    }

    if (-not $isManifest) {
        Write-Host 'Oakhaven is starting...' -ForegroundColor Cyan
        Write-Host "  Admin:    http://127.0.0.1:$Port/admin"
        Write-Host "  Visitor:  http://127.0.0.1:$Port/fixtures"
        Write-Host "  Provider: $Provider   Data: $Data"
        Write-Host 'Press Ctrl+C to stop.'
        Write-Host ''

        if ($OpenBrowser) {
            $url = "http://127.0.0.1:$Port/admin"
            $job = Start-Job -ScriptBlock {
                param($OpenUrl, $OpenPort)
                $deadline = (Get-Date).AddMinutes(5)
                while ((Get-Date) -lt $deadline) {
                    $client = [System.Net.Sockets.TcpClient]::new()
                    try {
                        $client.Connect('127.0.0.1', $OpenPort)
                        Start-Process $OpenUrl
                        break
                    }
                    catch { Start-Sleep -Milliseconds 500 }
                    finally { $client.Dispose() }
                }
            } -ArgumentList $url, $Port
        }
    }

    $runArgs = @('run', '--project', $project)
    if ($NoBuild) { $runArgs += '--no-build' }
    if ($ExtraArgs) { $runArgs += $ExtraArgs }

    Push-Location $repoRoot
    try {
        & dotnet @runArgs
        $exitCode = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }
}
finally {
    foreach ($key in $savedEnv.Keys) {
        if ($null -eq $savedEnv[$key]) { Remove-Item "Env:$key" -ErrorAction SilentlyContinue }
        else { Set-Item "Env:$key" $savedEnv[$key] }
    }
}

exit $exitCode
