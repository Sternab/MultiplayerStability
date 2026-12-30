param(
    [Parameter(Mandatory=$true)][string]$Managed,
    [Parameter(Mandatory=$true)][string]$ModDll,
    [Parameter(Mandatory=$true)][string]$Dnlib
)
$ErrorActionPreference = 'Stop'
Add-Type -Path $Dnlib
$context = [dnlib.DotNet.ModuleDef]::CreateModuleContext()
$context.AssemblyResolver.PreSearchPaths.Add((Resolve-Path $Managed).Path)
$modules = @('Code', 'RogueTrader.GameCore', 'StatefulRandom', 'Kingmaker.Utility.Random') | ForEach-Object {
    [dnlib.DotNet.ModuleDefMD]::Load((Join-Path $Managed ($_ + '.dll')), $context)
}
$mod = [dnlib.DotNet.ModuleDefMD]::Load((Resolve-Path $ModDll).Path, $context)
$watchPath = Join-Path (Split-Path (Resolve-Path $ModDll).Path) 'MultiplayerStability.InstallCheck.dll'
$watch = [dnlib.DotNet.ModuleDefMD]::Load($watchPath, $context)
foreach ($dll in @($mod, $watch)) {
    if ($dll.Assembly.Version.ToString() -ne '1.3.1.0') { throw "Wrong version: $($dll.Assembly.FullName)" }
    $entries = @($dll.GetTypes().Methods | Where-Object {
        $_.CustomAttributes.AttributeType.FullName -contains 'Kingmaker.Modding.OwlcatModificationEnterPointAttribute'
    })
    if ($entries.Count -ne 1) { throw "Expected one Owlcat entry point: $($dll.Assembly.FullName)" }
}
if ($watch.GetAssemblyRefs().Name -contains 'MultiplayerStability') { throw 'Checker depends on main DLL' }
$types = @{}
foreach ($module in $modules) { foreach ($type in $module.GetTypes()) { $types[$type.FullName] = $type } }
if ($modules[0].Mvid.ToString() -ne 'a50d09c8-baa5-4ad2-b8cd-03a8bf88362f') {
    throw 'Unreviewed Code.dll. Review targets and the runtime build guard before changing this assertion.'
}
$guard = $mod.GetTypes() | Where-Object FullName -eq 'MultiplayerStability.EngineBuildGuard'
$supportedId = $guard.Fields | Where-Object { [string]$_.Name -eq 'SupportedModuleId' }
if (!$supportedId -or [string]$supportedId.Constant.Value -ne $modules[0].Mvid.ToString()) {
    throw 'The compiled engine-build guard does not match the inspected engine module.'
}

function Find-Method([string]$type, [string]$name, $parameters) {
    if (!$types.ContainsKey($type)) { throw "Missing type: $type" }
    $matches = @($types[$type].Methods | Where-Object { [string]$_.Name -eq $name })
    if ($null -ne $parameters) {
        $matches = @($matches | Where-Object {
            (($_.MethodSig.Params | ForEach-Object FullName) -join '|') -eq ($parameters -join '|')
        })
    }
    if ($matches.Count -ne 1) { throw "$type.$name resolved $($matches.Count) methods" }
    return $matches[0]
}

