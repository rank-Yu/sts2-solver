using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Sts2Solver.Simulation.Combat;

public enum Side : byte
{
    None = 0,
    Player = 1,
    Enemy = 2,
}

/// <summary>Native <c>PlayerTurnPhase</c>; values match the native enum.</summary>
public enum PlayerPhase : byte
{
    None = 0,
    Start = 1,
    AutoPrePlay = 2,
    Play = 3,
    AutoPostPlay = 4,
    End = 5,
}

public enum Outcome : byte
{
    None = 0,
    Victory = 1,
    Defeat = 2,

    /// <summary>
    /// The encounter's event-defeat ending (<c>SearchBoundaryReason.EventDefeat</c>): the Battleworn
    /// Dummy's time limit expired and the existing engine stopped at
    /// <c>SimulatedCombatState.BattlewornDummyTimedOut</c>. Like the existing search's <c>won</c>, this
    /// is neither a victory nor a normal defeat.
    /// </summary>
    EventDefeat = 3,
}

[Flags]
public enum BattleFlags : byte
{
    None = 0,
    PlayerHooksActive = 1 << 0,
    PlayerTurnEndRequested = 1 << 1,
    OstyPresent = 1 << 2,

    /// <summary>Native <c>CombatTurnState.PendingLoss</c> (<c>IsAboutToLose</c>).</summary>
    PendingLoss = 1 << 3,

    /// <summary>
    /// Native <c>CombatPredictionSimulator.HasRisk</c> (the snapshot's uncompensated risk). Imported
    /// from the root; generated-card choices are compensated, so the kernel never raises it itself.
    /// Monotonic for the rest of the combat.
    /// </summary>
    HasRisk = 1 << 4,

    /// <summary>
    /// The native <c>Player.Osty</c> pet exists. It is set by the root import when the pet is present
    /// and by the first <see cref="Kernel.SummonOsty"/>. Native keeps the pet object (and its
    /// <c>DieForYouPower</c>) after death, so this is monotonic for the combat. The existing engine's
    /// <c>BeginSideTurn(player)</c> reaches the pet through <c>Player.Osty</c>; resetting Osty's
    /// per-turn counters therefore also applies to a pet summoned during the search.
    /// </summary>
    OstyEverPresent = 1 << 5,

    /// <summary>
    /// <see cref="Battle.HistoryCourseCard"/> holds the last attack the player finished this turn
    /// (<c>SimulatedCombatState._lastAttackThisTurn</c>). Cleared when the turn-start auto-play consumes
    /// it and when an imported stable boundary has no live value.
    /// </summary>
    HistoryCourseCardPresent = 1 << 6,

    /// <summary>
    /// The host answers the next player turns' turn-start choices on the visible setup page: it
    /// releases <c>CardSelectCmd.Selector</c> before the native <c>SetupPlayerTurn</c>, so the first
    /// <see cref="ChoiceTiming.PlayerTurnStart"/> choice pauses the setup task and the side start and
    /// orb turn-start pass run at that pause. Clear means the host answers those choices through the
    /// selector (no pause; the side start runs after the hand draw). Only the ordinary EndTurn path
    /// reads it. The root import sets it from the host's current turn-setup takeover mode; a
    /// comparison import copies it from the prediction. It is constant for a search.
    /// </summary>
    TurnStartChoicePauses = 1 << 7,
}

/// <summary>Combat pile segments, in their storage order inside <see cref="Battle.Cards"/>.</summary>
public enum Pile : byte
{
    Hand = 0,
    Draw = 1,
    Discard = 2,
    Exhaust = 3,
    Play = 4,
}

/// <summary>
/// Indexes into <see cref="Battle.Counters"/>. Only counters that affect future resolution
/// belong here; presentation-only history stays out of the state.
/// </summary>
public enum Counter : byte
{
    // Player per-turn counters (SimulatedCombatState maps keyed by the player creature). They reset
    // in BeginSideTurn at the player turn start and persist through the enemy turn.
    CardsPlayedThisTurn,
    ManualCardsPlayedThisTurn,
    CardPlayStartsThisTurn,
    AttackPlayStartsThisTurn,
    AttackSkillStartsThisTurn,
    ZeroCostAttackStartsThisTurn,
    CardPlaySeriesStartedThisTurn,
    AttacksPlayedThisTurn,
    ShivsPlayedThisTurn,
    SkillCardsPlayedThisTurn,
    BlockCardsPlayedThisTurn,
    CardsExhaustedThisTurn,
    CardsDiscardedThisTurn,
    PlayerAttacksThisTurn,
    NonHandDrawsThisTurn,
    StatusCardsDrawnThisTurn,
    EnergySpentThisTurn,

