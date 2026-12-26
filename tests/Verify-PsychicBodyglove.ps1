# Exercise the actual Harmony prefix with a stand-in for the per-event runtime.
# This does not simulate the game's event bus, damage rules or multiplayer.
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot '..\Assets\Modifications\MultiplayerStability\Scripts\PsychicBodygloveFix.cs'
$source = Get-Content -Raw -LiteralPath $file
Add-Type -TypeDefinition ($source + @'

namespace HarmonyLib
{
    public class HarmonyPatch : Attribute { public HarmonyPatch(Type type, string method) {} }
}
namespace Kingmaker.RuleSystem.Rules.Damage
{
    public class RuleDealDamage { public object TargetUnit; }
}
namespace Kingmaker.Designers.Mechanics.Facts
{
    public class WarhammerWeaponHitTriggerTarget
    {
        public void HandleFakeCritical() {}
        public bool MissingContext;
        public WarhammerWeaponHitTriggerTarget Runtime =>
            MissingContext ? throw new InvalidOperationException() : this;
        public WarhammerWeaponHitTriggerTarget Fact => this;
        public WarhammerWeaponHitTriggerTarget Blueprint => this;
        public string AssetGuid;
        public object Owner;
    }
}
namespace MultiplayerStability
{
    static class MultiplayerCompatibility { public static bool SimulationFixesEnabled; }
    static class MultiplayerStabilityMain
    {
        public static int Notices;
        public static void LogNoThrow(string message) { Notices++; }
    }
    public static class TestBodyglove
    {
        public static void Run()
        {
            var wearer = new object();
            var other = new object();
            var hit = new RuleDealDamage { TargetUnit = other };
            var trigger = new WarhammerWeaponHitTriggerTarget {
                Owner = wearer, AssetGuid = "070e2710d3e04335b9a72fa626e0b7b3"
            };
            void Check(bool runOriginal, string scenario)
            {
                if (PsychicBodygloveFix.Prefix(trigger, hit) != runOriginal)
                    throw new Exception("Wrong decision: " + scenario);
            }

            Check(true, "solo or no exact peer decision");
            MultiplayerCompatibility.SimulationFixesEnabled = true;
            foreach (int calls in new[] { 7, 1, 1, 5, 1, 1 })
                for (int i = 0; i < calls; i++)
                    Check(false, "critical hit on another unit");
            if (MultiplayerStabilityMain.Notices != 1) throw new Exception("Expected one activation notice");
            hit.TargetUnit = wearer;
            Check(true, "wearer hit after other targets");
            trigger.Owner = other;
            Check(false, "another wearer receives the same event");
            hit.TargetUnit = null;
            Check(true, "no target unit");
            hit.TargetUnit = wearer;
            trigger.Owner = null;
            Check(true, "no owner");
            trigger.Owner = other;
            trigger.MissingContext = true;
            Check(true, "runtime unavailable");
            trigger.MissingContext = false;
            trigger.AssetGuid = "dab448cbe62147939c3b376654bbe5d8";
            Check(true, "different buff");
        }
    }
}
'@)
[MultiplayerStability.TestBodyglove]::Run()
Write-Host 'PASS: bodyglove target filtering, repeated callbacks, compatibility gate and fail-open paths.'
