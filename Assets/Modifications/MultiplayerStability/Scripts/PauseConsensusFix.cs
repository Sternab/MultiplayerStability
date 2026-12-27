// The v0.9.2 pair at tick 130856 showed an unmatched pause after loading.
// The capture does not isolate the ready mask as its cause. Native RequestPauseUi
// checks loading screens. We also guard an in-progress load and use the sorted
// save roster for IsPausedByPlayers until a participant leaves or the epoch ends.
// This controls requests and voting, not whether SetIsPauseForce accepts the change.
using System;
using HarmonyLib;
using Kingmaker.Controllers;
using Kingmaker.EntitySystem.Persistence;
using Kingmaker.Networking;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(PauseController), nameof(PauseController.RequestPauseUi))]
    internal static class PauseController_RequestPauseUi_LoadGuard_Patch
    {
        private static bool s_loggedSuppression;

        private static bool Prefix()
        {
            if (!MultiplayerCompatibility.SimulationFixesEnabled)
                return true;

            bool loading;
            try
            {
                var process = LoadingProcess.Instance;
                loading = process != null
                    && (process.IsLoadingInProcess
                        || process.IsLoadingScreenActive
                        || process.IsManualLoadingScreenActive);
            }
            catch (Exception e)
            {
                MultiplayerStabilityMain.LogNoThrow(
                    "[PauseFix][ERR] loading state unavailable; pause request uses vanilla: "
                    + e.Message);
                return true;
            }

            if (!loading)
                return true;

            if (!s_loggedSuppression)
            {
                MultiplayerStabilityMain.LogNoThrow(
                    "[PauseFix] Ignored a local pause request while loading.");
                s_loggedSuppression = true;
            }
            return false;
        }
    }

    [HarmonyPatch(
        typeof(PauseController),
        nameof(PauseController.IsPausedByPlayers),
        MethodType.Getter)]
    internal static class PauseController_IsPausedByPlayers_EpochRoster_Patch
    {
        private static AccessTools.FieldRef<PauseController, NetPlayerGroup> s_pausedPlayers;
        private static bool s_loggedActive;
        private static int s_correctionLogs;

        private static bool Prepare()
        {
            try
            {
                s_pausedPlayers =
                    AccessTools.FieldRefAccess<PauseController, NetPlayerGroup>("m_PausedPlayer");
                return s_pausedPlayers != null;
            }
            catch (Exception e)
            {
                MultiplayerStabilityMain.LogNoThrow(
                    "[PauseFix][ERR] m_PausedPlayer not resolvable; roster fix declined: "
                    + e.Message);
                return false;
            }
        }

        private static void Postfix(PauseController __instance, ref bool __result)
        {
            if (!MultiplayerCompatibility.TryGetEpochParticipants(
                out NetPlayerGroup participants))
            {
                return;
            }

            bool vanilla = __result;
            bool stable;
            try
            {
                stable = s_pausedPlayers(__instance).Contains(participants);
            }
            catch (Exception e)
            {
                MultiplayerStabilityMain.LogNoThrow(
                    "[PauseFix][ERR] stable pause evaluation failed; vanilla result remains: "
                    + e.Message);
                return;
            }

            __result = stable;
            if (!s_loggedActive)
            {
                try
                {
                    MultiplayerStabilityMain.Log(
                        "[PauseFix] Exact transfer-roster pause consensus active.");
                    s_loggedActive = true;
                }
                catch (Exception)
                {
                }
            }
            if (vanilla != stable && s_correctionLogs < 20)
            {
                s_correctionLogs++;
                MultiplayerStabilityMain.LogNoThrow(
                    "[PauseFix] Corrected local ready-mask verdict from " + vanilla
                    + " to " + stable + " (epoch=" + participants
                    + ", local-ready=" + NetworkingManager.PlayersReadyMask + ")."
                    + (s_correctionLogs == 20 ? " Further corrections are omitted." : ""));
            }
        }
    }
}
