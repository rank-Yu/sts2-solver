using Sts2Solver.Ai.Combat;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver.Golden;

internal static class RepeatChoiceContracts
{
    internal static void Run()
    {
        SearchCase test = GoldenFixtures.Search("qf-seance-soul");
        Battle root = test.Battles[0];
        CheckFirstReplay(root, test.Rules);
        Card strike = Piles.At(ref root, Pile.Draw, 0);
        while (root.DrawCount < 12)
            Piles.Append(ref root, Pile.Draw, strike);
        root.Cards[0].ReplayCount = 2;
        Verify(root, test.Rules, PlayerAction.PlayCard(0, Limits.NoOwner));

        // Play the same three transformations through the selected-skill loop instead.
        root.Cards[0].ReplayCount = 0;
        SearchCase skills = GoldenFixtures.Search("lr-b-decisions");
        root.Stars = skills.Battles[0].Stars;
        Card decisions = Enumerable.Range(0, skills.Battles[0].HandCount)
            .Select(i => skills.Battles[0].Cards[i])
            .First(c => Registry.Card(c.Id).NativeId == "DECISIONS_DECISIONS" && c.Upgrade == 1);
        test.Rules.CardTable[decisions.Id] = skills.Rules.CardTable[decisions.Id];
        Piles.Append(ref root, Pile.Hand, decisions);
        PlayerAction play = PlayerAction.PlayCard(1, Limits.NoOwner);
        Battle draft = root;
        if (Kernel.Step(ref draft, play, test.Rules, out var skill) != StepResult.NeedsChoice
            || skill.Effect != ChoiceEffect.AutoPlayRepeated || skill.Options[0] != 0)
            throw new InvalidDataException("没有进入选择降灵的重复出牌。");
        Verify(root, test.Rules, play.WithChoice(1));
    }

    // Transforming either of two identical Souls leaves the same pile for Glam's second play.
    private static void CheckFirstReplay(Battle root, Rules rules)
    {
        PlayerAction play = PlayerAction.PlayCard(0, Limits.NoOwner);
        Battle transformed = root;
        if (Kernel.Step(ref transformed, play.WithChoice(1), rules, out _) != StepResult.Completed
            || !Registry.TryEnchantment("GLAM", out ushort glam))
            throw new InvalidDataException("未能准备华彩降灵。");
        Card soul = Enumerable.Range(0, transformed.DrawCount)
            .Select(i => Piles.At(ref transformed, Pile.Draw, i))
            .First(c => Registry.Card(c.Id).NativeId == "SOUL");
        for (int i = 0; i < root.DrawCount; i++)
            Piles.At(ref root, Pile.Draw, i) = soul;
        root.Cards[0].EnchantmentId = checked((byte)(glam + 1));
        RepeatCheckpoint checkpoint = new();
        for (int i = 0; i < 2; i++)
        {
            Battle state = root;
            checkpoint.Begin(verifying: i == 1);
            if (Kernel.Step(ref state, play.WithChoice(1UL << i), rules, out _, out _, out _, out _, checkpoint)
                != StepResult.NeedsChoice || !checkpoint.Observed || (i == 1 && !checkpoint.Matches))
                throw new InvalidDataException("华彩第一次变牌后的等价路径未汇合。");
        }
    }

    private static void Verify(Battle root, Rules rules, PlayerAction start)
    {
        RepeatCheckpoint checkpoint = new();
        PlayerAction first = start.WithChoice(1).WithChoice(2);
        PlayerAction equivalent = start.WithChoice(2).WithChoice(1);
        PlayerAction different = start.WithChoice(1).WithChoice(1);
        ChoiceRequest Observe(PlayerAction action, bool verify)
        {
            Battle state = root;
            checkpoint.Begin(verify);
            if (Kernel.Step(ref state, action, rules, out var request, out _, out _, out _, checkpoint)
                != StepResult.NeedsChoice || !checkpoint.Observed)
                throw new InvalidDataException("未捕获第三次选牌的重放边界。");
            return request;
        }
        var request = Observe(first, false);
        Observe(different, true);
        if (checkpoint.Matches)
            throw new InvalidDataException("不同的变牌位置被合并。");
        Observe(equivalent, true);
        if (!checkpoint.Matches)
            throw new InvalidDataException("相同的重放后续状态没有汇合。");
        for (int i = 0; i < request.OptionCount; i++)
        {
            Battle a = root, b = root;
            if (Kernel.Step(ref a, first.WithChoice(1UL << i), rules, out _) != StepResult.Completed
                || Kernel.Step(ref b, equivalent.WithChoice(1UL << i), rules, out _) != StepResult.Completed
                || !Fingerprint.Equal(in a, in b))
                throw new InvalidDataException("汇合后继续选牌得到不同终态。");
        }
    }
}
