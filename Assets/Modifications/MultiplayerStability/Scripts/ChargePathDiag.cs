// TurnBasedPathfindingService.FindPathChargeTB_Blocking (1.7.2.2549) checks full,
// then partial paths before recomputing. The partial lookup can cut a cached path
// at the desired node without checking target identity. MoveAlongPath uses the
// last node as the caster position. Preview and simulation queues are separate;
// the old same-tile report does not prove a current-build desync.
//
// A compatible save disables only the partial lookup. Look for a clean install,
// the activation line and no partial hits during that epoch. The source tag is
// shared diagnostic state, not a reentrant invocation ID. Silence alone cannot
// verify the hook. Routine paths are limited to 64 per process.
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

        // Partial-cache records are expected when the save decision selects vanilla.
        [HarmonyPatch(typeof(TurnBasedPathfindingService), "FindPartialCachedPath",
            typeof(UnitMovementAgentBase), typeof(Vector3), typeof(Vector3), typeof(bool))]
        internal static class Partial_Patch
        {
            private static bool s_loggedActive;

            private static bool Prefix(ref object __result)
            {
                if (!MultiplayerCompatibility.SimulationFixesEnabled)
                    return true;                                 // solo/unresolved/mixed: vanilla reuse
                // A logging failure must not restore a suppressed lookup.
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