    // Combat-long player counters.
    CumulativeHpLost,
    RecoveredHp,

    /// <summary>
    /// Player unblocked-damage events this combat (<c>History.Entries.OfType&lt;DamageReceivedEntry&gt;</c>
    /// with <c>Receiver == owner &amp;&amp; Result.UnblockedDamage &gt; 0</c>): the TearAsunder multiplier.
    /// Imported from the existing engine's pre-prediction history and incremented during the search.
    /// </summary>
    PlayerUnblockedDamageEvents,

    // Route counters read by the score port (Scorer). Appended only, so every existing value
    // keeps its index.
    LongTermResourceValue,
    AngerCopiesGenerated,
    DeathSaveRelicHpRestored,
    DeathSavePotionHpRestored,
    DeathSaveUseCount,
    AutomaticPotionUseCount,

    /// <summary>
    /// <c>SimulatedCombatState._lastNormalizedVitalSparkAmount</c> (<see cref="int.MinValue"/> = null).
    /// <see cref="Kernel.NormalizeCardAfflictions"/> rewrites Tainted amounts only when this
    /// differs from the current total Vital Spark amount.
    /// </summary>
    VitalSparkNormalizedAmount,

    /// <summary>
    /// <c>SimulatedCombatState._skillsPlayedThisTurn</c> membership for the player: 1 after a Skill
    /// card finished this side turn, reset at that side's turn end. Distinct from
    /// <see cref="SkillCardsPlayedThisTurn"/>, which the evaluation and Letter Opener consume.
    /// </summary>
    SkillPlayedThisSideTurn,

    /// <summary>
    /// Combat-long finished card plays (<c>SimulatedCombatState.GetFinishedPlaysBeforePrediction</c>
    /// plus every completed play in this search): the GoldAxe calculated-damage multiplier
    /// (<c>CalculatedVarSpecRegistry.CountFinishedCardPlays</c>).
    /// </summary>
    FinishedCardPlays,
    /// Bitmask of enemy owners whose MagiKnight applied DampenPower to the player
    /// (<c>SimulatedCombatState._dampenCasters</c>), one bit per enemy owner index.
    /// </summary>
    DampenCasterMask,

    /// <summary>
    /// Combat-long cards drawn by the player, including the root history
    /// (<c>SimulatedCombatState.GetCardsDrawnBeforePrediction</c>): the Murder calculated-damage
    /// multiplier (<c>CalculatedVarSpecRegistry.CountDrawnCards</c>).
    /// </summary>
    CardsDrawn,

    /// <summary>
    /// Lightning orbs channelled this combat (<c>CalculatedVarSpecRegistry.CountLightningChannels</c>):
    /// Voltaic's calculated channel count.
    /// </summary>
    LightningChannels,

    /// <summary>
    /// Every orb channelled this combat: the existing engine's 1000-channel safety cap
    /// (<c>CombatPredictionSimulator.MaxSimulatedChanneledOrbs</c>).
    /// </summary>
    OrbChannels,

    /// <summary>
    /// Stars gained this player turn (<c>SimulatedCombatState.GetStarsGainedThisTurn</c>, positive
    /// gains only): Radiate's CalculatedHits multiplier. Reset in the player side-turn begin.
    /// </summary>
    StarsGainedThisTurn,

    /// <summary>
    /// Creature attacks by Osty this turn (<c>SimulatedCombatState._creatureAttacksThisTurn</c> for the
    /// Osty pet): the Rattle calculated-hit multiplier. Reset in <c>BeginSideTurn(player)</c> when
    /// <see cref="BattleFlags.OstyEverPresent"/> is set, matching the existing engine's
    /// <c>ownerPlayer.Osty</c> lookup (which also contains a pet summoned during the search). Root
    /// history is imported.
    /// </summary>
    OstyAttacksThisTurn,

