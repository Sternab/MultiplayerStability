// Charge-path cache fix and diagnostic. A tester reported a desync after charge, attack, and parry
// with the caster and target on the same tile. ChargeBuff appeared 12-13 ticks before both first
// mismatches.
//
// In Rogue Trader 1.7, TurnBasedPathfindingService.FindPathChargeTB_Blocking still tries
// FindFullCachedPath, then FindPartialCachedPath, then ComputeAndCachePath. The partial lookup matches on
// caster, origin, and ignoreBlockers, but not destination or target identity. It then finds the destination
// as a node index inside a cached path and cuts there. 1.7 separates preview and simulation queues
// by IsSimulationTick. Reuse within either queue is still target-blind; the historical cross-peer
// failure is not proven on this build. Charge
// delivery's MoveAlongPath then writes context.Caster.Position = lastNode.Vector3Position.
// The reviewed Dark Heresy implementation removed the partial lookup and
// requires target identity on full-cache hits
// (DH PathfindingService :713).
//
// Since v0.8.30, multiplayer disables partial-cache reuse by returning null from the prefix.
// Exact target-checked hits stay cached, unmatched paths recompute, and solo is unchanged. This changes
// simulation behavior, so the v0.9 compatibility decision enables it only under exact-build parity.
//
// The resolution diagnostic remains enabled. Its installation evidence is limited because the
// prefix and postfix live in the same patch class, so silence alone is inconclusive (a failed install
// removes both). Verification of the fix requires all three: (1) no [Init][ERR] for Partial_Patch at boot,
// (2) the one-time "[ChargeFix] Active" line, (3) no subsequent "partial-cache" source line in MP.
// Diagnostics log the first 64 routine charge-path resolutions per process with source
// (exact-cache / partial-cache / computed), caster, origin/destination, target id+position, and the
// resolved path's final node (read reflectively because GraphNode lives in the A* assembly).
// A partial-cache result while the exact-build fix is active always logs because it is an invariant
// violation. UI previews can call this path repeatedly, so routine records are bounded.
using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Entities.Base;
using Kingmaker.Networking;
using Kingmaker.Pathfinding;
using Kingmaker.View;
using UnityEngine;

namespace MultiplayerStability
{
    internal static class ChargePathDiag
    {
        private const int MaxRoutineRecords = 64;
        private static string s_lastSource = "none";
        private static int s_routineRecords;
        private static bool s_loggedSuppression;

        private static void Note(string source)
        {
            s_lastSource = source;
        }

        [HarmonyPatch(typeof(TurnBasedPathfindingService), "FindFullCachedPath",
            typeof(UnitMovementAgentBase), typeof(Vector3), typeof(Vector3), typeof(bool), typeof(MechanicEntity))]
        internal static class Full_Patch
        {
            private static void Postfix(object __result)
            {
                if (__result != null)
                    Note("exact-cache");
            }
        }

        // In multiplayer, partial-cache reuse is disabled because the lookup omits target identity.
        // Exact target-checked hits remain enabled and vanilla recomputes when no exact match exists.
        // Solo is unchanged. The diagnostic postfix remains enabled:
        // a "partial-cache" source line in MP would mean the fix is not holding.
        [HarmonyPatch(typeof(TurnBasedPathfindingService), "FindPartialCachedPath",
            typeof(UnitMovementAgentBase), typeof(Vector3), typeof(Vector3), typeof(bool))]
        internal static class Partial_Patch
        {
            private static bool s_loggedActive;

            private static bool Prefix(ref object __result)
            {
                if (!MultiplayerCompatibility.SimulationFixesEnabled)
                    return true;                                 // solo/unresolved/mixed: vanilla reuse
                // Once exact parity is confirmed, suppression is unconditional. Logging is best-effort and
                // can never route back to the defective lookup (the activation-log-in-fail-open pattern has now
                // bitten three times; rule: activation logs never live inside fail-open trys).
                __result = null;
                LogActiveOnce();
                return false;                                    // no partial reuse: fall through to compute
            }

