# Exercise both actual startup paths with no game runtime. The notice stands
# in for Unity's canvas callback; visual checks still require a game launch.
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot '..\Assets\Modifications\MultiplayerStability\Scripts\Installation.cs'
$source = Get-Content -Raw -LiteralPath $file
$marker = 'public sealed class InstallNotice'
if (!$source.Contains($marker)) { throw 'Installation notice source layout changed.' }
$source = $source.Substring(0, $source.IndexOf($marker)) + @'
    public static class InstallNotice
    {
        public static string Last;
        public static void Schedule(string reason) => Last = reason;
    }
    public static class EngineBuildGuard
    {
        public const string SupportedVersion = "test";
        public static bool Supported = true;
        public static bool IsSupported() => Supported;
    }
    public static class TestInstall
    {
        public static void Run()
        {
            var mod = new OwlcatModification();
            mod.Manifest.Version = "1.2.1";
#if INSTALL_WATCH
            mod.LoadedAssemblies = Array.Empty<Assembly>();
            Installation.CheckLegacyInstall(mod);
            if (InstallNotice.Last == null) throw new Exception("Missing DLL not detected");
            InstallNotice.Last = null;
            var name = new AssemblyName("MultiplayerStability");
            name.Version = new Version(0, 0, 0, 0);
            mod.LoadedAssemblies = new Assembly[] { System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
                name, System.Reflection.Emit.AssemblyBuilderAccess.Run) };
            Installation.CheckLegacyInstall(mod);
            if (InstallNotice.Last == null) throw new Exception("Legacy DLL not detected");
            InstallNotice.Last = null;
            name.Version = new Version(1, 2, 1, 0);
            mod.LoadedAssemblies = new Assembly[] { System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
                name, System.Reflection.Emit.AssemblyBuilderAccess.Run) };
            Installation.CheckLegacyInstall(mod);
            if (InstallNotice.Last != null) throw new Exception("False positive");
#else
            if (!Installation.Validate(mod) || InstallNotice.Last != null) throw new Exception("Valid install rejected");
            mod.Manifest.Version = "1.2.0";
            if (Installation.Validate(mod) || InstallNotice.Last == null) throw new Exception("Stale manifest");
            mod.Manifest.Version = "1.2.1";
            InstallNotice.Last = null;
            EngineBuildGuard.Supported = false;
            if (Installation.Validate(mod) || InstallNotice.Last == null) throw new Exception("Wrong engine");
#endif
        }
    }
}
namespace UnityEngine { }
namespace Kingmaker.Modding
{
    public class OwlcatModificationEnterPointAttribute : Attribute { }
    public class OwlcatModification
    {
        public class TestManifest { public string Version; }
        public TestManifest Manifest = new TestManifest();
        public Assembly[] LoadedAssemblies;
        public OwlcatModification Logger => this;
        public void Log(string reason) { }
    }
}
'@
Add-Type -TypeDefinition $source
[MultiplayerStability.TestInstall]::Run()
# Compile a second time under distinct test namespaces, just as the build does.
$watch = $source.Replace('Kingmaker.Modding', 'TestWatch.Modding')
Add-Type -TypeDefinition $watch -CompilerOptions '/define:INSTALL_WATCH'
[MultiplayerStability.Watch.TestInstall]::Run()
Write-Host 'PASS: correct install, stale manifest, wrong game, missing DLL, legacy DLL and current DLL.'
