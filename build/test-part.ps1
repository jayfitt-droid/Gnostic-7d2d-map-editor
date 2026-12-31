<#
.SYNOPSIS
    Runs one of the three parts that CI splits the tests into (#1079).

.DESCRIPTION
    Run after a build of the test project. Parts 1 and 2 run the test classes named in $parts below. Part 3 runs every
    class that parts 1 and 2 leave out, so a new or renamed class is never missed. The exit code is not 0 when:
      - a test fails,
      - the test run crashes,
      - the part runs no tests.

    To balance the parts again, compare the times of the three test jobs in CI, then move class names between parts 1
    and 2, or take them out so that part 3 runs them. This list is the only place to change. A name can end with *.
    No class may match a name in both parts: it would run twice. The tests in one class run one after the
    other, so a part takes at least as long as its slowest class.

.PARAMETER Part
    The part to run: 1, 2 or 3.

.PARAMETER Configuration
    The build to test. The default is Release.

.PARAMETER MaxThreads
    How many threads to run the tests on. The default, 0, is one for each CPU thread.

.EXAMPLE
    dotnet build tests/MapEditor.Core.Tests -c Release
    pwsh build/test-part.ps1 -Part 1
#>
param(
    [Parameter(Mandatory = $true)][ValidateRange(1, 3)][int]$Part,
    [string]$Configuration = 'Release',
    [ValidateRange(0, 1024)][int]$MaxThreads = 0
)

$ErrorActionPreference = 'Stop'

$parts = @{
    1 = @('KeepAreaBuild*', 'KeepAreaGround*', 'KeepAreaTunnelTests')
    2 = @('KeepAreaTests', 'KeepAreaRoad*', 'OrganicTown*', 'AvoidRepeat*', 'PlacedPoi*', 'GroupSite*')
}

if ($Part -eq 3) {
    $filter = '--filter-not-class'
    $names = @($parts[1]) + @($parts[2])
} else {
    $filter = '--filter-class'
    $names = $parts[$Part]
}
$classes = $names | ForEach-Object { "MapEditor.Core.Tests.$_" }

$testArgs = @('--project', 'tests/MapEditor.Core.Tests', '-c', $Configuration, '--no-build', $filter) + $classes
if ($MaxThreads -gt 0) { $testArgs += '--max-threads', $MaxThreads }

# dotnet test reads global.json from the current folder, so it must run inside the checkout.
Push-Location (Join-Path $PSScriptRoot '..')
try {
    & dotnet test @testArgs
    $exitCode = $LASTEXITCODE
} finally {
    Pop-Location
}
exit $exitCode