    /// <summary>
    /// The player applied DoomPower this turn (<c>SimulatedCombatState._doomAppliersThisTurn</c> for the
    /// player): the DeathsDoor block-repeat condition. Reset at the player's turn start.
    /// </summary>
    DoomAppliedThisTurn,

    /// <summary>
    /// Combat-long Ethereal card plays by the player (<c>CountEtherealPlays</c>: root history plus each
    /// <c>CardPlayFinishedEntry.WasEthereal</c>): the PullFromBelow multiplier. Only grows.
    /// </summary>
    EtherealPlays,

    /// <summary>
    /// Combat-long cards generated by the player (<c>CalculatedVarSpecRegistry.CountGeneratedCards</c>:
    /// <c>SimulatedCombatState.GetCardsGeneratedBeforePrediction</c> plus every
    /// <c>CombatPredictionCardGeneratedEntry</c> whose creator is the player): Supermassive's
    /// calculated-damage multiplier. Imported from the root history and incremented on every generation
    /// path that records <c>CombatPredictionHistory.CardGenerated</c>.
    /// </summary>
    CardsGeneratedThisCombat,

    /// <summary>
    /// Potions generated during this combat and then used (they never occupied a root slot). The
    /// existing snapshot's <c>PotionUseCount</c> counts every <c>PredictedPotionUse</c>; the scorer
    /// adds this counter because the root-slot diff cannot see generated uses.
    /// </summary>
    GeneratedPotionUseCount,

    /// <summary>
    /// Packed strategic cost of generated potion uses: low 16 bits explicit uses, high 16 bits
    /// automatic uses. A refilled slot holds a generated bottle even if the potion type matches the original;
    /// <c>freeFromEntropic</c> potions cost zero. The split keeps automatic uses out of
    /// <c>ExplicitPotionStrategicCost</c> exactly as the root-slot diff does.
    /// </summary>
    GeneratedPotionStrategicCost,

    /// <summary>
    /// Bit i set when potion slot i holds a potion procured with <c>freeFromEntropic: true</c>
    /// (<c>SimulatedCombatState._freeEntropicPotions</c>). Consuming the slot clears the bit; a used
    /// free potion contributes zero <c>PotionUsePolicy.StrategicHpCost</c>.
    /// </summary>
    EntropicFreePotionMask,

    /// <summary>
    /// Stolen gold still held by a living thief (<c>SimulatedCombatState._outstandingStolenGold</c>):
    /// <c>ThieveryPower.DynamicVars.Gold</c> plus every <c>HeistPower</c> amount. Incremented when
    /// <c>RecordThievery</c> steals gold, decremented when a <c>HeistPower</c> owner dies
    /// (<c>RecoverStolenResources</c>); escaping leaves it outstanding.
    /// </summary>
    OutstandingStolenGold,

    /// <summary>
    /// Stolen cards still held by a living thief (<c>SimulatedCombatState._outstandingStolenCards</c>):
    /// one per <c>SwipePower</c> with a stolen card. Incremented by THIEVERY, decremented by
    /// <c>RecoverStolenResources</c> when the thief dies; escaping leaves it outstanding.
    /// </summary>
    OutstandingStolenCards,

    // Per-source growth reward counts (SimulatedCombatState._growthRewards). Two 16-bit source
    // values per counter; see GrowthRewards. The fixed counter array has room for all of them,
    // so the Battle layout is unchanged.
    GrowthRewardsHandOfGreedTheHunt,
    GrowthRewardsFeedRoyalties,
    GrowthRewardsAlchemizeGeneticAlgorithm,
    GrowthRewardsTheScytheGoopy,
    GrowthRewardsForbiddenGrimoireMadScience,
}