# Empty HarmonyPatch attributes use explicit target discovery in these classes.
$dynamic = @{
    'SyncStateCheckerController_Tick_RngTrace_Patch' = @(@('Kingmaker.Controllers.Net.SyncStateCheckerController','Kingmaker.Controllers.Interfaces.IControllerTick.Tick'))
    'SyncStateCheckerController_CheckHash_Attribution_Patch' = @(@('Kingmaker.Controllers.Net.SyncStateCheckerController','CheckHash'))
    'FogGateFix' = @(
        @('Kingmaker.EntitySystem.Entities.AreaEffectEntity','ShouldUnitBeInside','Kingmaker.EntitySystem.Entities.BaseUnitEntity'),
        @('Kingmaker.Controllers.Combat.UnitCombatJoinController','ShouldStartCombat'),
        @('Kingmaker.LOSGetter','GetBaseValue'),
        @('Kingmaker.View.UnitMovementAgentBase','TickMovement'),
        @('Kingmaker.View.UnitMovementAgentBase','get_CurrentMaxSpeed'),
        @('Kingmaker.Controllers.MapObjects.PartyAwarenessController','Tick'),
        @('Kingmaker.RicochetHelper','GetPossibleRicochetTargets')
    )
    'WeatherCombatExitDiag' = @(@('Kingmaker.Controllers.WeatherController','HandlePartyCombatStateChanged','System.Boolean'))
    'InclemencyController_SetNewInclemency_Diag_Patch' = @(@('Kingmaker.Controllers.InclemencyController','SetNewInclemency','Owlcat.Runtime.Visual.Effects.WeatherSystem.InclemencyType','System.Boolean','System.Nullable`1<System.Single>'))
}
$classes = 0
$targets = 0
foreach ($patch in $mod.GetTypes()) {
    $attributes = @($patch.CustomAttributes | Where-Object TypeFullName -eq 'HarmonyLib.HarmonyPatch')
    if (!$attributes.Count) { continue }
    $classes++
    $type = $null; $name = $null; $parameters = $null; $kind = 0
    foreach ($attribute in $attributes) {
        foreach ($arg in $attribute.ConstructorArguments) {
            switch ($arg.Type.FullName) {
                'System.Type' { $type = $arg.Value.FullName }
                'System.String' { $name = [string]$arg.Value }
                'System.Type[]' { $parameters = @($arg.Value | ForEach-Object { $_.Value.FullName }) }
                'HarmonyLib.MethodType' { $kind = [int]$arg.Value }
            }
        }
    }
    $resolved = @()
    if ($type) {
        if ($kind -eq 1) { $name = 'get_' + $name }
        if ($kind -eq 2) { $name = 'set_' + $name }
        $resolved = @(Find-Method $type $name $parameters)
    } else {
        $entries = $dynamic[[string]$patch.Name]
        if (!$entries) { throw "Unmapped dynamic target: $($patch.FullName)" }
        if ($entries[0] -is [string]) { $entries = @(,$entries) }
        foreach ($entry in $entries) {
            $args = if ($entry.Count -gt 2) { @($entry[2..($entry.Count-1)]) } else { $null }
            $resolved += Find-Method $entry[0] $entry[1] $args
        }
    }
    $targets += $resolved.Count
    foreach ($method in $resolved) {
        if ([string]$patch.Name -eq 'FogGateFix' -or [string]$patch.Name -eq 'TurnController_SetTime_DeterministicAiSpeed_Patch') {
            $getter = if ($method.DeclaringType.FullName -eq 'Kingmaker.LOSGetter') { 'get_IsVisibleForPlayer' } else { 'get_IsInFogOfWar' }
            $count = @($method.Body.Instructions | Where-Object {
                $_.OpCode.Name -in @('call','callvirt') -and $_.Operand.Name -eq $getter -and
                $_.Operand.DeclaringType.FullName -eq 'Kingmaker.EntitySystem.Entities.Base.Entity'
            }).Count
            if ($count -ne 1) { throw "$($method.FullName): expected one $getter, found $count" }
        }
    }
    Write-Output "TARGET OK $($patch.FullName): $($resolved.Count)"
}
if ($classes -ne 45 -or $targets -ne 51) { throw "Unexpected patch inventory: $classes classes / $targets targets" }
# The loading VM must still return the serialized stream on normal loads. The
# replacement must still be explicitly excluded from the game's RNG snapshots.
$rng = 'Kingmaker.Utility.Random.PFStatefulRandom'
$getter = Find-Method 'Kingmaker.Code.UI.MVVM.VM.LoadingScreen.LoadingScreenVM' 'get_Random' @()
$source = @($getter.Body.Instructions | Where-Object {
    $_.OpCode.Name -eq 'ldsfld' -and $_.Operand.DeclaringType.FullName -eq $rng -and $_.Operand.Name -eq 'LoadingScreen'
})
if ($getter.MethodSig.RetType.FullName -ne 'Kingmaker.Utility.StatefulRandom.StatefulRandom' -or $source.Count -ne 1) {
    throw 'Review LoadingScreenVM.Random before redirecting its result.'
}
$collect = (Find-Method $rng 'CollectSerializableStatefulRandom' @()).Body.Instructions
$excluded = foreach ($i in 0..($collect.Count - 2)) {
    if ($collect[$i].OpCode.Name -eq 'ldsfld' -and $collect[$i].Operand.DeclaringType.FullName -eq $rng -and
        $collect[$i+1].Operand.Name -eq 'Remove') { [string]$collect[$i].Operand.Name }
}
if ('UI' -notin $excluded -or 'LoadingScreen' -in $excluded) {
    throw 'Review the serialized RNG stream list before redirecting loading screens.'
}
# Inspect the state machine, not just the public async wrapper.
$upload = @($types.Values | Where-Object {
    $_.FullName -like 'Kingmaker.Networking.SaveNetManager/<UploadSave>d__*'
})
if ($upload.Count -ne 1) { throw 'Review the UploadSave state machine.' }
$body = (Find-Method $upload[0].FullName 'MoveNext' @()).Body.Instructions
$close = @($body | Where-Object { $_.Operand.Name -eq 'CloseRoom' })
$send = @($body | Where-Object {
    $_.Operand.FullName -eq 'System.Boolean Kingmaker.Networking.PhotonManager::SendMessageToOthers(System.Byte)'
})
if ($close.Count -ne 1 -or $send.Count -ne 1 -or $close[0].Offset -ge $send[0].Offset -or
    $body[($body.IndexOf($send[0]) - 1)].OpCode.Name -ne 'ldc.i4.1') {
    throw 'Review changed LoadSave call or CloseRoom order before enabling save decisions.'
}
# 1.7.2.2639 uses WasDesync to force a full reload. Both peers must keep using
# the sender's decision; our reporting code must not clear the native latch.
$reload = @($body | Where-Object { $_.Operand.FullName -eq 'System.Boolean Kingmaker.Networking.SyncNetManager::get_WasDesync()' })
$closeCall = 'System.Void Kingmaker.Networking.PhotonManager::CloseRoom(Kingmaker.Networking.PhotonActorNumber[],System.String[],System.Boolean)'
$metaField = 'System.Boolean Kingmaker.Networking.SaveMetaData::forceReloadAllScenes'
$meta = @($types.Values | Where-Object {
    $_.FullName -like 'Kingmaker.Networking.SaveNetManager/*/<<UploadSave>g__SendSaveMeta*'
})
if ($reload.Count -ne 1 -or $reload[0].Offset -ge $close[0].Offset -or
    $close[0].Operand.FullName -ne $closeCall -or $meta.Count -ne 1) {
    throw 'Review native save upload and full-scene reload decision.'
}
$write = (Find-Method $meta[0].FullName 'MoveNext' @()).Body.Instructions
$read = (Find-Method 'Kingmaker.Networking.SaveNetManager' 'OnSaveMetaReceived' $null).Body.Instructions
$incoming = @($read | Where-Object { $_.Operand.FullName -eq $closeCall })
if (!($write | Where-Object { $_.OpCode.Name -eq 'stfld' -and $_.Operand.FullName -eq $metaField }) -or
    $incoming.Count -ne 1 -or $read[($read.IndexOf($incoming[0]) - 1)].Operand.FullName -ne $metaField) {
    throw 'Review native scene reload flag in the save metadata.'
}
$watcher = $mod.Find('MultiplayerStability.DesyncWatch', $false)
if (!$watcher -or ($watcher.Methods.Body.Instructions | Where-Object {
    $_.Operand.Name -eq 'set_WasDesync' -or ($_.OpCode.Name -eq 'ldstr' -and
        $_.Operand -in @('WasDesync','m_DesyncTickFirst','m_DesyncTickLast'))
})) { throw 'Review DesyncWatch: it must leave native reload state intact.' }
# The boss refresh uses this public callback locally. It must remain a direct
# forwarder, not switch the active weapon set or send an equipment notification.
$feature = 'Kingmaker.UnitLogic.FactLogic.EnableAttackWithPairedWeapon'
$refresh = Find-Method $feature 'HandleUnitChangeActiveEquipmentSet' @()
$ops = @($refresh.Body.Instructions | Where-Object { $_.OpCode.Name -ne 'nop' })
if (($ops.OpCode.Name -join ',') -ne 'ldarg.0,call,ret' -or
    $ops[1].Operand.Name -ne 'UpdateAbilityWeaponGroups' -or
    $ops[1].Operand.DeclaringType.FullName -ne $feature) {
    throw 'Unexpected paired-weapon refresh callback. Review before using it from the AI hook.'
}
$null = Find-Method 'Kingmaker.Utility.StatefulRandom.Rand' 'Get' @()

