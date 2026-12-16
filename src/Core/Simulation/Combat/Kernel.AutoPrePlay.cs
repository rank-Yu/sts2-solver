namespace Sts2Solver.Simulation.Combat;

/// <summary>
/// The AutoPrePlay phase at the player's turn start, mirroring
/// <c>SimulatedCombatState.TriggerAutoPrePlayEarly</c> / <c>ContinueAutoPrePlay</c>: the exhaust pile's
/// Bombardment cards first, then the scheduled auto-plays (Mayhem's amount of draw-pile top cards moved
/// to the play pile, then HistoryCourse's clone of the previous player turn's last attack), then the
/// Imbued enchantment's auto-plays, then WhisperingEarring's first-turn paid auto-plays.
/// </summary>
public static partial class Kernel
{
    internal const string BombardmentId = "BOMBARDMENT";
    internal const string ImbuedEnchantmentId = "IMBUED";

    internal static void AutoPrePlay(ref Exec x)
    {
        if (IsOverOrEnding(x.B) || x.B.Player.IsDead)
            return;
        // Turn-start draws and hooks may already have played this turn's first attack.
        // The previous turn was separated before those hooks, not when this phase starts.
        AutoPlayBombardments(ref x);
        if (x.NeedsChoice)
            return;
        AutoPlayScheduled(ref x);
        if (x.NeedsChoice)
            return;
        if (x.HasPreviousHistoryCourseCard)
        {
            AutoPlayHistoryCourse(ref x, x.PreviousHistoryCourseCard);
            if (x.NeedsChoice)
                return;
        }
        if (x.R.HasHistoryCourse)
            for (int i = 0; i < x.B.CardCount; i++)
                x.B.Cards[i].HistoryCourseRole &= 1;
        AutoPlayImbued(ref x);
        if (x.NeedsChoice) return;
        AutoPlayWhisperingEarring(ref x);
    }

    // Native v0.113.1 WhisperingEarring: pay resources, then auto-play up to thirteen
    // playable cards in hand order, targeting the leftmost enemy. Vakuu owns all nested choices.
    private static void AutoPlayWhisperingEarring(ref Exec x)
    {
        if (x.B.PlayerTurn > 1 || !x.R.HasWhisperingEarring) return;
        bool previous = x.SelectFirstOptions;
        x.SelectFirstOptions = true;
        try
        {
            for (int n = 0; n < 13; n++)
            {
                if (IsOverOrEnding(x.B) || (x.B.Flags & BattleFlags.PlayerTurnEndRequested) != 0) break;
                int hand = 0;
                while (hand < x.B.HandCount && !CanPlayCard(x.B, x.R, hand)) hand++;
                if (hand == x.B.HandCount) break;
                Card card = x.B.Cards[hand];
                byte target = Limits.NoOwner;
                TargetType type = Registry.Card(card.Id).ResolveTargetType(x.B, x.R, card);
                if (type == TargetType.AnyEnemy)
                {
                    for (int i = 0; i < x.B.RosterCount; i++)
                    {
                        byte enemy = EnemyOwner(x.B.Roster[i]);
                        if (IsHittable(x.B, enemy)) { target = enemy; break; }
                    }
                }
                else if (type == TargetType.AnyPlayer) target = Limits.PlayerOwner;
                PlayPaidCard(ref x, hand, target, isAutoPlay: true);
            }
        }
        finally { x.SelectFirstOptions = previous; }
    }

