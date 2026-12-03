using System.Text.Json;
using System.Text.Json.Serialization;
using Sts2Solver.Ai.Combat.Policy;
using Sts2Solver.Import;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver;

/// <summary>The per-potion modes wired into the search request.</summary>
internal enum SolverPotionMode
{
    Smart,
    Disabled,
}

internal enum SolverUiTheme
{
    Dark,
    Light,
}

/// <summary>How deployment overrides the game's battle speed; <see cref="FollowGame"/> keeps it.</summary>
internal enum SolverDeploymentSpeed
{
    FollowGame,
    Normal,
    Fast,
}

/// <summary>
/// The complete persisted player configuration. Values are immutable; the store replaces one whole
/// record at a time. Search settings are captured into the request on the main thread at search start.
/// </summary>
internal sealed record SolverSettingsData
{
    internal const int CurrentSchemaVersion = 10;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public SolverSearchSettings Search { get; init; } = new();

    public SolverAutomationSettings Automation { get; init; } = new();

    public SolverUiSettings Ui { get; init; } = new();

    internal void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException($"不支持的设置版本：{SchemaVersion}");
        if (Search is null)
            throw new InvalidDataException("设置缺少 search 分区。");
        if (Automation is null)
            throw new InvalidDataException("设置缺少 automation 分区。");
        if (Ui is null)
            throw new InvalidDataException("设置缺少 ui 分区。");
        Search.Validate();
        ValidateAutomation();
        Ui.Validate();
    }

    private void ValidateAutomation()
    {
        if (Automation.AutoExecute && !Automation.AutoSearch)
            throw new InvalidDataException("自动执行需要开启自动搜索。");
        if (!Enum.IsDefined(Automation.DeploymentSpeed))
            throw new InvalidDataException($"未知自动出牌速度：{Automation.DeploymentSpeed}");
        if (!double.IsFinite(Automation.InterActionDelaySeconds)
            || Automation.InterActionDelaySeconds is < 0d or > 3d)
            throw new InvalidDataException(
                $"牌间额外停顿必须在 0..3 秒：{Automation.InterActionDelaySeconds}");
    }
}

/// <summary>Search-side configuration captured into the next search request.</summary>
internal sealed record SolverSearchSettings
{
    public SearchPerformanceTier Tier { get; init; } = SearchPerformanceTier.Medium;

    /// <summary>Explicit search ceiling; null means environment variable then the 20% default.</summary>
    public long? MemoryBudgetBytes { get; init; }

    /// <summary>Explicit thread count for one member; null means the logical-core default.</summary>
    public int? Threads { get; init; }

    public SolverPotionSettings Potions { get; init; } = new();

    public SolverGrowthBudgets GrowthBudgets { get; init; } = new();

    /// <summary>
    /// 考虑成长性卡牌收益 switched off: the ten growth cards' rewards are not valued. Relic counter
    /// goals do not depend on it.
    /// </summary>
    public bool IgnoreGrowthRewards { get; init; }

    /// <summary>
    /// Native ids of the counter relics the search tries to leave one short of triggering, in ordinal
    /// order. Empty by default: a relic that is not listed is not a search goal at all.
    /// </summary>
    public string[] RelicCounterRelics { get; init; } = [];

