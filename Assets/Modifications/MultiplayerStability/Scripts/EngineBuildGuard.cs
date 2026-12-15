// This port includes exact IL patterns and a replicated sleep predicate.
// Decline every patch before discovery when the engine module has not been reviewed.
using System;
using Kingmaker;

namespace MultiplayerStability
{
    internal static class EngineBuildGuard
    {
        internal const string SupportedVersion = "1.7.1.5";
        internal const string SupportedModuleId = "9ce55b61-732e-46c7-8805-589cb3073080";

        internal static bool IsSupported()
        {
            Guid actual = typeof(Game).Module.ModuleVersionId;
            if (actual == new Guid(SupportedModuleId))
                return true;

            MultiplayerStabilityMain.LogNoThrow(
                "[Init][ERR] Unsupported engine module " + actual
                + "; this build targets " + SupportedVersion
                + ". No Multiplayer Stability patches were installed.");
            return false;
        }
    }
}