            private static void LogActiveOnce()
            {
                try
                {
                    if (s_loggedActive)
                        return;
                    MultiplayerStabilityMain.Log("[ChargeFix] Active -- partial charge-path cache reuse disabled in multiplayer (exact hits kept; unmatched paths recompute).");
                    s_loggedActive = true;       // latch AFTER success: a failed log retries later, so the
                                                 // verification signal is never permanently lost
                }
                catch (Exception)
                {
                }
            }

            private static void Postfix(object __result)
            {
                if (__result != null)
                    Note("partial-cache");
            }
        }

        [HarmonyPatch(typeof(TurnBasedPathfindingService), "ComputeAndCachePath",
            typeof(UnitMovementAgentBase), typeof(Vector3), typeof(Vector3), typeof(bool), typeof(MechanicEntity))]
        internal static class Computed_Patch
        {
            private static void Postfix(object __result)
            {
                if (__result != null)
                    Note("computed");
            }
        }

        [HarmonyPatch(typeof(TurnBasedPathfindingService), nameof(TurnBasedPathfindingService.FindPathChargeTB_Blocking),
            typeof(UnitMovementAgentBase), typeof(Vector3), typeof(Vector3), typeof(bool), typeof(MechanicEntity))]
        internal static class Entry_Patch
        {
            private static void Prefix()
            {
                s_lastSource = "none";
            }

            private static void Postfix(UnitMovementAgentBase agent, Vector3 origin, Vector3 destination,
                object targetEntity, object __result)
            {
                try
                {
                    if (!NetworkingManager.IsMultiplayer)
                        return;
                    if (Game.Instance.RealTimeController.IsSimulationTick)
                        DesyncWatch.RecordEvent("chargePath", s_lastSource);
                    bool invariantViolation =
                        MultiplayerCompatibility.SimulationFixesEnabled
                        && string.Equals(s_lastSource, "partial-cache", StringComparison.Ordinal);
                    if (!invariantViolation && s_routineRecords >= MaxRoutineRecords)
                    {
                        if (!s_loggedSuppression)
                        {
                            s_loggedSuppression = true;
                            MultiplayerStabilityMain.LogNoThrow(
                                "[ChargeDiag] Routine path records capped at "
                                + MaxRoutineRecords
                                + "; an exact-build partial-cache violation will still log.");
                        }
                        return;
                    }
                    if (!invariantViolation)
                        s_routineRecords++;

                    var sb = new System.Text.StringBuilder(224);
                    sb.Append("[ChargeDiag] path source=").Append(s_lastSource)
                      .Append(" tick=").Append(Game.Instance.RealTimeController.CurrentNetworkTick)
                      .Append(" caster=").Append(agent != null && agent.Unit != null ? agent.Unit.UniqueId : "?")
                      .Append(" origin=").Append(origin.ToString("F1"))
                      .Append(" dest=").Append(destination.ToString("F1"));
                    var target = targetEntity as Entity;
                    sb.Append(" target=").Append(target != null ? target.UniqueId : "null");
                    try
                    {
                        if (target != null)
                        {
                            var posProp = AccessTools.Property(target.GetType(), "Position");
                            var pos = posProp != null ? posProp.GetValue(target) : null;
                            if (pos is Vector3 v)
                                sb.Append(" targetPos=").Append(v.ToString("F1"));
                        }
                    }
                    catch (Exception) { sb.Append(" targetPos=?"); }
                    sb.Append(" pathEnd=").Append(PathEnd(__result));
                    MultiplayerStabilityMain.Log(sb.ToString());
                }
                catch (Exception)
                {
                    // log-only diagnostic: never interfere
                }
            }
        }

        // The path node list references the A* assembly -- walk it reflectively: __result.path is a
        // List<GraphNode>; the last node's Vector3Position is the landing point delivery will write.
        private static string PathEnd(object path)
        {
            try
            {
                if (path == null)
                    return "null";
                var nodes = AccessTools.Field(path.GetType(), "path")?.GetValue(path) as IList;
                if (nodes == null || nodes.Count == 0)
                    return "empty";
                var last = nodes[nodes.Count - 1];
                var pos = AccessTools.Property(last.GetType(), "Vector3Position")?.GetValue(last);
                return pos is Vector3 v ? v.ToString("F1") : "?";
            }
            catch (Exception)
            {
                return "?";
            }
        }
    }
}
