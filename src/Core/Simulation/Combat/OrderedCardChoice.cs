using System.Numerics;

namespace Sts2Solver.Simulation.Combat;

/// <summary>Ranks an ordered draw without replacement. The length is the low mixed-radix digit.</summary>
internal static class OrderedCardChoice
{
    internal static bool TryEncode(in ChoiceRequest request, ReadOnlySpan<int> picks, out ulong value)
    {
        value = 0;
        ulong remaining = Mask(request.OptionCount);
        foreach (int pick in picks)
        {
            ulong bit = 1UL << pick;
            if ((uint)pick >= request.OptionCount || (remaining & bit) == 0)
                throw new InvalidDataException("有序选择包含无效或重复的选项。");
            uint radix = (uint)BitOperations.PopCount(remaining);
            uint digit = (uint)BitOperations.PopCount(remaining & (bit - 1));
            if (value > (ulong.MaxValue - digit) / radix)
                return false;
            value = value * radix + digit;
            remaining ^= bit;
        }
        int length = picks.Length - request.MinCount;
        uint lengths = (uint)(request.MaxCount - request.MinCount + 1);
        if ((uint)length >= lengths)
            throw new InvalidDataException("有序选择的数量超出范围。");
        if (value > (ulong.MaxValue - (uint)length) / lengths)
            return false;
        value = value * lengths + (uint)length;
        return true;
    }

    internal static int Decode(in ChoiceRequest request, ulong value, Span<int> picks)
    {
        uint lengths = (uint)(request.MaxCount - request.MinCount + 1);
        int count = request.MinCount + (int)(value % lengths);
        value /= lengths;
        for (int i = count - 1; i >= 0; i--)
        {
            uint radix = (uint)(request.OptionCount - i);
            picks[i] = (int)(value % radix);
            value /= radix;
        }
        if (value != 0)
            throw new InvalidDataException("有序选择超过可选排列数量。");
        ulong remaining = Mask(request.OptionCount);
        for (int i = 0; i < count; i++)
        {
            ulong available = remaining;
            for (int digit = 0; digit < picks[i]; digit++)
                available &= available - 1;
            picks[i] = BitOperations.TrailingZeroCount(available);
            remaining ^= 1UL << picks[i];
        }
        return count;
    }

    private static ulong Mask(int count) => count == 64 ? ulong.MaxValue : (1UL << count) - 1;
}
