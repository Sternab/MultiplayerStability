// Rogue Trader 1.7 repairs the captured Surface HUD, inventory, and vendor paths.
// Its experience refresh checks null but not disposal. Keep only that additional
// lifecycle guard. This is UI-only, ungated, and does not swallow exceptions.
using HarmonyLib;
using Kingmaker.Code.UI.MVVM.VM.ServiceWindows.CharacterInfo.Sections.LevelClassScores.Experience;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(CharInfoExperienceVM), "UpdateData")]
    internal static class CharInfoExperienceVM_UpdateData_LiveUnit_Patch
    {
        private static bool Prefix(CharInfoExperienceVM __instance)
        {
            var unit = __instance.Unit.Value;
            return unit != null && !unit.IsDisposed;
        }
    }
}
