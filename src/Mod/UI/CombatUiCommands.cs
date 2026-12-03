using Sts2Solver.Ai.Combat.Policy;
using Sts2Solver.Import;

namespace Sts2Solver;

/// <summary>
/// The UI's only command surface. The panel never calls <see cref="SearchSession"/> or the game
/// action executor directly; every command is validated and executed on the main thread by
/// <see cref="CombatSessionController"/>.
/// </summary>
internal interface ICombatUiCommands
{
    Task<DiagnosticLogExport> ExportLogsAsync();

    bool SetAutoSearch(bool enabled);

    bool SetAutoExecute(bool enabled);

    bool StartSearch();

    bool ContinueSearch();

    bool StopSearch();

    bool ExecuteCurrentTurn();

    bool ExecuteCombat();

    bool StopExecution();

    bool SetPotionDirective(int slot, string potionId, SolverPotionMode mode);

    bool SetPotionThresholdPreset(SearchPotionThresholdPreset preset);

    bool SetPotionThreshold(string potionId, int value);

    bool SetGrowthBudget(GrowthSource source, int value);

    bool SetIgnoreGrowthRewards(bool ignore);

    bool SetRelicCounterEnabled(string relicId, bool enabled);

    bool SetRelicCounterAllowance(string relicId, int value);

    bool SetBrightestFlameLimit(int? limit);

    bool SetActTransitionBossHpStrategy(SearchBossHpStrategy strategy);

    bool SetFinalBossHpStrategy(SearchBossHpStrategy strategy);

    bool SetTheftPolicy(SearchTheftPolicy policy);
}

internal static class CombatUiCommands
{
    internal static ICombatUiCommands Instance { get; } = new Commands();

    private sealed class Commands : ICombatUiCommands
    {
        public Task<DiagnosticLogExport> ExportLogsAsync() => CombatLogRecorder.ExportAsync();

        public bool SetAutoSearch(bool enabled) => CombatSessionController.SetAutoSearch(enabled);

        public bool SetAutoExecute(bool enabled) => CombatSessionController.SetAutoExecute(enabled);

        public bool StartSearch() => CombatSessionController.StartSearch();

        public bool ContinueSearch() => CombatSessionController.ContinueSearch();

        public bool StopSearch() => CombatSessionController.StopSearch();

        public bool ExecuteCurrentTurn() => CombatSessionController.ExecuteCurrentTurn();

        public bool ExecuteCombat() => CombatSessionController.ExecuteCombat();

        public bool StopExecution() => CombatSessionController.StopExecution();

        public bool SetPotionDirective(int slot, string potionId, SolverPotionMode mode)
            => CombatSessionController.SetPotionDirective(slot, potionId, mode);

        public bool SetPotionThresholdPreset(SearchPotionThresholdPreset preset)
            => CombatSessionController.SetPotionThresholdPreset(preset);

        public bool SetPotionThreshold(string potionId, int value)
            => CombatSessionController.SetPotionThreshold(potionId, value);

        public bool SetGrowthBudget(GrowthSource source, int value)
            => CombatSessionController.SetGrowthBudget(source, value);

        public bool SetIgnoreGrowthRewards(bool ignore)
            => CombatSessionController.SetIgnoreGrowthRewards(ignore);

        public bool SetRelicCounterEnabled(string relicId, bool enabled)
            => CombatSessionController.SetRelicCounterEnabled(relicId, enabled);

        public bool SetRelicCounterAllowance(string relicId, int value)
            => CombatSessionController.SetRelicCounterAllowance(relicId, value);

        public bool SetBrightestFlameLimit(int? limit)
            => CombatSessionController.SetBrightestFlameLimit(limit);

        public bool SetActTransitionBossHpStrategy(SearchBossHpStrategy strategy)
            => CombatSessionController.SetActTransitionBossHpStrategy(strategy);

        public bool SetFinalBossHpStrategy(SearchBossHpStrategy strategy)
            => CombatSessionController.SetFinalBossHpStrategy(strategy);

        public bool SetTheftPolicy(SearchTheftPolicy policy)
            => CombatSessionController.SetTheftPolicy(policy);
    }
}