/// <summary>
/// All branch-mutable state of one combat at a stable boundary. Unmanaged and reference-free:
/// a copy is a deep fork, and the byte image is the state identity. See
/// <c>docs/combat-state-layout.md</c>. Field order avoids implicit padding; the total size
/// is asserted by <c>Sts2Solver.KernelChecks</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct Battle
{
    /// <summary>
    /// Offset of <see cref="Cards"/>: the end of the packed header. The complete header (including
    /// <see cref="HistoryCourseCard"/>) is <c>PackedSize</c> bytes for an empty state.
    /// </summary>
    public const int HeaderSize = 3192;

    /// <summary>
    /// <see cref="System.Runtime.CompilerServices.Unsafe.SizeOf{T}"/> of the complete struct. The
    /// packed prefix of a full deck is <c>HeaderSize + Limits.Cards * 46 = 32632</c> bytes; the
    /// struct itself is 32632 bytes with no trailing padding. Both are below the CLR's
    /// 65,535-byte array-element limit.
    /// </summary>
    public const int ExpectedSize = 32632;

    public int Round;
    public int PlayerTurn;
    public int ShuffleEventCount;
    public uint NextCombatId;
    public int Energy;
    public int Stars;
    public int Gold;

    public Side Side;
    public PlayerPhase Phase;
    public Outcome Outcome;
    public BattleFlags Flags;

    /// <summary>Pile sizes. A single pile is bounded by <see cref="Limits.Cards"/> (640).</summary>
    public ushort HandCount;
    public ushort DrawCount;
    public ushort DiscardCount;
    public ushort ExhaustCount;
    public ushort PlayCount;
    public byte MaxHandSize;

    /// <summary>Known enemies, including dead and escaped ones.</summary>
    public byte EnemyCount;

    /// <summary>Enemies currently in the roster, in native roster order.</summary>
    public byte RosterCount;

    public byte PowerCount;
    public byte RelicStateCount;
    public byte OrbCount;
    public byte OrbCapacity;
    public byte PotionSlotCount;

    /// <summary>Used entries of <see cref="DecimalVars"/> (canonical: contiguous 0..count-1).</summary>
    public byte DecimalVarCount;

    // Explicit alignment bytes keep all padding deterministic in the packed header.
    private byte _padding1;

    /// <summary>
    /// Selected-card values of instanced powers that clone them at a later turn (NightmarePower).
    /// Referenced by <see cref="Power.Aux0"/> (slot + 1); a zeroed slot is free. Part of the
    /// header byte image so both the fingerprint and equality cover it.
    /// </summary>
    public DetachedCardArray DetachedCards;
    /// <summary>Slots refilled with a new bottle of the original potion type.</summary>
    public ushort SameTypeRefillMask;

    public readonly bool HoldsOriginalPotion(int slot, ushort original)
        => original != 0 && Potions[slot] == original && (SameTypeRefillMask & (1 << slot)) == 0;

    /// <summary>
    /// Exact decimal card-variable deltas (Thrash). A card references a slot through
    /// <see cref="Card.Private"/> (slot + 1); values are canonicalized in detached-card then
    /// card storage order at every stable boundary. Part of the header byte image.
    /// </summary>
    public DecimalVarArray DecimalVars;

    /// <summary>Indexes into <see cref="Enemies"/>, in native roster order.</summary>
    public Roster Roster;

    public PotionSlots Potions;

    public Creature Player;
    public Creature Osty;
    public CounterArray Counters;
    public RngStreams Rng;
    public EnemyArray Enemies;
    public PowerArray Powers;
    public RelicStateArray RelicStates;
    public RelicStateFlagsArray RelicStateFlags;
    public OrbArray Orbs;

    /// <summary>
    /// The last non-dupe attack of the player turn. The source card carries HistoryCourseRole;
    /// stable boundaries refresh this value from that original, matching the mutable native history
    /// reference. Start-phase roots hold the previous turn; ContinuePlayerPlayPhase separates it into
    /// Exec before the new turn's draw/auto-play hooks. The snapshot itself has no source mark.
    /// </summary>
    public FoolState Fool;
    /// <summary>Wuppy is retained after death; its HP intercepts powered damage before block.</summary>
    public Creature Wuppy;

    // Keep the card array aligned to 8 bytes after the final inline card.
    private ushort _paddingBeforeHistoryCard;
    public Card HistoryCourseCard;

    /// <summary>
    /// The five pile segments. Only <c>[0, CardCount)</c> is defined; storage at and after
    /// <see cref="CardCount"/> is undefined and must never be read. This is the last field so a
    /// packed state ends with the cards actually in use.
    /// </summary>
    public CardArray Cards;

    public readonly Relic GetRelic(Rules rules, int index) => rules.Relics.Read(this, index);

    [System.Diagnostics.CodeAnalysis.UnscopedRef]
    public ref RelicState RelicState(Rules rules, int index)
        => ref RelicStates[rules.Relics.StateSlot(index)];

    [System.Diagnostics.CodeAnalysis.UnscopedRef]
    public ref RelicFlags RelicFlags(Rules rules, int index)
        => ref RelicStateFlags[rules.Relics.StateSlot(index)];

    public readonly int CardCount => HandCount + DrawCount + DiscardCount + ExhaustCount + PlayCount;

    /// <summary>Number of bytes a packed copy of <paramref name="battle"/> occupies.</summary>
    public static int PackedSize(in Battle battle)
        => HeaderSize + battle.CardCount * Unsafe.SizeOf<Card>();

    /// <summary>
    /// Copies only the packed prefix of <paramref name="source"/> into <paramref name="destination"/>.
    /// The destination suffix is left untouched and undefined. Hot-path forks use this instead of a
    /// struct assignment so a state pays for the cards it actually holds.
    /// </summary>
    public static void CopyPacked(in Battle source, ref Battle destination)
    {
        int bytes = PackedSize(in source);
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in source, 1))[..bytes]
            .CopyTo(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref destination, 1)));
    }

    public readonly bool IsOver => Outcome != Outcome.None;

    public readonly int Counter(Counter counter) => Counters[(int)counter];

    public void AddCounter(Counter counter, int amount) => Counters[(int)counter] += amount;

    public void SetCounter(Counter counter, int value) => Counters[(int)counter] = value;

    /// <summary>Creature behind an owner index: player, Osty or a known enemy.</summary>
    [UnscopedRef]
    public ref Creature Creature(byte owner)
    {
        if (owner == Limits.PlayerOwner)
            return ref Player;
        if (owner == Limits.OstyOwner)
            return ref Osty;
        if (owner == Limits.WuppyOwner)
            return ref Wuppy;
        int enemy = owner - Limits.FirstEnemyOwner;
        if ((uint)enemy >= EnemyCount)
            throw new ArgumentOutOfRangeException(nameof(owner), owner, "未知的生物下标。");
        return ref Enemies[enemy].Creature;
    }

    [UnscopedRef]
    public ref Enemy Enemy(byte owner)
    {
        int enemy = owner - Limits.FirstEnemyOwner;
        if ((uint)enemy >= EnemyCount)
            throw new ArgumentOutOfRangeException(nameof(owner), owner, "未知的敌人下标。");
        return ref Enemies[enemy];
    }

    [UnscopedRef]
    public ref RngState RngStream(RngStream stream) => ref Rng[(int)stream];
}

