[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$DotNetPath,
    [Parameter(Mandatory = $true)]
    [string]$SolutionPath,
    [string]$OutputPath
)

$ErrorActionPreference = "Stop"

$auditOutput = & $DotNetPath package list `
    --project $SolutionPath `
    --vulnerable `
    --include-transitive `
    --format json `
    --output-version 1 `
    --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$auditJson = $auditOutput -join [Environment]::NewLine
$audit = $auditJson | ConvertFrom-Json

if ($audit.version -ne 1 -or $null -eq $audit.projects) {
    throw "The NuGet vulnerability audit returned an unexpected JSON format."
}

if ($OutputPath) {
    $projectRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
    $resultsRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot "TestResults\Runs"))
    $resolvedOutput = [IO.Path]::GetFullPath($OutputPath)
    if (-not $resolvedOutput.StartsWith(
        $resultsRoot + [IO.Path]::DirectorySeparatorChar,
        [StringComparison]::OrdinalIgnoreCase)) {
        throw "NuGet audit output must remain under TestResults/Runs."
    }
    $outputDirectory = Split-Path -Parent $resolvedOutput
    New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
    [IO.File]::WriteAllText(
        $resolvedOutput,
        $auditJson + [Environment]::NewLine,
        [Text.UTF8Encoding]::new($false))
}

$findings = @()
foreach ($project in @($audit.projects)) {
    foreach ($framework in @($project.frameworks)) {
        foreach ($groupName in @("topLevelPackages", "transitivePackages")) {
            foreach ($package in @($framework.$groupName)) {
                foreach ($vulnerability in @($package.vulnerabilities)) {
                    if ($null -eq $vulnerability) { continue }
                    $findings += [pscustomobject]@{
                        Project = $project.path
                        Framework = $framework.framework
                        Package = $package.id
                        Version = $package.resolvedVersion
                        Severity = $vulnerability.severity
                        Advisory = $vulnerability.advisoryurl
                    }
                }
            }
        }
    }
}

if ($findings.Count -gt 0) {
    $findings | Format-Table -AutoSize | Out-String | Write-Error
    throw "NuGet vulnerability gate failed with $($findings.Count) finding(s)."
}

Write-Host "NuGet vulnerability gate passed: no direct or transitive findings."
