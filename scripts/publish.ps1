[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$DotNetPath
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectRoot "LifeDeck.csproj"
$outputPath = Join-Path $projectRoot "artifacts\publish"
$resolvedRoot = [IO.Path]::GetFullPath($projectRoot)
$resolvedOutput = [IO.Path]::GetFullPath($outputPath)

function Resolve-LifeDeckDotNet {
    param([string]$RequestedPath)

    $candidates = @()
    if ($RequestedPath) { $candidates += $RequestedPath }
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

$dotnet = Resolve-LifeDeckDotNet $DotNetPath

if (-not $resolvedOutput.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar)) {
    throw "Publish output escaped the project root."
}

if (Test-Path -LiteralPath $resolvedOutput) {
    Remove-Item -LiteralPath $resolvedOutput -Recurse -Force
}

& $dotnet restore $projectFile --locked-mode --nologo `
    -p:NuGetAudit=true `
    -p:NuGetAuditMode=all `
    -p:NuGetAuditLevel=low `
    -p:TreatWarningsAsErrors=true
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& (Join-Path $PSScriptRoot "audit-packages.ps1") `
    -DotNetPath $dotnet `
    -SolutionPath $projectFile
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet publish $projectFile `
    --configuration $Configuration `
    --no-restore `
    --output $resolvedOutput `
    --nologo `
    /p:UseAppHost=false
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Published LifeDeck to $resolvedOutput"
