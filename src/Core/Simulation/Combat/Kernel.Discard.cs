namespace Sts2Solver.Simulation.Combat;

/// <summary>
/// The card-effect discard pipeline, mirroring <c>CombatPredictionSimulator.Discard</c> /
/// <c>DiscardAndDraw</c> (<c>CardCmd.Discard</c>). The turn-end hand flush is separate: the existing
/// engine moves those cards with <c>AddToPile</c> directly, so no discard hook or Sly auto-play runs
/// there (<c>CorePowerSupport.FlushPlayerHandAtTurnEnd</c>).
/// </summary>
public static partial class Kernel
{
    /// <summary>Native <c>CardModel.IsSlyThisTurn</c>: the Sly keyword or the single-turn flag.</summary>
    public static bool IsSlyThisTurn(in Battle battle, in Card card)
        => HasKeyword(battle, card, Keywords.Sly) || (card.Flags & CardFlags.SlyThisTurn) != 0;

    /// <summary>Mirrors <c>CombatPredictionSimulator.Discard(PredictedCard)</c>: one card, its hook, then Sly auto-play.</summary>
    public static void Discard(ref Exec x, Pile pile, int index)
        => DiscardAndDraw(ref x, pile, [index], 0);

    /// <summary>
    /// The shared single-card discard step: move to the bottom of the discard pile, count it, and
    /// dispatch <c>AfterCardDiscarded</c>. Returns whether the move was accepted; the existing
    /// engine still records and dispatches after a refused move, which the callers reproduce.
    /// </summary>
    private static bool DiscardCore(ref Exec x, Pile pile, int index, out bool sly)
    {
        Card card = Piles.At(ref x.B, pile, index);
        sly = IsSlyThisTurn(x.B, card);
        bool moved = MoveCard(ref x.B, x.R, pile, index, Pile.Discard);
        x.B.AddCounter(Counter.CardsDiscardedThisTurn, 1);
        AfterCardDiscardedHook hook = new() { Card = card };
        HookDispatch.Dispatch(ref x, ref hook, gatedByEnding: true);
        return moved;
    }

    /// <summary>
    /// Keep the selected instances across discard hooks, the draw and Sly auto-plays.
    /// Tingsha can kill a Dampen caster and restore upgrades mid-discard, changing even
    /// the cards still in hand. Shuffling can move discarded cards to another pile.
    /// </summary>
    public static void DiscardAndDraw(ref Exec x, Pile pile, scoped ReadOnlySpan<int> selected, int drawCount)
    {
        if (IsOverOrEnding(x.B))
            return;
        if (selected.IsEmpty)
        {
            if (drawCount > 0)
                Draw(ref x, drawCount, fromHandDraw: false);
            return;
        }

        Span<byte> marks = stackalloc byte[selected.Length];
        Span<byte> outer = stackalloc byte[selected.Length];
        int saved = ReserveTransientMarks(ref x, selected.Length, out int first);
        MarkPileCards(ref x.B, pile, selected, marks, outer, first);
        try
        {
            DiscardMarked(ref x, marks, drawCount);
        }
        finally
        {
            RestoreMarkedCards(ref x.B, marks, outer);
            ReleaseTransientMarks(ref x, saved, first, selected.Length);
        }
    }