$refs = 0
foreach ($reference in @($mod.GetMemberRefs()) + @($watch.GetMemberRefs())) {
    if ($reference.DeclaringType.DefinitionAssembly.Name -notin @('Code','RogueTrader.GameCore','StatefulRandom','Kingmaker.Utility.Random')) { continue }
    $refs++
    if (!$reference.Resolve()) { throw "Unresolved engine member: $($reference.FullName)" }
}
foreach ($spec in @(
    @('Kingmaker.EntitySystem.EntityFact','m_ComponentsData'),
    @('Kingmaker.Controllers.WeatherController','m_WeatherInclemencyController'),
    @('Kingmaker.Controllers.WeatherController','m_WindInclemencyController'),
    @('Kingmaker.Controllers.InclemencyController','m_WeatherData'),
    @('Kingmaker.Networking.SyncNetManager','m_DesyncDetectionStrategy'),
    @('Kingmaker.Networking.SlidingWindowDesyncDetectionStrategy','m_PotentialDesyncHandler'),
    @('Kingmaker.Networking.SlidingWindowDesyncDetectionStrategy','m_SeriousDesyncHandler'),
    @('Kingmaker.Networking.Desync.CompositeDesyncHandler','m_Collectors'),
    @('Kingmaker.GameCommands.DialogAnswerGameCommand','m_Tick'),
    @('Kingmaker.GameCommands.DialogAnswerGameCommand','m_Answer'),
    @('Kingmaker.Controllers.PauseController','m_PausedPlayer')
)) {
    if (!($types[$spec[0]].Fields | Where-Object { [string]$_.Name -eq $spec[1] })) { throw "Missing reflected field: $spec" }
}
Write-Output "PASS: $classes patch classes, $targets target bindings, 8 transpiler patterns, $refs engine member references; native reload decision, manual RNG hook and diagnostic fields checked. No engine code executed."
$watch.Dispose()
$mod.Dispose()
foreach ($module in $modules) { $module.Dispose() }
