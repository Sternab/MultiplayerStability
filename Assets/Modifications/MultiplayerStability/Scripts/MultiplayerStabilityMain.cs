// Multiplayer Stability 1.2: residual co-op fixes and diagnostics for Rogue Trader 1.7.
// EngineBuildGuard checks the reviewed engine module before installing any hooks.
// Simulation fixes and the sequenced loading protocol require an exact-build peer decision.
// Save transport, preview isolation, visual RNG, and other retired fixes are now native.
// Diagnostics do not suppress the game's desync dialog or start an automatic resync.
// Patch classes install independently; any startup error invalidates the build for testing.
// See DESIGN_NOTES.md for remaining policies, retired components, and validation limits.
using System;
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

        [OwlcatModificationEnterPoint]
        public static void Initialize(OwlcatModification modification)
        {
            Modification = modification;
            if (!Installation.Validate(modification))
                return;
            LogNoThrow("[Init] Multiplayer Stability " + Installation.Version + "; engine "
                + EngineBuildGuard.SupportedVersion + "; save transport is native.");
            LogNoThrow("[Init] Enter point reached; bootstrapping Harmony.");
            var harmony = new Harmony(modification.Manifest.UniqueName);
            // Isolate installation errors so diagnostics can identify each failed class.
            int patched = 0, failed = 0, kelermorphHooks = 0;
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
                    if (processor.Patch() != null)
                    {
                        patched++;
                        if (type.DeclaringType == typeof(KelermorphWeaponFix))
                            kelermorphHooks++;
                    }
                }
                catch (System.Exception e)
                {
                    failed++;
                    // "component inert" here means THIS PATCH CLASS is inert; a component built from
                    // several patch classes can be left partially active (see DESIGN_NOTES.md).
                    LogNoThrow("[Init][ERR] patch class " + type.Name + " failed (class inert, others unaffected): " + e.Message);
                }
            }
            KelermorphWeaponFix.Installed = kelermorphHooks == 3;
            if (!KelermorphWeaponFix.Installed)
                LogNoThrow("[KelermorphFix][ERR] Incomplete hook set; leaving vanilla weapon handling active.");
            SafeWire("DesyncWatch", () => DesyncWatch.Wire());
            SafeWire("LeakDetector", () => LeakDetector.Wire(harmony));        // proactive out-of-tick hashed-draw detector (patch early, before gameplay JIT)
            LogNoThrow("[Init] Patches applied (" + patched + " classes"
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
                    + ".Wire failed (component inert, others unaffected): " + e.Message);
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
