#Requires -Version 7.0

[CmdletBinding()]
param(
    [string]$GameDirectory,
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'

function Find-GameDirectory {
    $steamRoots = @(
        Get-ItemPropertyValue -LiteralPath 'HKCU:/Software/Valve/Steam' -Name SteamPath -ErrorAction SilentlyContinue
        Get-ItemPropertyValue -LiteralPath 'HKLM:/SOFTWARE/WOW6432Node/Valve/Steam' -Name InstallPath -ErrorAction SilentlyContinue
        Get-ItemPropertyValue -LiteralPath 'HKLM:/SOFTWARE/Valve/Steam' -Name InstallPath -ErrorAction SilentlyContinue
    ) | Where-Object { $_ } | Select-Object -Unique

    foreach ($steamRoot in $steamRoots) {
        $libraryFile = [IO.Path]::Combine($steamRoot, 'steamapps', 'libraryfolders.vdf')
        $libraryRoots = @($steamRoot)
        if ([IO.File]::Exists($libraryFile)) {
            $libraries = [IO.File]::ReadAllText($libraryFile)
            $libraryRoots += foreach ($match in [regex]::Matches($libraries, '(?mi)^\s*"path"\s+"([^"]+)"\s*$')) {
                $match.Groups[1].Value.Replace('\\', '\')
            }
        }

        foreach ($library in ($libraryRoots | Select-Object -Unique)) {
            $manifestPath = [IO.Path]::Combine($library, 'steamapps', 'appmanifest_3117820.acf')
            if (![IO.File]::Exists($manifestPath)) { continue }

            $manifest = [IO.File]::ReadAllText($manifestPath)
            $installDir = [regex]::Match($manifest, '(?mi)^\s*"installdir"\s+"([^"]+)"\s*$').Groups[1].Value
            if (!$installDir -or $installDir -in '.', '..' -or [IO.Path]::GetFileName($installDir) -ne $installDir) { continue }

            $candidate = [IO.Path]::Combine($library, 'steamapps', 'common', $installDir)
            if ([IO.File]::Exists((Join-Path $candidate 'GameAssembly.dll'))) { return $candidate }
        }
    }

    throw "Steam could not locate Sultan's Game. Pass -GameDirectory with the game directory."
}

function Assert-GameClosed {
    if (Get-Process -Name "Sultan's Game" -ErrorAction SilentlyContinue) {
        throw "Close Sultan's Game before installing, or use -BuildOnly."
    }
}

if (!$GameDirectory) { $GameDirectory = Find-GameDirectory }
$GameDirectory = [IO.Path]::GetFullPath($GameDirectory, $PWD.ProviderPath)
if (![IO.File]::Exists((Join-Path $GameDirectory 'GameAssembly.dll'))) {
    throw "GameAssembly.dll was not found in '$GameDirectory'. Check -GameDirectory."
}

$bepInEx = Join-Path $GameDirectory 'BepInEx'
if (![IO.File]::Exists((Join-Path $bepInEx 'core/BepInEx.Unity.IL2CPP.dll')) -or ![IO.File]::Exists((Join-Path $bepInEx 'interop/Game.dll'))) {
    throw "Install BepInEx for Unity IL2CPP in '$GameDirectory', then launch the game once to generate interop assemblies."
}

if (!$BuildOnly) { Assert-GameClosed }

$projectDir = Join-Path $PSScriptRoot 'src/SultansGameFxQol'
$project = Join-Path $projectDir 'SultansGameFxQol.csproj'
$gameProperty = "-p:GameDirectory=$GameDirectory"
Write-Host "Game directory: $GameDirectory"
dotnet restore $project $gameProperty
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }

dotnet build $project -c Release --no-restore $gameProperty
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$pluginName = 'SultansGameFxQol.dll'
$artifact = Join-Path $projectDir "bin/Release/net6.0/$pluginName"
if ($BuildOnly) {
    Write-Host "Built $artifact"
    return
}

Assert-GameClosed
$pluginDir = Join-Path $bepInEx 'plugins'
$null = [IO.Directory]::CreateDirectory($pluginDir)
$installed = Join-Path $pluginDir $pluginName
$legacy = Join-Path $pluginDir 'SultansGameEventSort.dll'
$pending = Join-Path $pluginDir "$pluginName.$([guid]::NewGuid().ToString('N')).tmp"
$retired = "$pending.old"

try {
    [IO.File]::Copy($artifact, $pending)
    if ([IO.File]::Exists($legacy)) { [IO.File]::Move($legacy, $retired) }

    [IO.File]::Move($pending, $installed, $true)
}
catch {
    if ([IO.File]::Exists($retired)) { [IO.File]::Move($retired, $legacy) }
    throw
}
finally {
    [IO.File]::Delete($pending)
}

[IO.File]::Delete($retired)
Write-Host "Installed $installed"