    /// <summary>
    /// Extra HP allowed for ending a fight with a listed relic's counter one short of triggering, by
    /// native relic id; a relic without an entry allows 0, which still prefers the goal among routes of
    /// equal HP. Kept for relics that are switched off, so switching one back on restores its value.
    /// </summary>
    public Dictionary<string, int> RelicCounterAllowances { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Combat-cumulative BrightestFlame max HP limit; null is unlimited.</summary>
    public int? BrightestFlameMaxHpLossLimit { get; init; }

    public SearchBossHpStrategy ActTransitionBossHpStrategy { get; init; }
        = SearchBossHpStrategy.ProgressionFirst;

    public SearchBossHpStrategy FinalBossHpStrategy { get; init; }
        = SearchBossHpStrategy.ProgressionFirst;

    internal void Validate()
    {
        if (!Enum.IsDefined(Tier))
            throw new InvalidDataException($"未知搜索档位：{Tier}");
        if (Potions is null)
            throw new InvalidDataException("设置缺少 search.potions 分区。");
        if (MemoryBudgetBytes is <= 0)
            throw new InvalidDataException($"搜索内存上限必须为正：{MemoryBudgetBytes}");
        if (Threads is < 1 or > 8)
            throw new InvalidDataException($"搜索线程数必须在 1..8：{Threads}");
        if (BrightestFlameMaxHpLossLimit is < 0 or > 1000)
            throw new InvalidDataException(
                $"至亮之焰最大生命消耗上限必须在 0..1000 或 null：{BrightestFlameMaxHpLossLimit}");
        Potions.Validate();
        if (GrowthBudgets is null)
            throw new InvalidDataException("设置缺少 search.growthBudgets。");
        GrowthBudgets.Validate();
        if (RelicCounterRelics is null)
            throw new InvalidDataException("设置缺少 search.relicCounterRelics。");
        for (int index = 0; index < RelicCounterRelics.Length; index++)
        {
            string relicId = RelicCounterRelics[index];
            if (relicId is null || !RelicCounterCatalog.RelicIds.Contains(relicId))
                throw new InvalidDataException($"未知计数遗物：{relicId}");
            if (index > 0 && string.CompareOrdinal(RelicCounterRelics[index - 1], relicId) >= 0)
                throw new InvalidDataException($"search.relicCounterRelics 必须按 id 升序且不重复：{relicId}");
        }
        if (RelicCounterAllowances is null)
            throw new InvalidDataException("设置缺少 search.relicCounterAllowances。");
        foreach ((string relicId, int hp) in RelicCounterAllowances)
        {
            if (!RelicCounterCatalog.RelicIds.Contains(relicId))
                throw new InvalidDataException($"未知计数遗物：{relicId}");
            if (hp is < 0 or > 1000)
                throw new InvalidDataException($"遗物 {relicId} 的额度必须在 0..1000：{hp}");
        }
        if (!Enum.IsDefined(ActTransitionBossHpStrategy))
            throw new InvalidDataException($"未知幕末 Boss 血量策略：{ActTransitionBossHpStrategy}");
        if (!Enum.IsDefined(FinalBossHpStrategy))
            throw new InvalidDataException($"未知最终 Boss 血量策略：{FinalBossHpStrategy}");
    }
}

/// <summary>
/// The built-in growth budgets plus any third-party entries read from the settings file. The
/// third-party half is preserved verbatim so disabling a mod does not erase its budgets, but it is
/// never sent to the solver: only the built-in fields are effective.
/// </summary>
internal sealed record SolverGrowthBudgets
{
    public int HandOfGreed { get; init; }

    public int TheHunt { get; init; }

    public int Feed { get; init; }

    public int Royalties { get; init; }

    public int Alchemize { get; init; }

    public int GeneticAlgorithm { get; init; }

    public int TheScythe { get; init; }

    public int Goopy { get; init; }

    public int ForbiddenGrimoire { get; init; }

    public int MadScience { get; init; }

