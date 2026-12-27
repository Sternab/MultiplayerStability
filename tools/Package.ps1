# Code-only maintenance release. Take only the reviewed static assets from 1.1.3.
param(
    [Parameter(Mandatory=$true)][string]$BaseArchive,
    [string]$CompiledDirectory
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path $PSScriptRoot
if (!$CompiledDirectory) { $CompiledDirectory = Join-Path $root 'artifacts' }
$dir = (Resolve-Path -LiteralPath $CompiledDirectory).Path
$basePath = (Resolve-Path -LiteralPath $BaseArchive).Path
if ((Get-FileHash -LiteralPath $basePath).Hash -ne 'D52816568DE16D81485E9FF634B45AA3D3C021857ABCD34679A753511AC89F0E') {
    throw 'Expected the published 1.1.3 ZIP, not a repack or source archive.'
}
$asset = Join-Path $root 'Assets/Modifications/MultiplayerStability/MultiplayerStability.asset'
$version = (Select-String -LiteralPath $asset -Pattern '^    Version: (\d+\.\d+\.\d+)$').Matches[0].Groups[1].Value
$archive = Join-Path $dir "MultiplayerStability-$version.zip"
if (Test-Path -LiteralPath $archive) { throw "Not overwriting existing package $archive" }

function Read-Entry($zip, $key) {
    $entry = $zip.GetEntry($key)
    if (!$entry) { throw "Missing archive entry: $key" }
    $inputStream = $entry.Open()
    $mem = [IO.MemoryStream]::new()
    try {
        $inputStream.CopyTo($mem)
        return ,$mem.ToArray()
    } finally { $inputStream.Dispose(); $mem.Dispose() }
}

$files = [ordered]@{}
# Prefer the checker first. Archive order cannot guarantee how an installer extracts files.
foreach ($name in @('MultiplayerStability.InstallCheck','MultiplayerStability')) {
    $dll = Join-Path $dir "$name.dll"
    $asm = [Reflection.AssemblyName]::GetAssemblyName($dll)
    if ($asm.Name -ne $name -or $asm.Version.ToString() -ne "$version.0") { throw "Unexpected DLL: $dll" }
    $files["Assemblies/$name.dll"] = [IO.File]::ReadAllBytes($dll)
}
$base = [IO.Compression.ZipFile]::OpenRead($basePath)
try {
    foreach ($entry in @('Blueprints/README.txt','Bundles/MultiplayerStability_BlueprintDirectReferences',
            'Bundles/MultiplayerStability_content','Localization/enGB.json','OwlcatModificationSettings.json')) {
        $files[$entry] = Read-Entry $base $entry
    }
    $key = 'OwlcatModificationManifest.json'
    $manifest = [Text.Encoding]::UTF8.GetString((Read-Entry $base $key)).TrimStart([char]0xfeff) | ConvertFrom-Json
    if ($manifest.UniqueName -ne 'MultiplayerStability' -or $manifest.Version -ne '1.1.3') { throw 'Wrong base manifest' }
    $manifest.Version = $version
    $files[$key] = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Depth 8))
} finally { $base.Dispose() }

$zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $files.Keys) {
        $stream = $zip.CreateEntry($entry).Open()
        try { $stream.Write($files[$entry], 0, $files[$entry].Length) }
        finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
$sha = [Security.Cryptography.SHA256]::Create()
try {
    if ($zip.Entries.Count -ne $files.Count) { throw 'Incorrect ZIP entry count' }
    foreach ($entry in $files.Keys) {
        $expected = [BitConverter]::ToString($sha.ComputeHash($files[$entry]))
        $actual = [BitConverter]::ToString($sha.ComputeHash((Read-Entry $zip $entry)))
        if ($expected -ne $actual) { throw "Wrong ZIP content: $entry" }
    }
} finally { $zip.Dispose(); $sha.Dispose() }
Write-Host "PASS: $version, $($files.Count) entries including two versioned DLLs. Offline only."
Get-FileHash -LiteralPath $archive | Format-List Path,Hash
