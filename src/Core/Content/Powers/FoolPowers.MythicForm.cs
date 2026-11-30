// 对照游戏 0.114.0 (a7b9a9c0) MythicFormPower.BeforeHandDraw。
using Sts2Solver.Simulation.Combat;
namespace Sts2Solver.Content.Powers;

[ContentId("MYTHIC_FORM_POWER")]
public sealed class MythicFormPower : FoolBuff
{
    public override IReadOnlyList<string> GeneratedCardPools => [CardPools.Tarot];
    public override void BeforeHandDraw(ref Exec x, Listener self)
    {
        if (self.Owner != Limits.PlayerOwner) return;
        int count = x.B.Powers[self.Index].Amount;
        Span<Card> selected = stackalloc Card[1];
        for (int i = 0; i < count && !x.NeedsChoice; i++)
        {
            int chosen = Kernel.SampleCardPool(ref x.B, x.R, CardPools.Tarot, 1, false,
                RngStream.CombatCardSelection, selected);
            if (chosen == 0) continue;
            Kernel.AddGeneratedCard(ref x, selected[0], Pile.Hand);
        }
    }
}