    public int ShowOff { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement> ThirdParty { get; init; } = new(StringComparer.Ordinal);

    internal SearchGrowthBudget ToPolicy() => new(
        HandOfGreed, TheHunt, Feed, Royalties, Alchemize, GeneticAlgorithm,
        TheScythe, Goopy, ForbiddenGrimoire, MadScience, ShowOff);

    internal SolverGrowthBudgets With(GrowthSource source, int value) => source switch
    {
        GrowthSource.HandOfGreed => this with { HandOfGreed = value },
        GrowthSource.TheHunt => this with { TheHunt = value },
        GrowthSource.Feed => this with { Feed = value },
        GrowthSource.Royalties => this with { Royalties = value },
        GrowthSource.Alchemize => this with { Alchemize = value },
        GrowthSource.GeneticAlgorithm => this with { GeneticAlgorithm = value },
        GrowthSource.TheScythe => this with { TheScythe = value },
        GrowthSource.Goopy => this with { Goopy = value },
        GrowthSource.ForbiddenGrimoire => this with { ForbiddenGrimoire = value },
        GrowthSource.MadScience => this with { MadScience = value },
        GrowthSource.ShowOff => this with { ShowOff = value },
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    internal int Get(GrowthSource source) => source switch
    {
        GrowthSource.HandOfGreed => HandOfGreed,
        GrowthSource.TheHunt => TheHunt,
        GrowthSource.Feed => Feed,
        GrowthSource.Royalties => Royalties,
        GrowthSource.Alchemize => Alchemize,
        GrowthSource.GeneticAlgorithm => GeneticAlgorithm,
        GrowthSource.TheScythe => TheScythe,
        GrowthSource.Goopy => Goopy,
        GrowthSource.ForbiddenGrimoire => ForbiddenGrimoire,
        GrowthSource.MadScience => MadScience,
        GrowthSource.ShowOff => ShowOff,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    internal void Validate()
    {
        if (ThirdParty is null)
            throw new InvalidDataException("设置缺少 search.growthBudgets 的第三方来源表。");
        foreach (GrowthSource source in Enum.GetValues<GrowthSource>())
        {
            int value = Get(source);
            if (value is < 0 or > 1000)
                throw new InvalidDataException($"成长额度 {source} 必须在 0..1000：{value}");
        }
    }
}

internal sealed record SolverPotionSettings
{
    public PotionUseMode DefaultMode { get; init; } = PotionUseMode.Smart;

    public PotionSlotDirective[] Directives { get; init; } = [];

    /// <summary>The 用药门槛 preset every potion type without an entry in <see cref="Thresholds"/> follows.</summary>
    public SearchPotionThresholdPreset ThresholdPreset { get; init; } = SearchPotionThresholdPreset.Balanced;

    /// <summary>
    /// 用药门槛 set for single potion types, by native potion id. An entry never equals the preset's value,
    /// so the page lights the preset exactly when this is empty. Ids the running game version does not
    /// know are kept and ignored.
    /// </summary>
    public Dictionary<string, int> Thresholds { get; init; } = new(StringComparer.Ordinal);

    internal void Validate()
    {
        if (!Enum.IsDefined(DefaultMode))
            throw new InvalidDataException($"未知药水默认策略：{DefaultMode}");
        if (Directives is null)
            throw new InvalidDataException("设置缺少 search.potions.directives。");
        if (!Enum.IsDefined(ThresholdPreset))
            throw new InvalidDataException($"未知用药门槛档位：{ThresholdPreset}");
        if (Thresholds is null)
            throw new InvalidDataException("设置缺少 search.potions.thresholds。");
        foreach ((string potionId, int hp) in Thresholds)
        {
            if (string.IsNullOrEmpty(potionId))
                throw new InvalidDataException("用药门槛缺少药水 id。");
            if (hp is < PotionThresholds.Minimum or > PotionThresholds.Maximum)
                throw new InvalidDataException(
                    $"用药门槛 {potionId} 必须在 {PotionThresholds.Minimum}..{PotionThresholds.Maximum}：{hp}");
        }
        HashSet<(int Slot, string PotionId)> seen = [];
        foreach (PotionSlotDirective directive in Directives)
        {
            if (directive.Slot is < 0 or >= Limits.PotionSlots)
                throw new InvalidDataException(
                    $"药水槽位必须在 0..{Limits.PotionSlots - 1}：{directive.Slot}");
            if (string.IsNullOrEmpty(directive.PotionId))
                throw new InvalidDataException($"药水槽 {directive.Slot} 的策略缺少药水 id。");
            if (!Enum.IsDefined(directive.Directive))
                throw new InvalidDataException($"未知药水槽策略：{directive.Directive}");
            if (!seen.Add((directive.Slot, directive.PotionId)))
                throw new InvalidDataException(
                    $"重复的药水槽策略：slot={directive.Slot} potion={directive.PotionId}");
        }
    }

    /// <summary>Persisted directive for the exact potion identity; Smart when absent.</summary>
    internal PotionDirective ResolveDirective(int slot, string potionId)
    {
        foreach (PotionSlotDirective directive in Directives)
        {
            if (directive.Slot == slot
                && string.Equals(directive.PotionId, potionId, StringComparison.Ordinal))
            {
                return directive.Directive;
            }
        }
        return PotionDirective.Smart;
    }

    /// <summary>
    /// Replaces the directive for one slot. Smart removes the entry, matching the original
    /// <c>ApplyPotionDirective</c>; only non-Smart states are persisted.
    /// </summary>
    internal SolverPotionSettings ApplyDirective(int slot, string potionId, SolverPotionMode mode)
    {
        if (slot is < 0 or >= Limits.PotionSlots)
            throw new ArgumentOutOfRangeException(nameof(slot));
        if (string.IsNullOrEmpty(potionId))
            throw new ArgumentException("药水 id 不能为空。", nameof(potionId));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        List<PotionSlotDirective> directives = Directives
            .Where(item => item.Slot != slot)
            .ToList();
        if (mode != SolverPotionMode.Smart)
            directives.Add(new PotionSlotDirective(slot, potionId, PotionDirective.Disabled));
        return this with
        {
            Directives = directives
                .OrderBy(item => item.Slot)
                .ThenBy(item => item.PotionId, StringComparer.Ordinal)
                .ToArray(),
        };
    }

    /// <summary>Switches every potion type to a preset; single-type thresholds are dropped.</summary>
    internal SolverPotionSettings ApplyThresholdPreset(SearchPotionThresholdPreset preset)
    {
        if (!Enum.IsDefined(preset))
            throw new ArgumentOutOfRangeException(nameof(preset));
        return this with
        {
            ThresholdPreset = preset,
            Thresholds = new Dictionary<string, int>(StringComparer.Ordinal),
        };
    }

    /// <summary>Sets one potion type's threshold; the preset's own value removes the entry.</summary>
    internal SolverPotionSettings ApplyThreshold(string potionId, int hp)
    {
        if (string.IsNullOrEmpty(potionId))
            throw new ArgumentException("药水 id 不能为空。", nameof(potionId));
        if (hp is < PotionThresholds.Minimum or > PotionThresholds.Maximum)
            throw new ArgumentOutOfRangeException(nameof(hp));
        Dictionary<string, int> thresholds = new(Thresholds, StringComparer.Ordinal);
        if (hp == PotionThresholds.PresetValue(potionId, ThresholdPreset))
            thresholds.Remove(potionId);
        else
            thresholds[potionId] = hp;
        return this with { Thresholds = thresholds };
    }
}

/// <summary>Pure filter shared by combat-start reconciliation and its checks.</summary>
internal static class SolverPotionDirectives
{
    internal static PotionSlotDirective[] Reconcile(
        IReadOnlyList<PotionSlotDirective> persisted,
        IReadOnlyList<(int Slot, string PotionId)> current)
    {
        List<PotionSlotDirective> retained = [];
        foreach (PotionSlotDirective directive in persisted)
        {
            bool matches = false;
            foreach ((int slot, string potionId) in current)
            {
                if (slot == directive.Slot
                    && string.Equals(potionId, directive.PotionId, StringComparison.Ordinal))
                {
                    matches = true;
                    break;
                }
            }
            if (matches)
                retained.Add(directive);
        }
        return [.. retained];
    }
}

internal sealed record SolverAutomationSettings
{
    /// <summary>
    /// Search automatically at the start of each player turn; persisted across combats and restarts.
    /// Executing the whole combat is a per-combat command, never a persisted setting.
    /// </summary>
    public bool AutoSearch { get; init; } = true;

    public bool AutoExecute { get; init; }

    /// <summary>Battle speed override while the solver plays cards; follow the game by default.</summary>
    public SolverDeploymentSpeed DeploymentSpeed { get; init; } = SolverDeploymentSpeed.FollowGame;

    /// <summary>Extra pause between two played cards, 0..3 seconds.</summary>
    public double InterActionDelaySeconds { get; init; }
}

/// <summary>Panel geometry and appearance for the overlay; the panel itself is built separately.</summary>
internal sealed record SolverUiSettings
{
    public float? PanelX { get; init; }

    public float? PanelY { get; init; }

    public float? PanelWidth { get; init; }

    public float? PanelHeight { get; init; }

    public bool Collapsed { get; init; }

    public float Opacity { get; init; } = 0.65f;

    public SolverUiTheme Theme { get; init; } = SolverUiTheme.Dark;

    /// <summary>Show the significant-battle-damage hint until the player dismisses it.</summary>
    public bool ShowBattleDamagePerformanceHint { get; init; } = true;

    /// <summary>Draw the in-game guide (card, target and choice markers) for the next route step.</summary>
    public bool ShowGuide { get; init; }

    internal void Validate()
    {
        if ((PanelX is null) != (PanelY is null))
            throw new InvalidDataException("面板位置必须同时给出 x 和 y。");
        if ((PanelWidth is null) != (PanelHeight is null))
            throw new InvalidDataException("面板尺寸必须同时给出宽和高。");
        if (PanelX is { } x && (!float.IsFinite(x) || PanelY is not { } y || !float.IsFinite(y)))
            throw new InvalidDataException("面板位置必须是有限数。");
        if (PanelWidth is { } width)
        {
            if (!float.IsFinite(width) || width <= 0
                || PanelHeight is not { } height || !float.IsFinite(height) || height <= 0)
                throw new InvalidDataException("面板尺寸必须是有限正数。");
        }
        if (!float.IsFinite(Opacity) || Opacity is < 0.25f or > 1f)
            throw new InvalidDataException($"透明度必须在 0.25..1：{Opacity}");
        if (!Enum.IsDefined(Theme))
            throw new InvalidDataException($"未知界面主题：{Theme}");
    }
}
