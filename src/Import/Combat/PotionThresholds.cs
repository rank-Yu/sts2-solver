// The default thresholds keep the three tiers of CombatSolver's PotionValuationRegistry.Default.StrategicHpCost
// at a62f1850 (MIT License, Copyright (c) 2026 Torch1230 and contributors), whose 18 / 14 / 9 HP become 12 / 10 /
// 8: CombatSolver charged every potion after the dearest at half its cost, Sts2Solver charges each in full.
// Token potions and Potion-shaped Rock refilled by Petrified Toad stay free, as there.
using System.Collections.ObjectModel;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using Sts2Solver.Simulation.Combat;
using NativePotionRarity = MegaCrit.Sts2.Core.Entities.Potions.PotionRarity;

namespace Sts2Solver.Import;

/// <summary>The three 用药门槛 presets: scale ordinary potion thresholds by 1.5, 1 or 0.5.</summary>
public enum SearchPotionThresholdPreset
{
    Conservative,
    Balanced,
    Aggressive,
}

/// <summary>
/// 用药门槛: the HP a route has to save before it drinks a potion, which is the potion's strategic cost in
/// route ordering. A preset scales ordinary potion thresholds. Entropic Brew defaults to one in every preset.
/// </summary>
public static class PotionThresholds
{
    public const int Minimum = 0;
    public const int Maximum = 1000;

    /// <summary>The balanced threshold of a potion type, before any preset or override.</summary>
    public static int Default(string nativeId) => nativeId switch
    {
        "ENTROPIC_BREW" => 1,
        "GLOWWATER_POTION" or "SWIFT_POTION" or "GAMBLERS_BREW" or "DUPLICATOR"
            or "OROBIC_ACID" or "POT_OF_GHOULS" => 12,
        "DISTILLED_CHAOS" or "CLARITY" or "RADIANT_TINCTURE" or "CURE_ALL"
            or "LIQUID_MEMORIES" or "BOTTLED_POTENTIAL" or "TOUCH_OF_INSANITY" => 10,
        _ => 8,
    };

    /// <summary>A default threshold under a preset; every default is even, so the halves stay whole.</summary>
    public static int Scale(int value, SearchPotionThresholdPreset preset) => preset switch
    {
        SearchPotionThresholdPreset.Conservative => checked(value * 3 / 2),
        SearchPotionThresholdPreset.Balanced => value,
        SearchPotionThresholdPreset.Aggressive => value / 2,
        _ => throw new UnsupportedImportException(ImportReason.UnsupportedPolicy, $"未知用药门槛档位：{preset}"),
    };

    /// <summary>The threshold a preset gives a potion type when the player has not overridden it.</summary>
    public static int PresetValue(string nativeId, SearchPotionThresholdPreset preset)
        => nativeId == "ENTROPIC_BREW" ? Default(nativeId) : Scale(Default(nativeId), preset);

    /// <summary>
    /// True when the potion costs nothing whatever the settings say: a token potion, or Potion-shaped Rock
    /// while an unmelted Petrified Toad refills it every fight.
    /// </summary>
    public static bool IsFree(string nativeId, Player? player)
    {
        if (!RulesCompiler.CanonicalPotionModels.TryGetValue(nativeId, out PotionModel? potion))
            throw new UnsupportedImportException(ImportReason.UnsupportedPotion, $"原版没有药水 {nativeId}");
        return potion.Rarity == NativePotionRarity.Token
            || potion is PotionShapedRock && player != null && RenewsPotionShapedRock(player);
    }

    /// <summary>The threshold the search uses for a potion type.</summary>
    public static int Resolve(string nativeId, Player? player, SearchPotionThresholdPreset preset,
        IReadOnlyDictionary<string, int> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        if (IsFree(nativeId, player))
            return 0;
        return overrides.TryGetValue(nativeId, out int value) ? value : PresetValue(nativeId, preset);
    }

    /// <summary>
    /// The thresholds of every registered potion, indexed by registry potion id. A registered potion this
    /// game version does not have gets no rule and never reaches a battle, so it stays at 0.
    /// </summary>
    internal static int[] Table(Player? player, SearchPotionThresholdPreset preset,
        IReadOnlyDictionary<string, int> overrides)
    {
        int[] costs = new int[Registry.PotionCount];
        for (ushort id = 0; id < Registry.PotionCount; id++)
        {
            string nativeId = Registry.Potion(id).NativeId;
            if (RulesCompiler.CanonicalPotionModels.ContainsKey(nativeId))
                costs[id] = Resolve(nativeId, player, preset, overrides);
        }
        return costs;
    }

    /// <summary>The policy's thresholds for the player's belt.</summary>
    internal static int[] Table(Player player, SearchPolicy policy)
        => Table(player, policy.PotionThresholdPreset, policy.PotionThresholdOverrides);

    /// <summary>
    /// Entropic Brew outputs follow the selected preset, or Balanced when any threshold is customized.
    /// Other bottles keep their per-type thresholds.
    /// </summary>
    internal static Rules Apply(Rules rules, Player player, SearchPolicy policy)
    {
        int[] costs = Table(player, policy);
        int[] outputCosts = policy.PotionThresholdOverrides.Count == 0
            ? costs
            : Table(player, SearchPotionThresholdPreset.Balanced, ReadOnlyDictionary<string, int>.Empty);
        return rules.WithPotionStrategicCosts(costs, outputCosts);
    }

    private static bool RenewsPotionShapedRock(Player player)
        => player.Relics.OfType<PetrifiedToad>().Any(static relic => !relic.IsMelted);
}
