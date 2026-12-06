[CmdletBinding()]
param(
    [ValidateSet("chromium", "firefox", "webkit")]
    [string]$Browser,
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $projectRoot "LifeDeck.slnx"
$testProject = Join-Path $projectRoot "LifeDeck.Tests\LifeDeck.Tests.csproj"
$runId = "verify-{0:yyyyMMdd-HHmmss}" -f (Get-Date)
$results = Join-Path $projectRoot "TestResults\Runs\$runId"

function Resolve-LifeDeckDotNet {
    $candidates = @()
    if ($env:LIFEDECK_DOTNET) { $candidates += $env:LIFEDECK_DOTNET }
    if ($env:LOCALAPPDATA) {
        $candidates += Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    }
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) { $candidates += $command.Source }

    $expected = (Get-Content (Join-Path $projectRoot "global.json") -Raw | ConvertFrom-Json).sdk.version
    foreach ($candidate in $candidates | Select-Object -Unique) {
        if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) { continue }
        $actual = (& $candidate --version).Trim()
        if ($LASTEXITCODE -eq 0 -and $actual -eq $expected) { return $candidate }
    }

    throw "LifeDeck requires the exact .NET SDK $expected. Set LIFEDECK_DOTNET to its dotnet executable."
}

$dotnet = Resolve-LifeDeckDotNet
New-Item -ItemType Directory -Force -Path $results | Out-Null

& $dotnet restore $solution --locked-mode --nologo `
    -p:NuGetAudit=true `
    -p:NuGetAuditMode=all `
    -p:NuGetAuditLevel=low `
    -p:TreatWarningsAsErrors=true
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& (Join-Path $PSScriptRoot "audit-packages.ps1") `
    -DotNetPath $dotnet `
    -SolutionPath $solution `
    -OutputPath (Join-Path $results "nuget-audit.json")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet build $solution --configuration Release --no-restore --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet test $testProject `
    --configuration Release `
    --no-build `
    --no-restore `
    --filter "Category!=Browser" `
    --logger "trx;LogFileName=unit.trx" `
    --results-directory $results `
    --collect "XPlat Code Coverage" `
    -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=cobertura
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot "publish.ps1") -DotNetPath $dotnet
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if ($Browser) {
    $env:LIFEDECK_BROWSER = $Browser
    & $dotnet test $testProject `
        --configuration Release `
        --no-build `
        --no-restore `
        --filter "Category=Browser" `
        --logger "trx;LogFileName=browser-$Browser.trx" `
        --results-directory $results
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Verification output: $results"
