using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Sts2Solver.Simulation.Combat;

internal enum RepeatLoop : byte { CardPlay, SelectedSkill }

/// <summary>
/// Compares live boundaries inside the outer manual play. The search replays the same base action
/// and the same selections through loop entry, so the enclosing frames and their saved locals
/// are identical. Only the loop cursor, values carried between iterations and live Exec can differ.
/// </summary>
internal sealed class RepeatCheckpoint
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly record struct Cursor(RepeatLoop Loop, int Start, int Index, int Count,
        Card Repeated, bool LeftCombat, ChoiceSourceKind OriginKind, ushort OriginId, byte OriginUpgrade, ValueProps AttackProps,
        bool AttackHasCardSource, ulong AttackSeen, ulong AttackUnblocked, int DamageDepth,
        ushort PendingDeaths, bool EnemyTurnEnd, bool TakingExtraTurn, int EffectDepth,
        ChoiceTiming Timing, byte MarkBase, bool Ordered);

    private Battle _state;
    private ExecValues _values;
    private Cursor _cursor;
    private CardStats? _stats;
    private bool _verifying;

    internal bool Observed { get; private set; }
    internal bool Matches { get; private set; }
    internal int Start => _cursor.Start;
    internal ulong Hash => Fingerprint.Hash(in _state);
    internal static long RetainedBytes => Unsafe.SizeOf<Battle>() + Unsafe.SizeOf<ExecValues>()
        + Unsafe.SizeOf<Cursor>() + 64;

    internal void Begin(bool verifying = false)
    {
        _verifying = verifying;
        Observed = false;
        Matches = false;
    }

    internal void Observe(ref Exec x, RepeatLoop loop, int start, int index, int count,
        in Card repeated, bool leftCombat = false)
    {
        if (Observed || x.ChoicesTaken <= start || x.NeedsChoice || x.SetupPause != null
            || x.SetupPreamble || x.SelectFirstOptions)
            return;
        Observed = true;
        Cursor cursor = new(loop, start, index, count, repeated, leftCombat, x.ChoiceOrigin.Kind,
            x.ChoiceOrigin.Id, x.ChoiceOrigin.Upgrade,
            x.AttackProps, x.AttackHasCardSource, x.AttackFirstResultSeen, x.AttackFirstResultUnblocked,
            x.DamageCallDepth, x.PendingEnemyDeaths, x.EnemySideTurnEndReached, x.TakingExtraTurn,
            x.EffectDepth, x.ChoiceTiming, x.TransientMarkBase, x.TookOrderedChoice);
        if (_verifying)
        {
            Matches = ReferenceEquals(_stats, x.Stats) && BytesEqual(in _cursor, in cursor)
                && Fingerprint.Equal(in _state, in x.B) && BytesEqual(in _values, x.CaptureValues());
            return;
        }
        _cursor = cursor;
        _stats = x.Stats;
        _values = x.CaptureValues();
        Battle.CopyPacked(in x.B, ref _state);
    }

    internal static bool BytesEqual<T>(in T left, in T right) where T : unmanaged =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in left, 1))
            .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in right, 1)));
}
