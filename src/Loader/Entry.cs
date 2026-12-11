using System.Reflection;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace Sts2Solver.Loader;

[ModInitializer(nameof(Initialize))]
public static class Entry
{
    public static void Initialize()
    {
        string version = ReleaseInfoManager.Instance.ReleaseInfo!.Version;
        string target = RuntimeTarget.ForGameVersion(version);
        Assembly runtime = target == "game-public"
            ? typeof(Entry).Assembly
            : ModManager.Mods.Single(mod => mod.manifest?.id == "Sts2Solver")
                .assemblies.Single(assembly => assembly.GetName().Name == "Sts2Solver.Runtime");
        Log.Info($"[Sts2Solver] LOAD_RUNTIME game={version} target={target} version={runtime.GetName().Version}");
        Action initialize = runtime.GetType("Sts2Solver.ModEntry", throwOnError: true)!
            .GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static)!.CreateDelegate<Action>();
        initialize();
    }
}
