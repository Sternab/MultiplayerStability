# Compile the actual startup, handshake and barrier code against controlled substitutes.
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../Assets/Modifications/MultiplayerStability/Scripts'
$parts = foreach ($name in 'MultiplayerStabilityMain','MultiplayerCompatibility','SequencedLocks','LoadingScreenRngFix') {
    Get-Content -Raw -LiteralPath (Join-Path $scripts "$name.cs")
}
$imports = ($parts -split '\r?\n' | Where-Object { $_ -match '^using ' } | Sort-Object -Unique) -join "`n"
$body = ($parts -replace '(?m)^using [^\n]+','') -join "`n"
$test = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'NetworkTests.cs')
Add-Type -TypeDefinition ($imports + "`n" + $body + "`n" + $test)
[MultiplayerStability.NetworkTests]::Run()
