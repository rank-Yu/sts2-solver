using Sts2Solver.Simulation.Combat;

namespace Sts2Solver.Golden;

internal static class EidolonContracts
{
    internal static void Run()
    {
        var test = GoldenFixtures.Search("nb-j-eidolon");
        if (!Registry.TryCard("EIDOLON", out ushort eidolon)
            || !Registry.TryCard("DEFEND_NECROBINDER", out ushort defend))
            throw new InvalidDataException("幻景测试缺少卡牌定义。");

        // The inner Eidolon plays both Defends from exhaust. The outer one must find
        // those same cards in discard, even when its old slots still contain other cards.
        foreach (int copies in new[] { 1, 2 })
        {
            Battle battle = test.Battles[0];
            Card inner = Kernel.CreateCard(test.Rules, eidolon, 1);
            inner.AddKeyword(Keywords.Ethereal);
            Piles.Append(ref battle, Pile.Exhaust, inner);
            Card block = Kernel.CreateCard(test.Rules, defend);
            block.AddKeyword(Keywords.Ethereal);
            Card blocked = block;
            blocked.AddKeyword(Keywords.Unplayable);
            for (int i = 0; i < copies; i++)
            {
                Piles.Append(ref battle, Pile.Exhaust, blocked);
                Piles.Append(ref battle, Pile.Exhaust, block);
            }

            int expectedBlock = battle.Player.Block + 2 * copies * (int)test.Rules.Card(defend, 0).Vars[0];
            if (Kernel.Step(ref battle, PlayerAction.PlayCard(0, Limits.NoOwner), test.Rules, out _)
                    != StepResult.Completed
                || battle.Player.Block != expectedBlock || battle.DiscardCount != copies
                || battle.ExhaustCount != copies + 2)
                throw new InvalidDataException("嵌套幻景没有按原始顺序各打出两次防御。");
            for (int i = 0; i < copies; i++)
                if (!Piles.At(ref battle, Pile.Exhaust, i).HasKeyword(Keywords.Unplayable)
                    || Piles.At(ref battle, Pile.Discard, i).HasKeyword(Keywords.Unplayable))
                    throw new InvalidDataException("幻景打出了消耗堆中不可打出的牌。");
            for (int i = 0; i < battle.CardCount; i++)
                if (battle.Cards[i].TransientMark != 0)
                    throw new InvalidDataException("嵌套幻景结算后残留了临时标记。");
        }
    }
}
