param(
    [string] $CheckpointDll = (Join-Path $PSScriptRoot 'src/bin/Release/net6.0/AnimalTransferMod.dll'),
    [string] $Output = (Join-Path $PSScriptRoot 'ClimberAnimals-ModPack-v1.1.1.zip')
)
$ErrorActionPreference = 'Stop'
$CheckpointDll = (Resolve-Path -LiteralPath $CheckpointDll).ProviderPath
$attack = Join-Path $PSScriptRoot 'attack/Mods/ClimberAttack.dll'
$expected = '1A4D48F469CDC47165B18987D9D1400B9BA56DF9AB9A87B9C6483DA3963E35C4'
if ((Get-FileHash -LiteralPath $attack).Hash -ne $expected) { throw 'Attack v0.1.1 release digest mismatch.' }
if ([Reflection.AssemblyName]::GetAssemblyName($CheckpointDll).Version -ne [Version]'1.1.1.0') { throw 'Expected checkpoint v1.1.1.' }
$zip = [IO.Compression.ZipFile]::Open($Output, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in @(
        @{Base=$CheckpointDll; Name='Mods/AnimalTransferMod.dll'},
        @{Base=$attack; Name='Mods/ClimberAttack.dll'},
        @{Base=(Join-Path $PSScriptRoot 'README.md'); Name='README.md'},
        @{Base=(Join-Path $PSScriptRoot 'LICENSE'); Name='LICENSE-Checkpoint.txt'}
    )) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.Base, $f.Name,
            [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($Output)
try {
    foreach ($f in @(@{ Entry='Mods/AnimalTransferMod.dll'; Source=$CheckpointDll },
                     @{ Entry='Mods/ClimberAttack.dll'; Source=$attack })) {
        $stream = $zip.GetEntry($f.Entry).Open()
        try { $sha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ($sha -ne (Get-FileHash -LiteralPath $f.Source).Hash) { throw "Pack entry checksum mismatch: $($f.Entry)" }
        "$($f.Entry) | SHA-256 $sha"
    }
} finally { $zip.Dispose() }
"$Output | SHA-256 $((Get-FileHash -LiteralPath $Output).Hash)"
