param(
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [Parameter(Mandatory=$true)][string]$UnityEditor,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
if (!$Output) { $Output = Join-Path $PSScriptRoot 'artifacts' }
$managed = Join-Path $GameRoot 'WH40KRT_Data\Managed'
$compiler = Join-Path $UnityEditor 'Editor\Data\DotNetSdkRoslyn\csc.dll'
$code = Join-Path $managed 'Code.dll'
if ((Get-FileHash -LiteralPath $code -Algorithm SHA256).Hash -ne '9C1D98B892D8CDEF1643796E3123CAF37DE81BF0CA1D96CC1276E713B37655E3') {
    throw 'This source targets the reviewed 1.7.2.2639 Code.dll. Review a different build before compiling.'
}
if (!(Test-Path -LiteralPath $compiler)) { throw "Compiler not found: $compiler" }
$null = New-Item -ItemType Directory -Path $Output -Force
$outputPath = (Resolve-Path -LiteralPath $Output).Path
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Assets\Modifications\MultiplayerStability\Scripts') -Filter '*.cs' | Sort-Object Name
$references = Get-ChildItem -LiteralPath $managed -Filter '*.dll' | Sort-Object Name
$response = @('/target:library', '/nostdlib+', '/langversion:9.0', '/deterministic', '/optimize+', '/debug:portable', '/nologo', '/utf8output', '/nowarn:1701,1702')
$response += '/out:"' + (Join-Path $outputPath 'MultiplayerStability.dll') + '"'
$response += '/pathmap:"' + $PSScriptRoot + '"=/_/MultiplayerStability'
$response += $references | ForEach-Object { '/reference:"' + $_.FullName + '"' }
$response += $sources | ForEach-Object { '"' + $_.FullName + '"' }
$rsp = Join-Path $outputPath 'compile.rsp'
$response | Set-Content -LiteralPath $rsp -Encoding utf8
& dotnet $compiler "@$rsp"
if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $LASTEXITCODE" }
Get-FileHash -LiteralPath (Join-Path $outputPath 'MultiplayerStability.dll') -Algorithm SHA256

# Build a separate entry point so an overwritten manifest plus an old DLL is diagnosable.
$watch = Join-Path $outputPath 'MultiplayerStability.InstallCheck.dll'
$watchRsp = Join-Path $outputPath 'install-check.rsp'
$watchArgs = $response | Where-Object { $_ -notmatch '^/out:|\.cs"$' }
$watchArgs += '/define:INSTALL_WATCH'
$watchArgs += '/out:"' + $watch + '"'
$watchArgs += '"' + (Join-Path $sources[0].DirectoryName 'Installation.cs') + '"'
$watchArgs | Set-Content -LiteralPath $watchRsp -Encoding utf8
& dotnet $compiler "@$watchRsp"
if ($LASTEXITCODE -ne 0) { throw "Install checker compilation failed: $LASTEXITCODE" }
Get-FileHash -LiteralPath $watch -Algorithm SHA256

$asset = Join-Path $PSScriptRoot 'Assets/Modifications/MultiplayerStability/MultiplayerStability.asset'
$versionLine = Select-String -LiteralPath $asset -Pattern '^    Version: (\d+\.\d+\.\d+)$'
if (@($versionLine).Count -ne 1) { throw "Expected one three-part manifest version" }
$expected = $versionLine.Matches[0].Groups[1].Value + '.0'
foreach ($file in @($watch, (Join-Path $outputPath 'MultiplayerStability.dll'))) {
    $version = [System.Reflection.AssemblyName]::GetAssemblyName($file).Version.ToString()
    if ($version -ne $expected) { throw "$file version $version does not match $expected" }
}

# This builds code only. It does not modify an editor, install a mod, package assets, or publish.
