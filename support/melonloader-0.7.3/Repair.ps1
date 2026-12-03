[CmdletBinding()]
param([string]$GameDir, [string]$UnityArchive)

$ErrorActionPreference = 'Stop'
$gameName = 'Climber Animals Together'
$gameExe = "$gameName.exe"
$parts = 'MelonLoader\Dependencies\Il2CppAssemblyGenerator'
$versions = [ordered]@{
    DumperVersion = '2022.1.0-pre-release.21'
    DumperSCRSVersion = '2022.1.0-pre-release.21'
    UnityVersion = '2022.3.9'
}

function IsGameDirectory([string]$p) {
    if ([string]::IsNullOrWhiteSpace($p)) { return $false }
    return ((Test-Path -LiteralPath (Join-Path $p $gameExe) -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $p 'GameAssembly.dll') -PathType Leaf))
}

function Update-GeneratorConfig([string]$txt) {
    $header = [regex]::Match($txt, '(?m)^[ \t]*\[Il2CppAssemblyGenerator\][ \t]*\r?$')
    if (!$header.Success) {
        $txt = $txt.TrimEnd() + "`r`n`r`n[Il2CppAssemblyGenerator]`r`n"
        $header = [regex]::Match($txt, '(?m)^[ \t]*\[Il2CppAssemblyGenerator\][ \t]*\r?$')
    }
    $split = $header.Index + $header.Length
    $sectionAndRest = $txt.Substring($split)
    $following = [regex]::Match($sectionAndRest, '(?m)^[ \t]*\[')
    if ($following.Success) {
        $section = $sectionAndRest.Substring(0, $following.Index)
        $rest = $sectionAndRest.Substring($following.Index)
    } else { $section = $sectionAndRest; $rest = '' }
    foreach ($key in $versions.Keys) {
        $pattern = "(?m)^[ \t]*$key[ \t]*=[^`r`n]*"
        $line = $key + ' = "' + $versions[$key] + '"'
        if ($section -match $pattern) { $section = [regex]::Replace($section, $pattern, $line) }
        else { $section = $section.TrimEnd() + "`r`n" + $line + "`r`n" }
    }
    return $txt.Substring(0,$split).TrimEnd("`r") + $section + $rest
}

function Initialize-UnityPayload([object[]]$manifest, [string]$target, [string]$archive) {
    $payload = Join-Path $PSScriptRoot 'payload'
    $needed = @(
        foreach ($file in $manifest) {
            if ($file.path -notlike 'UnityDependencies/*') { continue }
            $dst = Join-Path $target $file.path
            $src = Join-Path $payload $file.path
            if ((Test-Path -LiteralPath $dst -PathType Leaf) -and
                (Get-FileHash -LiteralPath $dst).Hash -eq $file.sha256) { continue }
            if ((Test-Path -LiteralPath $src -PathType Leaf) -and
                (Get-FileHash -LiteralPath $src).Hash -eq $file.sha256) { continue }
            $file
        }
    )
    if (!$needed.Count) { return }

    $source = 'https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/2022.3.9/Managed.zip'
    $expected = '7CA69F67326B40357FB12FE850094B57DBA88A6DD6E9C67AD57075B61BAB45D4'
    $temporary = $null
    $zip = $null
    try {
        if ([string]::IsNullOrWhiteSpace($archive)) {
            $beside = Join-Path $PSScriptRoot 'Managed.zip'
            if (Test-Path -LiteralPath $beside -PathType Leaf) { $archive = $beside }
            else {
                $temporary = Join-Path ([IO.Path]::GetTempPath()) ('melonloader-managed-' + [Guid]::NewGuid().ToString('N') + '.zip')
                $savedTls = [Net.ServicePointManager]::SecurityProtocol
                try {
                    [Net.ServicePointManager]::SecurityProtocol = $savedTls -bor [Net.SecurityProtocolType]::Tls12
                    Write-Host 'Fetching Unity Dependencies 2022.3.9 from upstream (about 1.9 MB).'
                    Invoke-WebRequest -UseBasicParsing -Uri $source -OutFile $temporary -TimeoutSec 35
                } catch {
                    throw "Could not download Managed.zip. Get it from $source on a working connection, place it next to Repair.cmd, and rerun. Original error: $($_.Exception.Message)"
                } finally { [Net.ServicePointManager]::SecurityProtocol = $savedTls }
                $archive = $temporary
            }
        }
        $archive = (Resolve-Path -LiteralPath $archive).ProviderPath
        if ((Get-FileHash -LiteralPath $archive).Hash -ne $expected) {
            throw "Incorrect Managed.zip checksum. Use the 2022.3.9 upstream bundle: $source"
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        [IO.Directory]::CreateDirectory((Join-Path $payload 'UnityDependencies')) | Out-Null
        foreach ($file in $needed) {
            $name = [IO.Path]::GetFileName($file.path)
            $entries = @($zip.Entries | Where-Object Name -CEQ $name)
            if ($entries.Count -ne 1) { throw "Missing or duplicate upstream Unity library: $name" }
            $dst = Join-Path $payload $file.path
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $dst, $true)
            if ((Get-FileHash -LiteralPath $dst).Hash -ne $file.sha256) {
                throw "Unity dependency checksum mismatch: $name"
            }
        }
        Write-Host "Verified $($needed.Count) Unity dependencies from the upstream archive."
    } finally {
        if ($null -ne $zip) { $zip.Dispose() }
        if ($temporary -and (Test-Path -LiteralPath $temporary -PathType Leaf)) { [IO.File]::Delete($temporary) }
    }
}

