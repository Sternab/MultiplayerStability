// A paired Prison transition recorded six loading-screen draws on one peer and
// three on the other. Hints and portraits depend on local UI history. Keep their
// choices out of the serialized RNG state without changing the hash or the save.
using HarmonyLib;
using Kingmaker.Code.UI.MVVM.VM.LoadingScreen;
using Kingmaker.Utility.Random;
using Kingmaker.Utility.StatefulRandom;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(LoadingScreenVM), nameof(LoadingScreenVM.Random), MethodType.Getter)]
    internal static class LoadingScreenRngFix
    {
        private static bool s_logged;

        internal static void Postfix(ref StatefulRandom __result)
        {
            // Preserve the game's special ResetUI and ExceptionReporter results
            // and any different stream already selected by another patch.
            if (!MultiplayerCompatibility.SimulationFixesEnabled
                || !ReferenceEquals(__result, PFStatefulRandom.LoadingScreen))
                return;

            __result = PFStatefulRandom.UI;
            if (s_logged) return;
            MultiplayerStabilityMain.LogNoThrow("[LoadingScreenRng] Using local UI randomness for loading screens.");
            s_logged = true;
        }
    }
}
