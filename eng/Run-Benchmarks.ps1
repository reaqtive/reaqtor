#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Runs the benchmarks in the Perf.* projects and fails if any of them does not
    work. Single source of truth for both CI and local use.

.DESCRIPTION
    Finds the Perf.* projects (except those in archive/), so a new project needs
    no change here or in the pipelines. Builds each one in Release and runs it
    once, because every run also builds a project that BenchmarkDotNet generates.

    The exit code is 1 if a project does not build, if a benchmark does not build,
    throws or fails validation, or if there is nothing to run. A failure does not
    stop the other projects. No timing is ever checked.

    See Docfx/benchmarks.md for how to measure and how to read the results.

.PARAMETER Project
    Runs only the projects whose name matches this wildcard pattern.

.PARAMETER Filter
    Runs only the benchmarks whose full name matches one of these patterns. A
    project without a match is skipped.

.PARAMETER Dry
    Runs every benchmark only once, to check that it works. The times that this
    prints are not measurements.

.PARAMETER Runtimes
    The target frameworks to compare, for example net10.0, net11.0. The first is
    the baseline. The default is the framework that the projects target.

.PARAMETER Output
    The folder for the logs and results, which has a subfolder for each project.
    The default is a new folder for each run in BenchmarkDotNet.Artifacts, in the
    root of the repository. BenchmarkDotNet replaces the reports of an earlier run
    in the same folder, so give a different folder each time.

.PARAMETER ListProjects
    Returns the names of the projects and does not run anything. Used by CI to
    create one job for each project.

.EXAMPLE
    ./eng/Run-Benchmarks.ps1 -Dry
    Checks that every benchmark works.

.EXAMPLE
    ./eng/Run-Benchmarks.ps1 -Project Perf.Reaqtive.* -Filter *PriorityQueue*
    Measures some of the benchmarks.
#>
[CmdletBinding()]
param(
    [string] $Project = '*',
    [string[]] $Filter = @('*'),
    [switch] $Dry,
    [string[]] $Runtimes = @(),
    [string] $Output,
    [switch] $ListProjects
)

$ErrorActionPreference = 'Stop'

# The root of the repository is the parent of this script's eng/ folder.
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

# Directory.Build.props uses the same names to recognize a benchmark project. The projects in archive/
# are frozen .NET Framework code. Folders that start with a dot can hold other worktrees.
$projects = @(
    Get-ChildItem $repoRoot -Directory |
        Where-Object { $_.Name -ne 'archive' -and -not $_.Name.StartsWith('.') } |
        Get-ChildItem -Recurse -File -Filter '*.csproj' |
        Where-Object { $_.BaseName -like 'Perf.*' -or $_.BaseName -like '*.Perf' } |
        Where-Object { $_.BaseName -like $Project } |
        Sort-Object BaseName
)

if ($projects.Count -eq 0) {
    Write-Host "No benchmark project matches '$Project'."
    exit 1
}

if ($ListProjects) {
    $projects.BaseName
    exit 0
}

# Resolve the folder here, because a relative path means the caller's folder.
$outputRoot = if ($Output) { $PSCmdlet.GetUnresolvedProviderPathFromPSPath($Output) } else { Join-Path $repoRoot 'BenchmarkDotNet.Artifacts' ((Get-Date -Format 'yyyyMMdd-HHmmss') + ($Dry ? '-dry' : '')) }

# Builds a project, writes the output to the console and to a log file, and returns whether it succeeded.
function Invoke-Build([string] $ProjectFile, [string] $LogFile) {
    Write-Host "dotnet build $ProjectFile -c Release"
    & dotnet build $ProjectFile -c Release 2>&1 | Tee-Object -FilePath $LogFile | Out-Host
    return $LASTEXITCODE -eq 0
}

# Starts a benchmark project that is already built. This does not use the call operator, because on Linux
# PowerShell replaces an argument such as * with the names of the files in the current folder.
function Start-Benchmarks([string] $ProjectFile, [string[]] $Arguments, [switch] $Capture) {
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new('dotnet')
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $Capture

    foreach ($argument in @('run', '-c', 'Release', '--no-build', '--project', $ProjectFile, '--') + $Arguments) {
        $startInfo.ArgumentList.Add($argument)
    }

    return [System.Diagnostics.Process]::Start($startInfo)
}

# Returns whether the filter matches nothing in a project. This is not a failure when several projects run,
# but the benchmark program would report it as one.
function Test-NoMatch([string] $ProjectFile) {
    if ($Filter -contains '*') { return $false }

    $process = Start-Benchmarks $ProjectFile (@('--list', 'flat', '--filter') + $Filter) -Capture
    $matching = $process.StandardOutput.ReadToEnd()
    $process.WaitForExit()
    return $process.ExitCode -eq 0 -and [string]::IsNullOrWhiteSpace($matching)
}

# Runs the benchmarks and returns whether they all worked. BenchmarkDotNet writes its own log file.
function Invoke-Benchmarks([string] $ProjectFile, [string] $Artifacts) {
    $arguments = @('--filter') + $Filter
    if ($Dry)                  { $arguments += '--job', 'Dry' }
    if ($Runtimes.Count -gt 0) { $arguments += @('--runtimes') + $Runtimes }
    $arguments += '--artifacts', $Artifacts

    Write-Host "dotnet run -c Release --no-build --project $ProjectFile -- $($arguments -join ' ')"
    $process = Start-Benchmarks $ProjectFile $arguments
    $process.WaitForExit()
    return $process.ExitCode -eq 0
}

# Run from the root of the repository, so that global.json selects the SDK.
Push-Location $repoRoot
try {
    $results = foreach ($item in $projects) {
        $name = $item.BaseName
        $artifacts = Join-Path $outputRoot $name
        New-Item -ItemType Directory -Force $artifacts | Out-Null

        Write-Host "===== $name"
        $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

        $status =
            if (-not (Invoke-Build $item.FullName (Join-Path $artifacts 'build.log'))) { 'Failed (build)' }
            elseif (Test-NoMatch $item.FullName) { 'Skipped (no match)' }
            elseif (Invoke-Benchmarks $item.FullName $artifacts) { 'Succeeded' }
            else { 'Failed' }

        [pscustomobject]@{ Project = $name; Status = $status; Duration = $stopwatch.Elapsed.ToString('hh\:mm\:ss') }
    }
}
finally {
    Pop-Location
}

$results | Format-Table -AutoSize | Out-Host
Write-Host "Logs and results: $outputRoot"

$failed = @($results | Where-Object Status -like 'Failed*')

if ($failed.Count -gt 0) {
    Write-Host "Failed: $($failed.Project -join ', ')"
    exit 1
}

if (-not ($results | Where-Object Status -eq 'Succeeded')) {
    Write-Host "No benchmark matches '$($Filter -join ' ')'."
    exit 1
}

exit 0
