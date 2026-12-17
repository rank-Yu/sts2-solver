using System.Runtime.CompilerServices;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver.Ai.Combat;

internal sealed partial class BeamSolver
{
    private sealed partial class ExpansionWorkspace
    {
        private struct RepeatEntry
        {
            internal uint Generation;
            internal ulong Hash;
            internal PlayerAction Representative;
            internal RoutingSignature Routing;
            internal bool HasRouting;
            internal ChoiceEffect? PrimaryEffect;
        }

        private const int RepeatSlots = 512;
        private readonly RepeatEntry[] _repeatEntries = new RepeatEntry[RepeatSlots];
        private readonly RepeatCheckpoint _repeatCheckpoint = new();
        private uint _repeatGeneration;
        private static long RepeatBytes => RepeatCheckpoint.RetainedBytes
            + RepeatSlots * Unsafe.SizeOf<RepeatEntry>() + 32;

        private void BeginRepeatAction()
        {
            if (++_repeatGeneration == 0)
            {
                Array.Clear(_repeatEntries);
                _repeatGeneration = 1;
            }
        }

        private bool HasExpandedRepeat(in Battle parent, in PlayerAction action,
            ChoiceEffect? primaryEffect, in RoutingRef routing, in ChoiceRequest request,
            out int representative)
        {
            representative = -1;
            ulong hash = _repeatCheckpoint.Hash;
            // A full probe window merely forgoes the optimization. It never drops a branch.
            for (int probe = 0; probe < 8; probe++)
            {
                int slot = ((int)hash + probe) & (RepeatSlots - 1);
                ref RepeatEntry entry = ref _repeatEntries[slot];
                if (entry.Generation != _repeatGeneration)
                {
                    representative = slot;
                    entry.Generation = _repeatGeneration;
                    entry.Hash = hash;
                    entry.Representative = action;
                    entry.Routing = routing.Value.Signature;
                    entry.HasRouting = routing.HasRouting;
                    entry.PrimaryEffect = primaryEffect;
                    return false;
                }
                if (entry.Hash != hash || entry.PrimaryEffect != primaryEffect
                    || entry.HasRouting != routing.HasRouting || (routing.HasRouting && entry.Routing != routing.Value.Signature))
                    continue;
                ref readonly PlayerAction previous = ref entry.Representative;
                if (previous.ChoiceCount != action.ChoiceCount)
                    continue;
                int start = _repeatCheckpoint.Start;
                if (((previous.OrderedChoices ^ action.OrderedChoices) & ((1 << start) - 1)) != 0
                    || !previous.Choices[..start].SequenceEqual(action.Choices[..start]))
                    continue;

                Battle.CopyPacked(in parent, ref _scratch);
                _repeatCheckpoint.Begin(verifying: true);
                StepResult step = Kernel.Step(ref _scratch, previous, _solver._rules,
                    out ChoiceRequest replayRequest, out _, out _, out _, _repeatCheckpoint);
                return step == StepResult.NeedsChoice && _repeatCheckpoint.Matches
                    && RepeatCheckpoint.BytesEqual(in request, in replayRequest);
            }
            return false;
        }
    }
}