if ([string]::IsNullOrWhiteSpace($GameDir)) {
    $root = ${env:ProgramFiles(x86)}
    $steamRoot = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    $candidates = @("D:\Steam\steamapps\common\$gameName")
    if ($root) {
        $candidates += Join-Path $root "gameshopclient\steam\steamapps\common\$gameName"
        $candidates += Join-Path $root "Steam\steamapps\common\$gameName"
    }
    if ($steamRoot) { $candidates += Join-Path $steamRoot "steamapps\common\$gameName" }
    $matches = @($candidates | Where-Object { IsGameDirectory $_ } |
        ForEach-Object { (Resolve-Path -LiteralPath $_).ProviderPath } | Select-Object -Unique)
    $prompt = 'Paste the folder containing Climber Animals Together.exe'
    if ($matches.Count -eq 1) { $prompt += " [Enter to use: $($matches[0])]" }
    $GameDir = (Read-Host $prompt).Trim().Trim('"')
    if (!$GameDir -and $matches.Count -eq 1) { $GameDir = $matches[0] }
}

if (!(IsGameDirectory $GameDir)) { throw 'The folder must contain Climber Animals Together.exe and GameAssembly.dll.' }
$game = (Resolve-Path -LiteralPath $GameDir).ProviderPath
$gen = Join-Path $game $parts
$module = Join-Path $gen 'Il2CppAssemblyGenerator.dll'
if (!(Test-Path -LiteralPath $module -PathType Leaf)) {
    throw 'MelonLoader is not installed in this folder. Install Windows x64 MelonLoader v0.7.3 first.'
}
$loader = Join-Path $game 'MelonLoader\net6\MelonLoader.dll'
if (!(Test-Path -LiteralPath $loader -PathType Leaf) -or
    [Reflection.AssemblyName]::GetAssemblyName($loader).Version -ne [Version]'0.7.3.0') {
    throw 'This package is for MelonLoader v0.7.3 x64.'
}
$engine = (Get-Item -LiteralPath (Join-Path $game 'UnityPlayer.dll')).VersionInfo.ProductVersion
if ($engine -notmatch '^2022\.3\.9(?:[a-z]\d+)?\b') { throw "Unexpected Unity version: $engine." }
$gamePrefix = $game.TrimEnd('\') + '\'
$runningHere = Get-Process -Name $gameName,'Cpp2IL' -ErrorAction SilentlyContinue |
    Where-Object { !$_.Path -or $_.Path.StartsWith($gamePrefix, [StringComparison]::OrdinalIgnoreCase) }
if ($runningHere) {
    throw 'Close the game and its MelonLoader error window before applying this repair.'
}

$files = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'payload.json') | ConvertFrom-Json
if ($files.Count -ne 66) { throw 'Incomplete payload manifest; extract the whole ZIP first.' }
$seen = @{}
$changes = @()
foreach ($file in $files) {
    $name = [string]$file.path
    if ($seen.ContainsKey($name) -or $name -notmatch '^(Cpp2IL/Cpp2IL\.exe|Cpp2IL/Plugins/Cpp2IL\.Plugin\.StrippedCodeRegSupport\.dll|UnityDependencies/UnityEngine[.A-Za-z0-9]*\.dll)$') {
        throw "Unexpected payload path: $name"
    }
    $seen[$name] = $true
}
Initialize-UnityPayload -manifest $files -target $gen -archive $UnityArchive
foreach ($file in $files) {
    $name = [string]$file.path
    $dest = Join-Path $gen $name
    $exists = Test-Path -LiteralPath $dest -PathType Leaf
    if ($exists -and (Get-FileHash -LiteralPath $dest).Hash -eq $file.sha256) { continue }
    $src = Join-Path (Join-Path $PSScriptRoot 'payload') $name
    if ((Get-FileHash -LiteralPath $src).Hash -ne $file.sha256) { throw "Payload checksum mismatch: $name" }
    $changes += [pscustomobject]@{Name=$name; Existing=$exists; Src=$src; Dest=$dest; IsConfig=$false}
}