/// <summary>Pile segment operations over <see cref="Battle.Cards"/>.</summary>
public static class Piles
{
    public static int Count(in Battle battle, Pile pile) => pile switch
    {
        Pile.Hand => battle.HandCount,
        Pile.Draw => battle.DrawCount,
        Pile.Discard => battle.DiscardCount,
        Pile.Exhaust => battle.ExhaustCount,
        Pile.Play => battle.PlayCount,
        _ => throw new ArgumentOutOfRangeException(nameof(pile), pile, null),
    };

    public static int Start(in Battle battle, Pile pile) => pile switch
    {
        Pile.Hand => 0,
        Pile.Draw => battle.HandCount,
        Pile.Discard => battle.HandCount + battle.DrawCount,
        Pile.Exhaust => battle.HandCount + battle.DrawCount + battle.DiscardCount,
        Pile.Play => battle.HandCount + battle.DrawCount + battle.DiscardCount + battle.ExhaustCount,
        _ => throw new ArgumentOutOfRangeException(nameof(pile), pile, null),
    };

    /// <summary>Pile and pile-local index of an absolute card position.</summary>
    public static Pile PileOf(in Battle battle, int absolute, out int index)
    {
        if ((uint)absolute >= (uint)battle.CardCount)
            throw new ArgumentOutOfRangeException(nameof(absolute), absolute, "卡牌绝对位置越界。");
        Pile pile = absolute switch
        {
            _ when absolute < battle.HandCount => Pile.Hand,
            _ when absolute < battle.HandCount + battle.DrawCount => Pile.Draw,
            _ when absolute < battle.HandCount + battle.DrawCount + battle.DiscardCount => Pile.Discard,
            _ when absolute < battle.HandCount + battle.DrawCount + battle.DiscardCount + battle.ExhaustCount =>
                Pile.Exhaust,
            _ => Pile.Play,
        };
        index = absolute - Start(battle, pile);
        return pile;
    }

