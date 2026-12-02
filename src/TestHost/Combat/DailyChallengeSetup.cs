using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace Sts2Solver.TestHost;

internal static class DailyChallengeSetup
{
    internal static List<ModifierModel> Modifiers(GameMode mode, CharacterModel character, string seed)
    {
        if (mode != GameMode.Daily)
            return [];
        Rng rng = new(StringHelper.GetDeterministicHashCode(seed));
        var modifiers = ModifierModel.Pick2Good1Bad(rng, [character]).ToList();
        TestHostLog.Trace("daily.modifiers " + string.Join(",", modifiers.Select(m => m.Id.Entry)));
        return modifiers;
    }
}
