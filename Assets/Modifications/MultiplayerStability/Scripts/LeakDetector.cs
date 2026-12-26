// Out-of-tick leak detector (v0.7.0). Reports a leaking call site on one machine before a paired
// desync capture is available. It only collects during multiplayer.
//
// Several confirmed desyncs involved view code drawing a hashed RNG stream or minting a hashed
// entity/fact id outside deterministic execution. This class has one testable invariant:
//
//     A serializable PFStatefulRandom draw should occur inside a deterministic simulation tick.
//
// Implementation:
//   - Rand.Get() (Rand.cs:50) is the common entry point for hashed RNG draws and uuid allocation
//     (Uuid.CreateGuid -> m_Random.Range -> Rand.Get).
//   - PFStatefulRandom.Serializable (PFStatefulRandom.cs:311) identifies the hashed streams; each
//     StatefulRandom exposes .Rand (the Rand instance Get() runs on) and .Name.
//   - RealTimeController.IsSimulationTick (RealTimeController.cs:334) identifies simulation execution.
//   - Rand.Get()'s built-in DisableStatefulRandomContext branch (Rand.cs:52) already diverts whitelisted
//     view-time draws to the non-hashed fallback.
//   - Count observed multiplayer draws, with a bounded caller sample. The fact
//     hook independently records blueprint and owner, not a guessed attribution.
//
// A Harmony prefix samples a main-thread draw when the Rand belongs to a hashed stream, execution is
// outside a simulation tick, and DisableStatefulRandomContext is not active. The stack identifies the
// call site for review.
//
// This component is log-only and never changes a draw. Automatically diverting an out-of-tick draw to
// the non-deterministic fallback would create a desync when the report is a false positive, such as
// legitimate simulation work immediately outside the IsSimulationTick bracket. Reports are used to tune
// the allow-list and identify call sites; they are not suppressed automatically.
//
// Limits: (a) Rand.Get() is small and a JIT-inlining candidate. Patching during initialization should
// precede gameplay JIT. The old weather reproduction is no longer a valid activation test in 1.7,
// which reroutes those draws natively; silence there does not prove this hook is installed.
// (b) Off-main-thread draws are skipped because IsSimulationTick cannot be read safely there.
// (c) Mechanics paths that read a view flag without calling Rand.Get are outside this detector's scope.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using HarmonyLib;
using Kingmaker;
using Kingmaker.ElementsSystem.ContextData;
using Kingmaker.EntitySystem.Persistence;
using Kingmaker.Networking;
using Kingmaker.Utility.Random;
using Kingmaker.Utility.StatefulRandom;

namespace MultiplayerStability
{
    internal static class LeakDetector
    {
        // Reference-identity map: each hashed stream's Rand instance -> its name (Rand does not override
        // Equals/GetHashCode, so the default Dictionary compares by reference -- exactly what we want).
        private static Dictionary<Rand, string> s_hashedStreams;
        private static Rand s_globalUuidRand;
        private static int s_mainThreadId;
        private static readonly HashSet<string> Reported = new HashSet<string>();
        private const int SamplesPerTick = 4;
        private static int s_sampleTick = int.MinValue;
        private static readonly HashSet<Rand> Sampled = new HashSet<Rand>();
        private static readonly HashSet<Rand> OutsideSamples = new HashSet<Rand>();
        private const int MaxDistinctSites = 256;
        private static bool s_siteTableCapLogged;

        internal static void Wire(Harmony harmony)
        {
            try
            {
                s_mainThreadId = Thread.CurrentThread.ManagedThreadId;
                s_hashedStreams = new Dictionary<Rand, string>();
                s_globalUuidRand = null;
                foreach (var stream in PFStatefulRandom.Serializable)
                {
                    if (stream != null && stream.Rand != null && !s_hashedStreams.ContainsKey(stream.Rand))
                        s_hashedStreams[stream.Rand] = stream.Name;
                    if (stream != null && stream.Rand != null
                        && string.Equals(stream.Name, "GlobalUuid", StringComparison.Ordinal))
                    {
                        s_globalUuidRand = stream.Rand;
                    }
                }
                var target = AccessTools.Method(typeof(Rand), nameof(Rand.Get));
                if (target == null)
                    throw new MissingMethodException(typeof(Rand).FullName, nameof(Rand.Get));
                var prefix = new HarmonyMethod(AccessTools.Method(typeof(LeakDetector), nameof(OnRandGet)));
                harmony.Patch(target, prefix: prefix);
                MultiplayerStabilityMain.LogNoThrow("[LeakDetector] Armed in multiplayer; watching " + s_hashedStreams.Count
                    + " hashed RNG streams for candidate out-of-tick draws (log-only).");
                if (s_globalUuidRand == null)
                {
                    MultiplayerStabilityMain.LogNoThrow(
                        "[LeakDetector][WARN] GlobalUuid stream not found; in-tick UUID caller "
                        + "attribution is unavailable.");
                }
            }
            catch (Exception e)
            {
                MultiplayerStabilityMain.LogNoThrow("[LeakDetector][ERR] failed to arm, disabled: " + e);
                s_hashedStreams = null;
            }
        }

