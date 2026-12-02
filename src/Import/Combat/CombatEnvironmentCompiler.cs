using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Runs;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver.Import;

public static partial class RulesCompiler
{
    private static void CompileEnvironment(RulesDraft builder, CombatState state)
    {
        builder.TotalFloor = state.RunState.TotalFloor;
        builder.Mode = state.RunState.GameMode switch
        {
            GameMode.Daily => CombatMode.Daily,
            GameMode.Standard => CombatMode.Standard,
            _ => throw new UnsupportedException($"未知游戏模式 {state.RunState.GameMode}。"),
        };
        // Murderous.AfterRoomEntered is already reflected in the imported creatures.
        // AfterCreatureAddedToCombat also grants Strength to every subsequent enemy.
        if (builder.Mode == CombatMode.Daily && state.Modifiers.Any(modifier => modifier is Murderous))
        {
            if (!Registry.TryPower("STRENGTH_POWER", out ushort strength))
                throw new UnsupportedImportException(ImportReason.UnsupportedPower, "STRENGTH_POWER");
            builder.Environment = new(DominionKind.None, strength, 3);
        }
    }
}
