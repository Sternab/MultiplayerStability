// Dash-through delivery mitigation retained for Rogue Trader 1.7.
// MoveAlongPath still polls the local movement agent and filters targets by live distance.
// Defer delivery while the synchronized IsCharging flag is set, then handle the precomputed
// targets in UniqueId order after the caster's mechanics position reaches the endpoint.
// Delivering at the first poll previously broke Charge's final melee attack by resolving it
// from the starting position. The endpoint ordering is intentionally preserved here.
// 1.7 adds an isMoving argument and changes target enumeration; bind the exact new signature.
// The local completion tick can still differ. This stabilizes the delivered target set and
// position, not every tick-sensitive downstream effect. Exact parity required; solo is vanilla.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Mechanics.Entities;
using Kingmaker.Networking;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(AbilityCustomDirectMovement), "HandleNecessaryTargets",
        typeof(AbilityExecutionContext), typeof(MechanicEntity[]), typeof(HashSet<MechanicEntity>),
        typeof(float), typeof(bool))]
    internal static class AbilityCustomDirectMovement_HandleNecessaryTargets_Deterministic_Patch
    {
        private delegate void HandleTargetDelegate(
            AbilityCustomDirectMovement self,
            AbilityExecutionContext context,
            MechanicEntity target);
        private static HandleTargetDelegate s_handleTarget;

        private static bool s_loggedActive;
        private static bool s_loggedError;
        private static readonly MechanicEntity[] s_empty = new MechanicEntity[0];

        private static bool Prepare()
        {
            try
            {
                MethodInfo method = AccessTools.Method(
                    typeof(AbilityCustomDirectMovement),
                    "HandleTarget",
                    new[] { typeof(AbilityExecutionContext), typeof(MechanicEntity) });
                if (method == null)
                {
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DashFix][ERR] HandleTarget signature not found; patch inactive.");
                    return false;
                }
                s_handleTarget = AccessTools.MethodDelegate<HandleTargetDelegate>(method);
                return s_handleTarget != null;
            }
            catch (Exception e)
            {
                MultiplayerStabilityMain.LogNoThrow(
                    "[DashFix][ERR] HandleTarget binding failed; patch inactive: " + e.Message);
                return false;
            }
        }

        private static bool Prefix(AbilityCustomDirectMovement __instance, AbilityExecutionContext context,
            MechanicEntity[] targets, HashSet<MechanicEntity> handledTargets, ref IEnumerable<MechanicEntity> __result)
        {
            try
            {
                if (!MultiplayerCompatibility.SimulationFixesEnabled)
                    return true;
                // The final call is after MoveAlongPath writes the endpoint and clears this hashed flag.
                // This identifies the endpoint phase; it does not make the locally-driven completion tick equal.
                var casterUnit = context.Caster as BaseUnitEntity;
                if (casterUnit == null)
                    return true;
                if (casterUnit.State.IsCharging)
                {
                    __result = s_empty;
                    return false;
                }
                var pending = new List<MechanicEntity>();
                foreach (var target in targets)
                {
                    if (!handledTargets.Contains(target))
                        pending.Add(target);
                }
                pending.Sort((a, b) => string.CompareOrdinal(a.UniqueId, b.UniqueId));
                foreach (var target in pending)
                {
                    try
                    {
                        s_handleTarget(__instance, context, target);
                    }
                    catch (Exception e)
                    {
                        MultiplayerStabilityMain.LogNoThrow(
                            "[DashFix][ERR] target actions failed for " + target + ": " + e.Message);
                    }
                    handledTargets.Add(target);
                }
                __result = pending;
                if (!s_loggedActive && pending.Count > 0)
                {
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DashFix] Active; " + pending.Count
                        + " deferred target(s) handled at the charge endpoint.");
                    s_loggedActive = true;
                }
                return false;
            }
            catch (Exception e)
            {
                if (!s_loggedError)
                {
                    s_loggedError = true;
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DashFix][ERR] falling back to vanilla delivery: " + e);
                }
                return true;
            }
        }
    }
}
