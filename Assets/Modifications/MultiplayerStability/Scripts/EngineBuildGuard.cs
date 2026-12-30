// This port includes exact IL patterns and a replicated sleep predicate.
// Decline every patch before discovery when the engine module has not been reviewed.
using System;
using Kingmaker;

namespace MultiplayerStability
{
    internal static class EngineBuildGuard
    {
        internal const string SupportedVersion = "1.7.2.2639";
        internal const string SupportedModuleId = "a50d09c8-baa5-4ad2-b8cd-03a8bf88362f";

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