    /// <summary>
    /// Mirrors Scrape's <c>CardCmd.Discard(choiceContext, cards)</c>: each drawn occurrence carries the
    /// identity byte <c>markOf[i]</c> from before its <c>AfterCardDrawn</c> hooks. The selected
    /// occurrences are discarded in draw order by that identity from whichever pile they now occupy;
    /// the Sly occurrences are auto-played after every discard. Equal copies elsewhere are never
    /// substituted, and a card drawn more than once in this batch (the same value re-entering the draw
    /// pile after an auto-play) is discarded once per occurrence, as the existing engine does with the
    /// same <c>CardModel</c> reference. Outer marks are restored by the caller's <c>finally</c>.
    /// </summary>
    public static void DiscardDrawn(ref Exec x, scoped ReadOnlySpan<Card> drawn,
        scoped ReadOnlySpan<byte> outerMarks, scoped ReadOnlySpan<byte> markOf, int markStart,
        scoped ReadOnlySpan<int> selected)
    {
        if (IsOverOrEnding(x.B) || selected.IsEmpty)
            return;
        if (drawn.Length != outerMarks.Length || drawn.Length != markOf.Length)
            throw new ArgumentException("抽牌记录、外层标记和身份标记的容量必须一致。");
        if (drawn.Length > DynamicTransientMarkCapacity)
            throw new CapacityException("TransientMarks", DynamicTransientMarkCapacity);
        Span<bool> isSelected = stackalloc bool[drawn.Length];
        Span<bool> selectedMark = stackalloc bool[drawn.Length];
        foreach (int item in selected)
        {
            if ((uint)item >= (uint)drawn.Length)
                throw new ArgumentOutOfRangeException(nameof(selected), item, "抽到的牌下标越界。");
            isSelected[item] = true;
            int offset = markOf[item] - markStart;
            if ((uint)offset >= (uint)drawn.Length)
                throw new InvalidOperationException($"抽牌身份标记 {markOf[item]} 不在本批区间内。");
            selectedMark[offset] = true;
        }
        // Restore an unselected occurrence only when no selected occurrence shares its identity: the
        // same physical card can be drawn several times in one batch.
        for (int item = 0; item < drawn.Length; item++)
        {
            int offset = markOf[item] - markStart;
            if (!isSelected[item] && !selectedMark[offset])
                RestoreTransientMark(ref x.B, markOf[item], outerMarks[item]);
        }

        Span<byte> selectedMarks = stackalloc byte[selected.Length];
        for (int i = 0; i < selected.Length; i++)
            selectedMarks[i] = markOf[selected[i]];
        DiscardMarked(ref x, selectedMarks, 0);
    }

    private static void DiscardMarked(ref Exec x, scoped ReadOnlySpan<byte> marks, int drawCount)
    {
        Span<byte> slyMarks = stackalloc byte[marks.Length];
        int slyCount = 0;
        foreach (byte mark in marks)
        {
            if (IsOverOrEnding(x.B))
                return;
            if (!TryFindUniqueTransientMark(x.B, mark, out Pile pile, out int index))
                throw LostDiscardMark(mark, x.B.CardCount);
            if (!DiscardCore(ref x, pile, index, out bool isSly) || x.NeedsChoice)
                return;
            if (isSly)
                slyMarks[slyCount++] = mark;
        }
        if (drawCount > 0)
        {
            Draw(ref x, drawCount, fromHandDraw: false);
            if (x.NeedsChoice)
                return;
        }
        for (int item = 0; item < slyCount; item++)
        {
            if (IsOverOrEnding(x.B) || x.B.Player.IsDead)
                return;
            byte mark = slyMarks[item];
            if (!TryFindUniqueTransientMark(x.B, mark, out Pile pile, out int index))
                throw LostDiscardMark(mark, x.B.CardCount);
            AutoPlay(ref x, pile, index);
            if (x.NeedsChoice)
                return;
        }
    }

    private static UnsupportedException LostDiscardMark(byte mark, int cardCount)
        => new($"弃牌结算时失去瞬态标记（mark={mark}, cards={cardCount}）。");

    /// <summary>Discards every card in the hand, then draws <paramref name="drawCount"/> (CalculatedGamble, ShadowStep).</summary>
    public static void DiscardAllInHand(ref Exec x, int drawCount)
    {
        Span<int> selected = stackalloc int[x.B.HandCount];
        for (int index = 0; index < selected.Length; index++)
            selected[index] = index;
        DiscardAndDraw(ref x, Pile.Hand, selected, drawCount);
    }
}
