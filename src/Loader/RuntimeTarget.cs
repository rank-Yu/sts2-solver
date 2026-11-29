namespace Sts2Solver.Loader;

internal static class RuntimeTarget
{
    // 游戏版本与发布目录的对应关系；当前仅发布正式版 Runtime。
    internal static string ForGameVersion(string version) => version.TrimStart('v') switch
    {
        "0.111.1" => "game-public",
        _ => throw new NotSupportedException($"Sts2Solver does not support game {version}."),
    };
}