    // Native Bombardment checks the captured card object's current pile when its hook runs.
    private static void AutoPlayBombardments(ref Exec x)
    {
        if (!Registry.TryCard(BombardmentId, out ushort bombardment)) return;
        Span<int> slots = stackalloc int[x.B.ExhaustCount];
        int count = 0;
        for (int i = 0; i < x.B.ExhaustCount; i++)
            if (Piles.At(ref x.B, Pile.Exhaust, i).Id == bombardment) slots[count++] = i;
        if (count == 0) return;

        Span<byte> marks = stackalloc byte[count];
        Span<byte> outer = stackalloc byte[count];
        int saved = ReserveTransientMarks(ref x, count, out int first);
        MarkPileCards(ref x.B, Pile.Exhaust, slots[..count], marks, outer, first);
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (IsOverOrEnding(x.B) || x.B.Player.IsDead || x.NeedsChoice) return;
                if (TryFindUniqueTransientMark(x.B, marks[i], out Pile pile, out int slot) && pile == Pile.Exhaust)
                    AutoPlay(ref x, pile, slot);
            }
        }
        finally
        {
            RestoreMarkedCards(ref x.B, marks, outer);
            ReleaseTransientMarks(ref x, saved, first, count);
        }
    }

    /// <summary>
    /// <c>ContinueScheduledAutoPlays</c>' Mayhem stage: MayhemPower's amount of draw-pile top cards
    /// are moved to the play pile first (<c>MoveCardsForAutoPlay</c>, shuffling when the draw pile is
    /// empty) and then auto-played in that order.
    /// </summary>
    private static void AutoPlayScheduled(ref Exec x)
    {
        if (!Registry.TryPower("MAYHEM_POWER", out ushort mayhem))
            return;
        int count = GetAmount(x.B, Limits.PlayerOwner, mayhem);
        if (count <= 0)
            return;
        if (count > Limits.Cards)
            throw new CapacityException("AutoPlayCards", Limits.Cards);
        Span<Card> captured = stackalloc Card[count];
        int moved = 0;
        for (int index = 0; index < count; index++)
        {
            ShuffleIfNecessary(ref x);
            if (x.NeedsChoice)
                return;
            if (x.B.DrawCount == 0)
                break;
            Card card = Piles.At(ref x.B, Pile.Draw, 0);
            Piles.MoveToEnd(ref x.B, Pile.Draw, 0, Pile.Play);
            captured[moved++] = card;
        }
        if (moved == 0)
            return;
        // MoveCardsForAutoPlay keeps the live CardModels: an earlier auto-play can move a later queued
        // card to another pile (SummonForth moves a queued Sovereign Blade to hand) or remove it from
        // combat. Mark each queued instance with the dynamic 64..255 identity range shared through
        // TransientMarkBase (Sly/Stoke/Decisions also allocate there); the mark travels with the value
        // and is cleared in finally.
        int markBase = x.TransientMarkBase;
        if (64 + markBase + moved > 256)
            throw new CapacityException("TransientMarks", 256 - 64);
        x.TransientMarkBase = checked((byte)(markBase + moved));
        int markStart = 64 + markBase;
        int playStart = Piles.Start(x.B, Pile.Play);
        for (int index = 0; index < moved; index++)
            x.B.Cards[playStart + index].TransientMark = checked((byte)(markStart + index));
        try
        {
            for (int index = 0; index < moved; index++)
            {
                if (IsOverOrEnding(x.B) || x.B.Player.IsDead)
                    return;
                byte mark = checked((byte)(markStart + index));
                if (TryFindUniqueTransientMark(x.B, mark, out Pile pile, out int position))
                {
                    AutoPlay(ref x, pile, position);
                }
                else
                {
                    // The existing engine's AutoPlay re-adds a live card whose GetPile(State) is null
                    // (a queued card that left combat) and plays it again.
                    AutoPlay(ref x, captured[index], Limits.NoOwner, skipXCapture: false,
                        historyCourseDupe: false, out _, out _, out _);
                }
                if (x.NeedsChoice)
                    return;
            }
        }
        finally
        {
            for (int position = 0; position < x.B.CardCount; position++)
            {
                if (x.B.Cards[position].TransientMark >= markStart
                    && x.B.Cards[position].TransientMark < markStart + moved)
                {
                    x.B.Cards[position].TransientMark = 0;
                }
            }
            for (int slot = 0; slot < Limits.DetachedCards; slot++)
            {
                if (x.B.DetachedCards[slot].TransientMark >= markStart
                    && x.B.DetachedCards[slot].TransientMark < markStart + moved)
                {
                    x.B.DetachedCards[slot].TransientMark = 0;
                }
            }
            x.TransientMarkBase = checked((byte)markBase);
        }
    }

    /// <summary>
    /// <c>SimulatedCombatState.ContinueScheduledAutoPlays</c>' HistoryCourse stage (after Mayhem's
    /// cards, before the Imbued stage): for every non-melted HistoryCourse relic, clone the previous
    /// player turn's last attack and auto-play the clone. <c>CreateDupeForPlayer</c> is a clone with
    /// <c>IsDupe = true</c> and the Exhaust keyword removed; the kernel's dupe flag makes the play
    /// leave combat instead of moving to a result pile and keeps it out of the recorded last attack.
    /// </summary>
    private static void AutoPlayHistoryCourse(ref Exec x, in Card previous)
    {
        if (x.B.PlayerTurn <= 1 || !Registry.TryRelic("HISTORY_COURSE", out ushort historyCourse))
            return;
        for (int relic = 0; relic < x.R.Relics.Count; relic++)
        {
            Relic row = x.B.GetRelic(x.R, relic);
            if (row.Id != historyCourse || (row.Flags & RelicFlags.Melted) != 0)
                continue;
            Card copy = CloneCard(PreviousHistoryCourse(x.B, previous));
            copy.IsDupe = true;
            copy.RemoveKeyword(Keywords.Exhaust);
            AutoPlay(ref x, copy, Limits.NoOwner, skipXCapture: false, historyCourseDupe: true,
                out _, out _, out _);
            if (x.NeedsChoice)
                return;
            if (IsOverOrEnding(x.B) || x.B.Player.IsDead)
                return;
        }
    }

    /// <summary>
    /// Imbued captures the original cards in AllCards order. Earlier plays can move them or
    /// generate other cards, so follow the original instances across piles until their turn.
    /// </summary>
    private static void AutoPlayImbued(ref Exec x)
    {
        if (x.B.PlayerTurn > 1 || !Registry.TryEnchantment(ImbuedEnchantmentId, out ushort imbued))
            return;
        Span<int> positions = stackalloc int[x.B.CardCount];
        int count = 0;
        for (int position = 0; position < x.B.CardCount; position++)
            if (x.B.Cards[position].EnchantmentId == imbued + 1)
                positions[count++] = position;
        if (count == 0)
            return;

        int saved = ReserveTransientMarks(ref x, count, out int first);
        Span<byte> outer = stackalloc byte[count];
        for (int i = 0; i < count; i++)
        {
            ref Card card = ref x.B.Cards[positions[i]];
            outer[i] = card.TransientMark;
            card.TransientMark = checked((byte)(first + i));
        }
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (IsOverOrEnding(x.B) || x.B.Player.IsDead)
                    return;
                if (!TryFindUniqueTransientMark(x.B, (byte)(first + i), out Pile pile, out int index))
                    throw new UnsupportedException("Imbued 待打出的卡已离开战斗牌堆。");
                Piles.At(ref x.B, pile, index).TransientMark = outer[i];
                AutoPlay(ref x, pile, index, Limits.NoOwner, skipXCapture: false, out _, out _, out _);
                if (x.NeedsChoice)
                    return;
            }
        }
        finally
        {
            for (int i = 0; i < count; i++)
                if (outer[i] != 0)
                    RestoreTransientMark(ref x.B, (byte)(first + i), outer[i]);
            ReleaseTransientMarks(ref x, saved, first, count);
        }
    }
}
