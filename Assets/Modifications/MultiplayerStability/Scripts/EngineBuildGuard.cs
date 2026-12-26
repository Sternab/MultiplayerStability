// This port includes exact IL patterns and a replicated sleep predicate.
// Decline every patch before discovery when the engine module has not been reviewed.
using System;
using Kingmaker;

namespace MultiplayerStability
{
    internal static class EngineBuildGuard
    {
        internal const string SupportedVersion = "1.7.2.2549";
        internal const string SupportedModuleId = "fbec8826-6309-47cd-b032-e97bcf69ae4a";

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
