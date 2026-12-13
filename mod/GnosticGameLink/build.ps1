<#
.SYNOPSIS
    Builds and packages Gnostic Game Link for the supplied game install.
.PARAMETER GamePath
    The 7 Days to Die 3.x or 2.6 install folder. Defaults to the path in game-path.local.txt beside this script.
    The 2.6 package has a -game2 suffix.
.PARAMETER Install
    Installs or updates Gnostic Game Link in %APPDATA%\7DaysToDie\Mods.
    If you play both versions, give game 2.6 a separate user data folder (for example, with a Mod Launcher install) and extract its build into that folder's Mods folder.
#>
param(
    [string]$GamePath,
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$settings = Join-Path $PSScriptRoot 'game-path.local.txt'
if (-not $GamePath -and (Test-Path -LiteralPath $settings)) {
    $GamePath = ([string](Get-Content -LiteralPath $settings -Raw)).Trim()
}
if (-not $GamePath -or -not (Test-Path -LiteralPath (Join-Path $GamePath '7DaysToDie_Data/Managed/Assembly-CSharp.dll') -PathType Leaf)) {
    throw 'Pass -GamePath or put the 7 Days to Die install folder in game-path.local.txt beside this script.'
}
$GamePath = (Resolve-Path -LiteralPath $GamePath).ProviderPath

$name = 'GnosticGameLink'
$project = Join-Path $PSScriptRoot "$name.csproj"
$modInfo = Join-Path $PSScriptRoot 'ModInfo.xml'
$metadata = [xml](Get-Content -LiteralPath $modInfo -Raw)
$version = $metadata.xml.Version.value
$game2 = -not (Test-Path -LiteralPath (Join-Path $GamePath 'Data/Config/Localization.csv') -PathType Leaf) -and
    (Test-Path -LiteralPath (Join-Path $GamePath 'Data/Config/Localization.txt') -PathType Leaf)
$target = if ($game2) { 'game2' } else { 'game3' }
$suffix = if ($game2) { '-game2' } else { '' }
$output = Join-Path $PSScriptRoot "bin/$target/Release/net48"
$dll = Join-Path $output "$name.dll"

Push-Location $PSScriptRoot
try {
    dotnet build $project -c Release "-p:GamePath=$GamePath" "-p:Version=$version" "-p:Game2=$game2" `
        "-p:BaseOutputPath=bin/$target/" "-p:BaseIntermediateOutputPath=obj/$target/"
    if ($LASTEXITCODE -ne 0) {
        throw 'Gnostic Game Link build failed.'
    }
}
finally {
    Pop-Location
}

if ($game2) {
    $modInfo = Join-Path $output 'ModInfo.xml'
    $metadata.xml.Description.value = 'Links Gnostic Map Editor to your local player in 7 Days to Die (for game 2.x).'
    $metadata.Save($modInfo)
}

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$archivePath = Join-Path $dist "$name-$version$suffix.zip"
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archiveFile = [IO.File]::Create($archivePath)
try {
    $archive = [IO.Compression.ZipArchive]::new($archiveFile, [IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $dll, "$name/$name.dll") | Out-Null
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $modInfo, "$name/ModInfo.xml") | Out-Null
    }
    finally {
        $archive.Dispose()
    }
}
finally {
    $archiveFile.Dispose()
}
Write-Host "Package: $archivePath"

if ($Install) {
    $destination = Join-Path ([Environment]::GetFolderPath('ApplicationData')) "7DaysToDie/Mods/$name"
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -LiteralPath $dll, $modInfo -Destination $destination -Force
    Write-Host "Installed: $destination"
}
