// Multiplayer Stability: residual co-op fixes and diagnostics for Rogue Trader 1.7.
// EngineBuildGuard checks the reviewed engine module before installing any hooks.
// Simulation fixes and the sequenced loading protocol require an exact-build peer decision.
// Save transport, preview isolation, idle animation RNG and other retired fixes are now native.
// Diagnostics do not suppress the game's desync dialog or start an automatic resync.
// Patch classes install independently; any startup error invalidates the build for testing.
// See DESIGN_NOTES.md for remaining policies, retired components, and validation limits.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Kingmaker.Modding;                          // OwlcatModification, OwlcatModificationEnterPoint

namespace MultiplayerStability
{
    public static class MultiplayerStabilityMain
    {
        // Must match Manifest.UniqueName in MultiplayerStability.asset. MultiplayerCompatibility uses
        // this ID in the Photon mod-list property ("m") when evaluating exact-build parity.
        internal const string UniqueName = "MultiplayerStability";

        public static OwlcatModification Modification { get; private set; }

        // Only gameplay, compatibility and barrier hooks participate in the peer decision.
        // Startup failures in logging, progress UI or the experience display are reported separately.
        // A later Harmony rebuild can re-run a transpiler before the save starts.
        // Recheck its latest result at negotiation, never change a live session mid-tick.
        private static bool s_startupReady;
        internal static bool HooksReady => s_startupReady && FogSites.Count == 7 && s_timeScaleMatched;
        internal static bool OnGameThread => System.Threading.Thread.CurrentThread.ManagedThreadId == s_gameThread;
        private static int s_gameThread;

        private static Type[] RequiredHooks() => new[]
        {
            typeof(MessageNetManager_OnMessage_Compatibility_Patch),
            typeof(ModsNetManager_OnJoinedLobby_Compatibility_Patch),
            typeof(ModsNetManager_OnPlayerUpdate_Compatibility_Patch),
            typeof(ModsNetManager_OnPlayerLeftRoom_Compatibility_Patch),
            typeof(ModsNetManager_OnLeave_Compatibility_Patch),
            typeof(PhotonManager_LoadSave_Compatibility_Patch),
            typeof(SaveNetManager_DownloadSave_Compatibility_Patch),
            typeof(LockNetManager_Lock_Sequenced_Patch),
            typeof(LockNetManager_OnLockReceived_Sequenced_Patch),
            typeof(LockNetManager_OnLeave_ResetSeq_Patch),
            typeof(LoadingScreenRngFix),
            typeof(SleepingUnitsController_Tick_DeterministicSleep_Patch),
            typeof(EntityFader_Visible_NoSimWake_Patch),
            typeof(FogGateFix),
            typeof(TurnController_SetTime_DeterministicAiSpeed_Patch),
            typeof(AbilityCustomDirectMovement_HandleNecessaryTargets_Deterministic_Patch),
            typeof(ChargePathDiag.Partial_Patch),
            typeof(PauseController_RequestPauseUi_LoadGuard_Patch),
            typeof(PauseController_IsPausedByPlayers_EpochRoster_Patch),
            typeof(DialogAnswerCommandFix.DialogAnswerGameCommand_StableAcceptance_Patch),
            typeof(PsychicBodygloveFix),
            typeof(KelermorphWeaponFix.WeaponEvent),
            typeof(KelermorphWeaponFix.WeaponGroups),
            typeof(KelermorphWeaponFix.BeforeDecision)
        };

        // A Harmony class can return successfully after a transpiler has returned unmodified IL.
        // Count distinct successful targets, not invocations (other processors can run us again).
        private static readonly HashSet<MethodBase> FogSites = new HashSet<MethodBase>();
        private static bool s_timeScaleMatched;

        internal static void RecordFogSite(MethodBase target, bool matched)
        {
            if (matched) FogSites.Add(target);
            else FogSites.Remove(target);
        }

        internal static void RecordTimeScale(bool matched) => s_timeScaleMatched = matched;

        [OwlcatModificationEnterPoint]
        public static void Initialize(OwlcatModification modification)
        {
            s_gameThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            s_startupReady = false;
            FogSites.Clear();
            s_timeScaleMatched = false;
            Modification = modification;
            if (!Installation.Validate(modification))
                return;
            LogNoThrow("[Init] Multiplayer Stability " + Installation.Version + "; engine "
                + EngineBuildGuard.SupportedVersion + "; save transport is native.");
            LogNoThrow("[Init] Enter point reached; bootstrapping Harmony.");
            var harmony = new Harmony(modification.Manifest.UniqueName);
            // Isolate installation errors so diagnostics can identify each failed class.
            var installed = new HashSet<Type>();
            int failed = 0, kelermorphHooks = 0;
            Type[] patchTypes;
            try
            {
                patchTypes = Assembly.GetExecutingAssembly().GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                patchTypes = e.Types.Where(t => t != null).ToArray();
                foreach (var loaderException in e.LoaderExceptions ?? Array.Empty<Exception>())
                    LogNoThrow("[Init][ERR] type load: " + loaderException.Message);
            }

            foreach (var type in patchTypes)
            {
                try
                {
                    var processor = harmony.CreateClassProcessor(type);
                    var methods = processor.Patch();
                    if (methods != null && methods.Count > 0 && methods.All(method => method != null))
                    {
                        installed.Add(type);
                        if (type.DeclaringType == typeof(KelermorphWeaponFix))
                            kelermorphHooks++;
                    }
                }
                catch (System.Exception e)
                {
                    failed++;
                    LogNoThrow("[Init][ERR] patch class " + type.Name + " failed; check for partial installation: " + e.Message);
                }
            }
            KelermorphWeaponFix.Installed = kelermorphHooks == 3;
            if (!KelermorphWeaponFix.Installed)
                LogNoThrow("[KelermorphFix][ERR] Incomplete hook set; leaving vanilla weapon handling active.");
            try
            {
                var missing = RequiredHooks().Where(t => !installed.Contains(t)).Select(t => t.Name).ToList();
                if (FogSites.Count != 7) missing.Add("FogGate " + FogSites.Count + "/7");
                if (!s_timeScaleMatched) missing.Add("TimeScaleFix pattern");
                s_startupReady = missing.Count == 0;
                LogNoThrow(HooksReady
                    ? "[Init] Required hooks ready (7 fog sites, 1 AI speed site)."
                    : "[Init][ERR] Not advertising readiness. Missing: " + string.Join(", ", missing));
            }
            catch (Exception e)
            {
                LogNoThrow("[Init][ERR] Cannot verify required hooks: " + e.Message);
            }
            SafeWire("DesyncWatch", () => DesyncWatch.Wire());
            SafeWire("LeakDetector", () => LeakDetector.Wire(harmony));        // proactive out-of-tick hashed-draw detector (patch early, before gameplay JIT)
            LogNoThrow("[Init] Patches applied (" + installed.Count + " classes"
                + (failed > 0 ? ", " + failed + " FAILED" : "") + ").");
        }

        private static void SafeWire(string name, System.Action wire)
        {
            try
            {
                wire();
            }
            catch (System.Exception e)
            {
                LogNoThrow(
                    "[Init][ERR] " + name
                    + ".Wire failed; diagnostic coverage may be incomplete: " + e.Message);
            }
        }

        public static void Log(string msg)
        {
            Modification?.Logger.Log("[MPStability] " + msg);
        }

        public static void LogNoThrow(string msg)
        {
            try
            {
                Log(msg);
            }
            catch
            {
                // Logging must never alter a patched gameplay or recovery path.
            }
        }
    }
}
