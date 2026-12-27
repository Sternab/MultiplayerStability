// Prevent local fog visibility from selecting the 16x AI time scale in multiplayer.
// GameTime is hashed, so different time scales can fork simulation state. Exact-parity
// multiplayer uses the ordinary AI speed; solo uses the original fog decision.
// Rogue Trader 1.7 fixes pause-bind slow motion natively; that patch is retired.
// The former renderer-frustum workaround was withdrawn in 0.8.15.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Kingmaker.Controllers.TurnBased;
using Kingmaker.EntitySystem.Entities.Base;
using Kingmaker.Networking;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(TurnController), "SetTime")]
    internal static class TurnController_SetTime_DeterministicAiSpeed_Patch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MultiplayerStabilityMain.RecordTimeScale(false);
            var code = new List<CodeInstruction>(instructions);
            var replacement = AccessTools.Method(typeof(TurnController_SetTime_DeterministicAiSpeed_Patch),
                nameof(HiddenForAiTurnSpeed));
            var fogGetter = AccessTools.PropertyGetter(
                typeof(Entity), nameof(Entity.IsInFogOfWar));
            var matches = new List<CodeInstruction>();
            foreach (var ci in code)
            {
                if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call)
                    && ci.operand is MethodInfo mi && mi == fogGetter)
                    matches.Add(ci);
            }
            if (matches.Count != 1 || fogGetter == null || replacement == null)
            {
                MultiplayerStabilityMain.LogNoThrow(
                    "[TimeScaleFix][ERR] TurnController.SetTime expected one fog getter, found "
                    + matches.Count + "; method left unchanged.");
                return code;
            }
            matches[0].opcode = OpCodes.Call;
            matches[0].operand = replacement;
            MultiplayerStabilityMain.RecordTimeScale(true);
            MultiplayerStabilityMain.LogNoThrow(
                "[TimeScaleFix] TurnController.SetTime replaced exactly one fog getter.");
            return code;
        }

        // Exact-parity MP uses the ordinary AI speed, without the fog-dependent 16x branch.
        // The old 1.6 renderer-frustum workaround is not used. Solo retains the original fog read.
        public static bool HiddenForAiTurnSpeed(Entity entity)
        {
            return !MultiplayerCompatibility.SimulationFixesEnabled && entity.IsInFogOfWar;
        }
    }
}
