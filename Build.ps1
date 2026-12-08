param(
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [Parameter(Mandatory=$true)][string]$UnityEditor,
    [string]$Output = (Join-Path $PSScriptRoot 'artifacts')
)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GameRoot 'WH40KRT_Data\Managed'
$compiler = Join-Path $UnityEditor 'Editor\Data\DotNetSdkRoslyn\csc.dll'
$code = Join-Path $managed 'Code.dll'
if ((Get-FileHash -LiteralPath $code -Algorithm SHA256).Hash -ne 'BD71024258E9CE8DF33D8B585D6DB4E1422D81A3E31D156FA75DA24820BA745F') {
    throw 'This source targets the reviewed 1.7.0.2260 Code.dll. Review a different build before compiling.'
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

# This builds code only. It does not modify an editor, install a mod, package assets, or publish.
