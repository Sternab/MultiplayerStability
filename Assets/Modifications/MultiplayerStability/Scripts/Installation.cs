using System;
using System.Reflection;
using Kingmaker.Modding;
using UnityEngine;

[assembly: AssemblyVersion("1.3.1.0")]
[assembly: AssemblyFileVersion("1.3.1.0")]

#if INSTALL_WATCH
namespace MultiplayerStability.Watch
#else
namespace MultiplayerStability
#endif
{
    // Compiled into the main DLL and a separate, dependency-free (no Harmony or mod)
    // entry point. A pre-1.2 DLL cannot run the main install check itself.
    internal static class Installation
    {
        internal static readonly string Version = typeof(Installation).Assembly.GetName().Version.ToString(3);

#if INSTALL_WATCH
        [OwlcatModificationEnterPoint]
        public static void CheckLegacyInstall(OwlcatModification mod)
        {
            // Owlcat loads all assemblies before invoking any entry point.
            var dll = Array.Find(mod.LoadedAssemblies, a => a.GetName().Name == "MultiplayerStability");
            if (dll == null)
                Warn(mod, "MultiplayerStability.dll is missing.");
            else if (dll.GetName().Version.Major == 0)
                Warn(mod, "The mod folder contains an old, unversioned DLL. Manifest: "
                    + mod.Manifest.Version + ".");
        }
#else
        internal static bool Validate(OwlcatModification mod)
        {
            var manifest = mod.Manifest?.Version;
            if (!string.Equals(manifest, Version, StringComparison.Ordinal))
            {
                Warn(mod, "Manifest " + (manifest ?? "missing") + " does not match DLL " + Version
                    + ". No Multiplayer Stability patches were installed.");
                return false;
            }
            if (!EngineBuildGuard.IsSupported())
            {
                Warn(mod, "DLL " + Version + " requires Rogue Trader " + EngineBuildGuard.SupportedVersion
                    + ". No Multiplayer Stability patches were installed.");
                return false;
            }
            return true;
        }
#endif

        internal static void Warn(OwlcatModification mod, string reason)
        {
            try { mod.Logger.Log("[MPStability] [Init][ERR] " + reason + " Clean reinstall required."); }
            catch (Exception) { }
            try { InstallNotice.Schedule(reason); }
            catch (Exception) { } // Never proceed with a rejected install if UI is unavailable.
        }
    }

    public sealed class InstallNotice : MonoBehaviour
    {
        private static string s_reason;

        internal static void Schedule(string reason)
        {
            if (s_reason != null)
                return;
            s_reason = reason;
            // The mod entry point can run before a scene or UI exists. Wait for a
            // canvas on the Unity thread. No patched game or localized UI API needed.
            Canvas.willRenderCanvases += Create;
        }

        private static void Create()
        {
            Canvas.willRenderCanvases -= Create;
            var host = new GameObject("Multiplayer Stability installation notice");
            DontDestroyOnLoad(host);
            host.AddComponent<InstallNotice>();
        }

        private void OnGUI()
        {
            if (Screen.width < 1 || Screen.height < 1)
                return;
            var oldMatrix = GUI.matrix;
            int depth = GUI.depth;
            try
            {
                float scale = Mathf.Min(Screen.width / 620f, Screen.height / 320f,
                    Mathf.Max(1f, Screen.height / 900f));
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                GUI.depth = -10000;
                var rect = new Rect((Screen.width / scale - 580) / 2, (Screen.height / scale - 280) / 2, 580, 280);
                GUI.ModalWindow(GetInstanceID(), rect, ShowNotice, "Multiplayer Stability: installation problem");
            }
            finally
            {
                GUI.depth = depth;
                GUI.matrix = oldMatrix;
            }
        }

        private void ShowNotice(int id)
        {
            var style = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 16 };
            GUI.Label(new Rect(22, 33, 536, 83), s_reason, style);
            GUI.Label(new Rect(22, 116, 536, 104),
                "Exit the game before joining co-op. Remove only the MultiplayerStability folder from Modifications, "
                + "then install a fresh copy for your game version. All players need the same release.", style);
            if (GUI.Button(new Rect(210, 228, 160, 34), "Dismiss"))
                Destroy(gameObject);
        }
    }
}