    public static Span<Card> Cards(ref Battle battle, Pile pile)
        => MemoryMarshal.CreateSpan(ref battle.Cards[0], battle.CardCount)
            .Slice(Start(battle, pile), Count(battle, pile));

    public static ReadOnlySpan<Card> ReadCards(in Battle battle, Pile pile)
        => MemoryMarshal.CreateReadOnlySpan(in battle.Cards[0], battle.CardCount)
            .Slice(Start(battle, pile), Count(battle, pile));

    public static ref Card At(ref Battle battle, Pile pile, int index)
    {
        if ((uint)index >= (uint)Count(battle, pile))
            throw new ArgumentOutOfRangeException(nameof(index), index, $"{pile} 牌堆没有这个位置。");
        return ref battle.Cards[Start(battle, pile) + index];
    }

    /// <summary>Removes and returns the card at <paramref name="index"/>; later cards shift left.</summary>
    public static Card RemoveAt(ref Battle battle, Pile pile, int index)
    {
        int count = Count(battle, pile);
        if ((uint)index >= (uint)count)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"{pile} 牌堆没有这个位置。");
        int total = battle.CardCount;
        int position = Start(battle, pile) + index;
        Span<Card> all = MemoryMarshal.CreateSpan(ref battle.Cards[0], total);
        Card card = all[position];
        Kernel.PreserveHistoryCourseSource(ref battle, card);
        all.Slice(position + 1, total - position - 1).CopyTo(all.Slice(position));
        SetCount(ref battle, pile, count - 1);
        return card;
    }

    /// <summary>
    /// Moves the card at <paramref name="index"/> of <paramref name="from"/> to
    /// <paramref name="insert"/> of <paramref name="to"/>, exactly like <see cref="RemoveAt"/> followed
    /// by <see cref="Insert"/>. Only the cards between the two positions rotate; the rest of the
    /// storage stays in place. <paramref name="insert"/> is the pile-local index after the removal.
    /// </summary>
    public static void Move(ref Battle battle, Pile from, int index, Pile to, int insert)
    {
        int fromCount = Count(battle, from);
        if ((uint)index >= (uint)fromCount)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"{from} 牌堆没有这个位置。");
        int toCount = Count(battle, to) - (to == from ? 1 : 0);
        if ((uint)insert > (uint)toCount)
            throw new ArgumentOutOfRangeException(nameof(insert), insert, $"{to} 牌堆插入位置越界。");
        int total = battle.CardCount;
        int source = Start(battle, from) + index;
        SetCount(ref battle, from, fromCount - 1);
        int destination = Start(battle, to) + insert;
        SetCount(ref battle, to, toCount + 1);
        if (destination == source)
            return;
        Span<Card> all = MemoryMarshal.CreateSpan(ref battle.Cards[0], total);
        Card card = all[source];
        if (destination > source)
            all.Slice(source + 1, destination - source).CopyTo(all.Slice(source));
        else
            all.Slice(destination, source - destination).CopyTo(all.Slice(destination + 1));
        all[destination] = card;
    }

    /// <summary>
    /// Moves a card to the bottom of <paramref name="to"/>, adjusting for same-pile removal, and
    /// returns its pile-local index after the move.
    /// </summary>
    public static int MoveToEnd(ref Battle battle, Pile from, int index, Pile to)
    {
        int insert = Count(battle, to) - (to == from ? 1 : 0);
        Move(ref battle, from, index, to, insert);
        return insert;
    }

    /// <summary>Inserts <paramref name="card"/> at <paramref name="index"/>; later cards shift right.</summary>
    public static void Insert(ref Battle battle, Pile pile, int index, in Card card)
    {
        int count = Count(battle, pile);
        if ((uint)index > (uint)count)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"{pile} 牌堆插入位置越界。");
        int total = battle.CardCount;
        if (total >= Limits.Cards)
            throw new CapacityException("Cards", Limits.Cards);
        int position = Start(battle, pile) + index;
        Span<Card> all = MemoryMarshal.CreateSpan(ref battle.Cards[0], total + 1);
        all.Slice(position, total - position).CopyTo(all.Slice(position + 1));
        all[position] = card;
        SetCount(ref battle, pile, count + 1);
    }

    public static void Append(ref Battle battle, Pile pile, in Card card)
        => Insert(ref battle, pile, Count(battle, pile), card);

    /// <summary>
    /// Moves the top draw card to the end of the hand. The draw segment directly follows the hand,
    /// so this only moves the boundary.
    /// </summary>
    public static void DrawTopToHand(ref Battle battle)
    {
        if (battle.DrawCount == 0)
            throw new InvalidOperationException("抽牌堆为空。");
        battle.HandCount++;
        battle.DrawCount--;
    }

    private static void SetCount(ref Battle battle, Pile pile, int value)
    {
        ushort count = checked((ushort)value);
        switch (pile)
        {
            case Pile.Hand: battle.HandCount = count; break;
            case Pile.Draw: battle.DrawCount = count; break;
            case Pile.Discard: battle.DiscardCount = count; break;
            case Pile.Exhaust: battle.ExhaustCount = count; break;
            case Pile.Play: battle.PlayCount = count; break;
            default: throw new ArgumentOutOfRangeException(nameof(pile), pile, null);
        }
    }
}

