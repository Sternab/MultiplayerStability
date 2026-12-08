// This port includes exact IL patterns and a replicated sleep predicate.
// Decline every patch before discovery when the engine module has not been reviewed.
using System;
using Kingmaker;

namespace MultiplayerStability
{
    internal static class EngineBuildGuard
    {
        internal const string SupportedVersion = "1.7.0.2260";
        internal const string SupportedModuleId = "3f099293-9d65-4571-8c8b-a99e5da16482";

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