$cfg = Join-Path $gen 'Config.cfg'
$cfgExists = Test-Path -LiteralPath $cfg -PathType Leaf
$old = if ($cfgExists) { [IO.File]::ReadAllText($cfg) } else { '' }
$new = Update-GeneratorConfig $old
if ($new -cne $old) { $changes += [pscustomobject]@{Name='Config.cfg'; Existing=$cfgExists; Src=$null; Dest=$cfg; IsConfig=$true} }
if (!$changes.Count) { Write-Host 'All dependencies are already installed and match the manifest.'; return }

Write-Host "Repair target: $game"
$backup = Join-Path $gen ('OfflineRepair-Backup-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,6))
$applied = New-Object System.Collections.Generic.List[object]
$stage = $null
try {
    foreach ($change in $changes) {
        $parent = [IO.Path]::GetDirectoryName($change.Dest)
        [IO.Directory]::CreateDirectory($parent) | Out-Null
        if ($change.Existing) {
            $saved = Join-Path $backup $change.Name
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved)) | Out-Null
            [IO.File]::Copy($change.Dest, $saved, $false)
        }
        $stage = $change.Dest + '.repair-' + [Guid]::NewGuid().ToString('N')
        if ($change.IsConfig) { [IO.File]::WriteAllText($stage,$new,[Text.UTF8Encoding]::new($false)) }
        else { [IO.File]::Copy($change.Src,$stage,$false) }
        if ($change.Existing) { [IO.File]::Replace($stage,$change.Dest,[NullString]::Value) }
        else { [IO.File]::Move($stage,$change.Dest) }
        $stage = $null
        $applied.Add($change)
    }
    foreach ($file in $files) {
        if ((Get-FileHash -LiteralPath (Join-Path $gen $file.path)).Hash -ne $file.sha256) {
            throw "Installed checksum mismatch: $($file.path)"
        }
    }
    if ([IO.File]::ReadAllText($cfg) -cne $new) { throw 'Installed generator configuration differs.' }
} catch {
    $failure = $_
    if ($stage -and (Test-Path -LiteralPath $stage -PathType Leaf)) { [IO.File]::Delete($stage) }
    for ($i = $applied.Count - 1; $i -ge 0; $i--) {
        $change = $applied[$i]
        if ($change.Existing) { [IO.File]::Copy((Join-Path $backup $change.Name), $change.Dest, $true) }
        else { [IO.File]::Delete($change.Dest) }
    }
    throw "Offline repair did not complete: $($failure.Exception.Message). Close the game and use Run as administrator if Windows denied access."
}
if (Test-Path -LiteralPath $backup) { Write-Host "Backup of replaced files: $backup" }
Write-Host "OFFLINE REPAIR COMPLETE: verified $($files.Count) files. Start the game normally."