/// <summary>
/// The ten built-in growth reward sources, in the order of the existing engine's
/// <c>GrowthSource</c> enum. The kernel cannot reference that enum; the bridge maps by index.
/// </summary>
public enum GrowthRewardSource : byte
{
    HandOfGreed = 0,
    TheHunt,
    Feed,
    Royalties,
    Alchemize,
    GeneticAlgorithm,
    TheScythe,
    Goopy,
    ForbiddenGrimoire,
    MadScience,
}

/// <summary>
/// Accessors for <c>SimulatedCombatState._growthRewards</c> inside <see cref="Battle.Counters"/>.
/// Each counter packs two 16-bit source counts so the ten sources fit in five of the existing
/// counters; the counters array size (and therefore the state layout) does not change. The existing
/// engine records at most one reward per resolved card effect, orders of magnitude below the 16-bit
/// ceiling; a value that would overflow is an explicit capacity boundary, never truncated.
/// </summary>
public static class GrowthRewards
{
    public const int SourceCount = 10;
    private const int Mask = 0xFFFF;

    public static int Get(in Battle battle, GrowthRewardSource source)
    {
        int packed = battle.Counter(CounterFor(source));
        return ((int)source & 1) == 0 ? packed & Mask : (int)((uint)packed >> 16) & Mask;
    }

    public static void Add(ref Battle battle, GrowthRewardSource source)
    {
        int value = Get(battle, source);
        if (value == Mask)
            throw new CapacityException($"{nameof(GrowthRewards)}.{source}", Mask);
        Set(ref battle, source, value + 1);
    }

    public static void Set(ref Battle battle, GrowthRewardSource source, int value)
    {
        if ((uint)value > Mask)
            throw new CapacityException($"{nameof(GrowthRewards)}.{source}", Mask);
        Counter counter = CounterFor(source);
        int packed = battle.Counter(counter);
        packed = ((int)source & 1) == 0
            ? (int)(((uint)packed & 0xFFFF0000u) | (uint)value)
            : (int)(((uint)packed & 0x0000FFFFu) | ((uint)value << 16));
        battle.SetCounter(counter, packed);
    }

    private static Counter CounterFor(GrowthRewardSource source) => source switch
    {
        GrowthRewardSource.HandOfGreed or GrowthRewardSource.TheHunt
            => Counter.GrowthRewardsHandOfGreedTheHunt,
        GrowthRewardSource.Feed or GrowthRewardSource.Royalties
            => Counter.GrowthRewardsFeedRoyalties,
        GrowthRewardSource.Alchemize or GrowthRewardSource.GeneticAlgorithm
            => Counter.GrowthRewardsAlchemizeGeneticAlgorithm,
        GrowthRewardSource.TheScythe or GrowthRewardSource.Goopy
            => Counter.GrowthRewardsTheScytheGoopy,
        GrowthRewardSource.ForbiddenGrimoire or GrowthRewardSource.MadScience
            => Counter.GrowthRewardsForbiddenGrimoireMadScience,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };
}
