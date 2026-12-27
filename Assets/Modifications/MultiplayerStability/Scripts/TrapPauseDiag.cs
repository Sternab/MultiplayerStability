// Paused rotation diagnostic. Rogue Trader 1.7 now null-checks the IK graph natively;
// the mod no longer replaces ForceRotateToDesired. Keep keyed breadcrumbs and exception
// evidence to validate that path. First 80 breadcrumbs per accepted pause episode;
// compare entries within each episode by (networkTick, unit, seq). Exceptions propagate unchanged.
// Diagnostic only, subset-safe. A logged exception does not by itself identify which
// write completed; compare matching invocation keys across peers before drawing conclusions.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kingmaker;
using Kingmaker.GameModes;
using Kingmaker.Mechanics.Entities;
using Kingmaker.Networking;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(AbstractUnitEntity), nameof(AbstractUnitEntity.ForceRotateToDesired))]
    internal static class ForceRotateToDesired_Diag_Patch
    {
        // Budget is per pause EPISODE: a session-lifetime cap would exhaust on earlier storms and erase the
        // successful peer's comparison evidence for the decisive episode (the 0.8.19 host
        // had 57 throwing calls before its first trap). The episode boundary is the accepted transition:
        // the budget resets at the ACCEPTED game-mode transition -- HandleGameModeChanged with newMode ==
        // Pause (StartMode is only a REQUEST that can be rejected or enqueued as a command, so a StartMode
        // prefix could reset on rejected/duplicate requests and misalign across peers); tick < lastTick
        // (save/reload regression) is the fallback reset.
        internal const int BreadcrumbCapPerEpisode = 80;
        internal static int s_breadcrumbs;
        internal static readonly Dictionary<string, int> s_perTickSeq = new Dictionary<string, int>();
        private static int s_seqTick = int.MinValue / 2;
        private static int s_lastTick = int.MinValue / 2;

        // Per-(tick, unit) invocation ordinal via a per-tick dictionary -- a last-call comparison collides
        // on interleaved batching (A,B,A in one tick gave A:0,B:0,A:0; UnitCommandBuffer.Tick produces
        // exactly that shape). Assigned ONLY to paused-window calls (the diagnostic key space) so unpaused
        // traffic cannot perturb the ordinals; computed in the prefix, carried to the finalizer via __state.
        private static void Prefix(AbstractUnitEntity __instance, out int __state)
        {
            __state = -1;
            try
            {
                if (!NetworkingManager.IsMultiplayer)
                    return;
                int tick = Game.Instance.RealTimeController.CurrentNetworkTick;
                if (tick < s_lastTick)
                    s_breadcrumbs = 0;                          // tick regression (save/reload): fallback reset
                s_lastTick = tick;
                if (!Game.Instance.IsPaused)
                    return;                                     // only the paused window is the suspect class
                if (tick != s_seqTick)
                {
                    s_perTickSeq.Clear();
                    s_seqTick = tick;
                }
                string unit = SafeName(__instance);
                DesyncWatch.RecordEvent("pausedRotate", unit);
                int seq;
                s_perTickSeq.TryGetValue(unit, out seq);
                s_perTickSeq[unit] = seq + 1;
                __state = seq;
                if (s_breadcrumbs >= BreadcrumbCapPerEpisode)
                    return;
                s_breadcrumbs++;
                MultiplayerStabilityMain.Log("[TrapDiag] ForceRotateToDesired(paused) unit=" + unit
                    + " tick=" + tick + " seq=" + seq
                    + " view=" + (__instance.View != null)
                    + (__instance.View != null
                        ? " visible=" + __instance.View.IsVisible
                          + " vt=" + (__instance.View.ViewTransform != null)
                          + " ik=" + IkState(__instance)
                        : "")
                    + (s_breadcrumbs == BreadcrumbCapPerEpisode ? " (episode cap reached; exceptions still logged)" : ""));
            }
            catch (Exception)
            {
                // log-only diagnostic: never interfere
            }
        }

        // The prefix records entry, not completion. Both peers can throw. Log best-effort
        // outside the breadcrumb budget and preserve the exception (unpaused seq = -1).
        private static Exception Finalizer(AbstractUnitEntity __instance, int __state, Exception __exception)
        {
            try
            {
                if (__exception != null && NetworkingManager.IsMultiplayer)
                {
                    MultiplayerStabilityMain.Log("[TrapDiag][EXC] ForceRotateToDesired threw: unit="
                        + SafeName(__instance)
                        + " tick=" + Game.Instance.RealTimeController.CurrentNetworkTick + " seq=" + __state
                        + " paused=" + Game.Instance.IsPaused
                        + " view=" + (__instance.View != null)
                        + (__instance.View != null
                            ? " visible=" + __instance.View.IsVisible
                              + " vt=" + (__instance.View.ViewTransform != null)
                              + " ik=" + IkState(__instance)
                            : "")
                        + " -> " + __exception.GetType().Name + ": " + __exception.Message);
                }
            }
            catch (Exception)
            {
            }
            return __exception;                                 // unchanged: diagnosis, not containment
        }

        private static string SafeName(AbstractUnitEntity unit)
        {
            try
            {
                return unit != null ? unit.UniqueId : "null";
            }
            catch (Exception)
            {
                return "?";
            }
        }

        // Exact episode boundary: the budget resets at the ACCEPTED transition -- Game.HandleGameModeChanged
        // (private; the point every peer's synchronized mode change actually executes) with newMode == Pause.
        // NOT Game.StartMode: that is a request that can be rejected (already-active, game-over) or enqueued
        // as a StartGameModeCommand, so a StartMode reset could fire on rejected/duplicate requests and
        // misalign across peers. The per-tick ordinal map is also cleared here so an
        // episode's keys start clean.
        [HarmonyPatch(typeof(Game), "HandleGameModeChanged",
            typeof(GameModeType), typeof(GameModeType))]
        internal static class PauseEpisode_Reset_Patch
        {
            private static void Prefix(GameModeType oldMode, GameModeType newMode)
            {
                try
                {
                    if (newMode == GameModeType.Pause)
                    {
                        s_breadcrumbs = 0;
                        s_perTickSeq.Clear();
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        // IkController/GrounderIk types are outside the template reference set -- null-chain reflectively.
        private static string IkState(AbstractUnitEntity unit)
        {
            try
            {
                var view = unit.View;
                var ik = AccessTools.Property(view.GetType(), "IkController")?.GetValue(view);
                if (ik == null)
                    return "noik";
                var grounder = AccessTools.Property(ik.GetType(), "GrounderIk")?.GetValue(ik);
                return grounder == null ? "nogrounder" : "ok";
            }
            catch (Exception)
            {
                return "?";
            }
        }
    }
}
