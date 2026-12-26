using System;
using HarmonyLib;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.RuleSystem.Rules.Damage;

namespace MultiplayerStability
{
    // Issue #3: AbilityCriticalHit broadcasts fake crits to global subscribers too.
    // Unlike an ordinary target-side attack rule, this callback is not scoped to
    // the defender. The bodyglove's counter consumes the wearer's protection.
    [HarmonyPatch(typeof(WarhammerWeaponHitTriggerTarget), nameof(WarhammerWeaponHitTriggerTarget.HandleFakeCritical))]
    internal static class PsychicBodygloveFix
    {
        private const string EffectBuff = "070e2710d3e04335b9a72fa626e0b7b3";
        private static bool s_loggedSkip;
        private static bool s_loggedError;

        internal static bool Prefix(WarhammerWeaponHitTriggerTarget __instance, RuleDealDamage __0)
        {
            if (!MultiplayerCompatibility.SimulationFixesEnabled || __0 == null)
                return true;

            try
            {
                // The component is shared. Resolve the wearer from this dispatch, not
                // the event sender, who is the attacker for Navigator ability crits.
                var runtime = __instance.Runtime;
                if (runtime.Fact?.Blueprint?.AssetGuid != EffectBuff)
                    return true;

                var wearer = runtime.Owner;
                var target = __0.TargetUnit;
                if (wearer == null || target == null || ReferenceEquals(wearer, target))
                    return true;
            }
            catch (Exception e)
            {
                if (!s_loggedError)
                {
                    s_loggedError = true;
                    MultiplayerStabilityMain.LogNoThrow(
                        "[BodygloveFix][ERR] Cannot resolve critical-hit context; using vanilla: " + e.Message);
                }
                return true;
            }

            if (!s_loggedSkip)
            {
                s_loggedSkip = true;
                MultiplayerStabilityMain.LogNoThrow(
                    "[BodygloveFix] Ignored a critical hit against a different unit.");
            }
            return false;
        }
    }
}