        // Count every observed main-thread draw, even when caller sampling is exhausted.
        private static void OnRandGet(Rand __instance)
        {
            try
            {
                if (s_hashedStreams == null)
                    return;
                if (Thread.CurrentThread.ManagedThreadId != s_mainThreadId)
                    return;                                   // do not touch Game/Unity state from worker threads
                var game = Game.Instance;
                var rtc = game != null ? game.RealTimeController : null;
                if (rtc == null)
                    return;
                if (!s_hashedStreams.TryGetValue(__instance, out string name)
                    || !NetworkingManager.IsMultiplayer
                    || ContextData<DisableStatefulRandomContext>.Current)
                    return;
                bool inTick = rtc.IsSimulationTick;
                int tick = rtc.CurrentNetworkTick;
                DesyncWatch.RecordEvent(inTick ? "draw" : "outside", name);
                if (s_sampleTick != tick)
                {
                    s_sampleTick = tick;
                    Sampled.Clear();
                    OutsideSamples.Clear();
                }
                // Keep counts even after the stack budget is spent. Reserve one
                // sample for GlobalUuid, which can mint hundreds of IDs in one tick.
                int limit = ReferenceEquals(__instance, s_globalUuidRand) ? SamplesPerTick : SamplesPerTick - 1;
                if (inTick ? Sampled.Count >= limit || !Sampled.Add(__instance)
                           : OutsideSamples.Count >= limit || !OutsideSamples.Add(__instance))
                    return;
                string site = DescribeStack();
                DesyncWatch.RecordEvent(inTick ? "sample" : "outsideSample", name, site);
                if (inTick)
                    return;
                var lp = LoadingProcess.Instance;
                if (lp == null || !(lp.IsLoadingInProcess || lp.IsLoadingScreenActive))
                    ReportLeak(name, site);
            }
            catch (Exception)
            {
                // never throw into the engine's RNG path
            }
        }

        private static void ReportLeak(string stream, string site)
        {
            string key = stream + "\n" + site;
            if (Reported.Count >= MaxDistinctSites)
            {
                if (!s_siteTableCapLogged)
                {
                    s_siteTableCapLogged = true;
                    MultiplayerStabilityMain.LogNoThrow("[LeakDetector] Call-site log capped; local history remains active.");
                }
                return;
            }
            if (Reported.Add(key))
                MultiplayerStabilityMain.LogNoThrow("[LeakDetector] Sampled RNG outside simulation "
                    + "(diagnostic only, not a connection error): stream='" + stream + "' site=" + site);
        }

        internal static void ResetSession()
        {
            Sampled.Clear();
            OutsideSamples.Clear();
            s_sampleTick = int.MinValue;
            Reported.Clear();
            s_siteTableCapLogged = false;
        }

        // Walk managed frames once and build a stable call-site key. Skip by name rather than frame count so
        // Harmony glue frames between the prefix and Rand.Get do not shift the reported caller.
        private static string DescribeStack()
        {
            try
            {
                var st = new StackTrace(0, false);
                var sb = new System.Text.StringBuilder();
                int shown = 0;
                for (int i = 0; i < st.FrameCount && i < 20; i++)
                {
                    var m = st.GetFrame(i)?.GetMethod();
                    if (m == null)
                        continue;
                    var t = m.DeclaringType;
                    var tn = t != null ? t.Name : "?";
                    // Skip our own plumbing and RNG wrappers in the display key.
                    if (tn == "LeakDetector" || tn == "Rand" || tn == "StatefulRandom" || tn == "Uuid" || tn == "PFUuid")
                        continue;
                    if (shown < 6)
                    {
                        if (shown > 0)
                            sb.Append(" <- ");
                        sb.Append(tn).Append('.').Append(m.Name);
                        shown++;
                    }
                }
                return sb.Length > 0 ? sb.ToString() : "(unresolved)";
            }
            catch (Exception)
            {
                return "(stack unavailable)";
            }
        }
    }

    [HarmonyPatch(typeof(ModsNetManager), nameof(ModsNetManager.OnJoinedLobby))]
    internal static class ModsNetManager_OnJoinedLobby_LeakDetectorReset_Patch
    {
        private static void Prefix() => LeakDetector.ResetSession();
    }

    [HarmonyPatch(typeof(ModsNetManager), nameof(ModsNetManager.OnLeave))]
    internal static class ModsNetManager_OnLeave_LeakDetectorReset_Patch
    {
        private static void Postfix() => LeakDetector.ResetSession();
    }
}
