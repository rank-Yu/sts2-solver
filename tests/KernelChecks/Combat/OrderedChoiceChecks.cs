using Sts2Solver.Ai.Combat;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver.KernelChecks;

internal static class OrderedChoiceChecks
{
    internal static void Run()
    {
        ChoiceRequest request = new() { OptionCount = 4, MinCount = 2, MaxCount = 2, OrderMatters = true };
        Span<ulong> masks = stackalloc ulong[32];
        Span<ulong> ranks = stackalloc ulong[32];
        int count = ChoiceEnumerator.Enumerate(request, masks);
        count = ChoiceEnumerator.AddOrders(request, masks, count, ranks, out int canonical);
        HashSet<(int, int)> orders = [];
        Span<int> decoded = stackalloc int[64];
        for (int i = 0; i < count; i++)
        {
            int[] expected = Enumerable.Range(0, 4).Where(HasBit(masks[i])).ToArray();
            if (i < canonical)
                orders.Add((expected[0], expected[1]));
            else
            {
                int size = OrderedCardChoice.Decode(request, ranks[i - canonical], decoded);
                if (size != 2 || decoded[0] != expected[1] || decoded[1] != expected[0])
                    throw new InvalidDataException("有序点击与选牌集合不符。");
                orders.Add((decoded[0], decoded[1]));
            }
        }
        if (orders.Count != 12 || ChoiceEnumerator.CountWithOrder(request, 100) != 12)
            throw new InvalidDataException("四选二应覆盖十二个合法点击序列。");

        request.OptionCount = 64;
        request.MinCount = 0;
        request.MaxCount = 4;
        int[] picks = [63, 0, 44, 7];
        if (!OrderedCardChoice.TryEncode(request, picks, out ulong value)
            || OrderedCardChoice.Decode(request, value, decoded) != picks.Length
            || !decoded[..4].SequenceEqual(picks))
            throw new InvalidDataException("64 项可选列表的顺序没有保留。");
        PlayerAction action = PlayerAction.EndTurn().WithChoice(3).WithChoice(value, ordered: true);
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        GoldenData.WriteAction(writer, action);
        stream.Position = 0;
        using BinaryReader reader = new(stream);
        PlayerAction replay = GoldenData.ReadAction(reader);
        if (replay.ChoiceCount != 2 || replay.IsOrdered(0) || !replay.IsOrdered(1)
            || replay.Choices[0] != 3 || replay.Choices[1] != value)
            throw new InvalidDataException("动作编解码没有保留混合选择。");
    }

    private static Func<int, bool> HasBit(ulong mask) => i => (mask & (1UL << i)) != 0;
}
