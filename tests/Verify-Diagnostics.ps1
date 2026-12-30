# Run in a fresh PowerShell 7 process. No Unity or game binaries are loaded.
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '..\Assets\Modifications\MultiplayerStability\Scripts'
$refs = @(Get-ChildItem -LiteralPath (Join-Path $PSHOME 'ref') -Filter '*.dll' | ForEach-Object FullName)
$refs += [Newtonsoft.Json.JsonSerializer].Assembly.Location
$source = @(
    (Join-Path $scripts 'IncidentHistory.cs'),
    (Join-Path $scripts 'IncidentReport.cs'),
    (Join-Path $PSScriptRoot 'DiagnosticTests.cs')
)
Add-Type -LiteralPath $source -ReferencedAssemblies $refs -CompilerOptions '/nowarn:1701,1702'
$folder = Join-Path ([IO.Path]::GetTempPath()) ('mps-tests-' + [Guid]::NewGuid().ToString('N'))
[MultiplayerStability.DiagnosticTests]::Run($folder)
Write-Host "PASS: repeat desync notices, bounded history, independent snapshots, escalation, JSON, room tag, retention and reset."
