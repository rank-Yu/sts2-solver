// Per-combat diagnostic log. Each single-player combat gets a folder under
// user://sts2solver/combat-logs holding combat.json, every search's request (SREQ), selected result
// (SRES) and member summary, the predicted and actual states of each deployment deviation, and the
// [Sts2Solver] log lines. The main thread only encodes and enqueues; one background writer owns all
// file I/O. A bounded queue applies backpressure when the disk falls behind. Golden replay-log reruns
// the searches from a combat folder.
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Debug;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;
using Sts2Solver.Ai.Combat;
using Sts2Solver.Autoplay;
using Sts2Solver.Import;
using Sts2Solver.Simulation.Combat;

namespace Sts2Solver;

internal static class CombatLogRecorder
{
    internal const string RelativeRoot = "user://sts2solver/combat-logs";
    internal const int SchemaVersion = 1;
    internal const int KeptCombats = 20;

    private readonly record struct PendingWrite(System.Action Write, long Bytes);
    private const long QueueBytes = 1L << 20;
    private const int QueueItems = 128;
    private static readonly object QueueGate = new();
    private static long _queuedBytes;
    private static int _queuedItems;
    private static bool _writerStopped;
    private static readonly Channel<PendingWrite> Queue = Channel.CreateUnbounded<PendingWrite>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private static string? _root;
    private static string? _current;
    private static int _searches;
    private static int _deviations;
    private static int _writeFailureReported;
    private static Task<DiagnosticLogExport>? _export;

    /// <summary>Searches whose request <see cref="BeginSearch"/> already saved, by the compiled case.</summary>
    private static readonly ConditionalWeakTable<SearchCase, BegunSearch> Begun = new();

    private sealed record BegunSearch(int Index, string? EncodeError);

    /// <summary>Resolves the log folder and starts the writer. Test mode passes its result folder.</summary>
    internal static void Initialize(string? rootOverride)
    {
        if (_root != null)
            return;
        _root = rootOverride ?? ProjectSettings.GlobalizePath(RelativeRoot);
        _ = Task.Run(WriteLoopAsync).ContinueWith(static writer => MegaCrit.Sts2.Core.Logging.Log.Error(
                $"[Sts2Solver] COMBAT_LOG_WRITER_STOPPED reason={writer.Exception?.GetBaseException()}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    internal static string? CurrentFolderForTest => Volatile.Read(ref _current);

    /// <summary>Opens the folder of a new single-player combat and prunes the oldest ones.</summary>
    internal static void BeginCombat(CombatState state, Player player)
    {
        if (_root is not { } root)
            return;
        string encounter = state.Encounter?.Id.Entry ?? "COMBAT";
        string folder = Path.Combine(root, $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{SafeName(encounter)}");
        RunState? run = state.RunState as RunState;
        CombatLogInfo info = new(
            SchemaVersion,
            ModEntry.Version,
            ReleaseInfoManager.Instance.ReleaseInfo?.Version,
            DateTime.UtcNow.ToString("O"),
            player.Character?.Id.Entry,
            encounter,
            state.Encounter?.RoomType.ToString(),
            run?.CurrentActIndex,
            run?.TotalFloor,
            run?.AscensionLevel,
            SolverText.Language == "eng" ? "en" : "zh");
        Volatile.Write(ref _current, folder);
        Interlocked.Exchange(ref _searches, 0);
        Interlocked.Exchange(ref _deviations, 0);
        Interlocked.Exchange(ref _writeFailureReported, 0);
        Enqueue(() =>
        {
            Directory.CreateDirectory(folder);
            WriteJson(Path.Combine(folder, "combat.json"), info);
            PruneCombats(root, folder);
        });
    }

    /// <summary>Appends one [Sts2Solver] log line to the current combat's events.log.</summary>
    internal static void AppendLine(string level, string message)
    {
        if (Volatile.Read(ref _current) is not { } folder)
            return;
        string line = $"{DateTime.UtcNow:O} {level} {message}\n";
        Enqueue(() => File.AppendAllText(Path.Combine(folder, "events.log"), line),
            512 + 2L * (line.Length + folder.Length));
    }

    /// <summary>
    /// Saves a search's request and plan as soon as it is compiled, with status <c>Running</c>. A search
    /// the game cancels before it finishes (the combat ends, the player moves on) never reaches
    /// <see cref="RecordSearch"/>; its request still replays. <see cref="RecordSearch"/> completes the
    /// same entry.
    /// </summary>
    internal static void BeginSearch(SearchCase searchCase, SearchPlan plan, bool setup, int turn,
        string reason, bool resumed, SearchPerformanceTier tier, int threads)
    {
        if (Volatile.Read(ref _current) is not { } folder)
            return;
        int index = Interlocked.Increment(ref _searches);
        byte[]? request = EncodeRequest(searchCase, index, out string? encodeError);
        Begun.AddOrUpdate(searchCase, new BegunSearch(index, encodeError));
        CombatSearchLog entry = CombatSearchLog.Started(index, setup, turn, reason, resumed, tier, threads,
            plan, encodeError);
        string stem = Path.Combine(folder, $"search-{index:D3}");
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(entry, Json);
        Enqueue(() =>
        {
            if (request != null)
                WriteCompressed(stem + ".sreq.br", request);
            File.WriteAllBytes(stem + ".json", json);
        }, 512 + (request?.LongLength ?? 0) + json.LongLength);
    }

    private static byte[]? EncodeRequest(SearchCase searchCase, int index, out string? encodeError)
    {
        encodeError = null;
        byte[]? request = null;
        try
        {
            request = SearchCodec.EncodeRequest(searchCase);
        }
        catch (InvalidDataException error)
        {
            encodeError = error.Message;
        }
        catch (InvalidOperationException error)
        {
            encodeError = error.Message;
        }
        if (encodeError != null)
            ModLog.Error($"[Sts2Solver] COMBAT_LOG_ENCODE_FAILED search={index} reason={encodeError}");
        return request;
    }

    /// <summary>Saves one finished search: its request, the selected result and the member summary.</summary>
    internal static void RecordSearch(CombatSearchRun run, bool setup, int turn, string reason, bool resumed)
    {
        if (Volatile.Read(ref _current) is not { } folder)
            return;
        int index;
        byte[]? request = null;
        string? encodeError = null;
        if (run.Case is { } begunCase && Begun.TryGetValue(begunCase, out BegunSearch? begun))
        {
            // BeginSearch already wrote the request; this completes its entry.
            Begun.Remove(begunCase);
            index = begun.Index;
            encodeError = begun.EncodeError;
        }
        else
        {
            index = Interlocked.Increment(ref _searches);
            if (run.Case is { } searchCase)
                request = EncodeRequest(searchCase, index, out encodeError);
        }
        BeamResult? beam = run.Outcome.Beam;
        byte[]? result = beam == null ? null : SearchCodec.EncodeResult(beam);
        CombatSearchLog entry = CombatSearchLog.From(run, index, setup, turn, reason, resumed, encodeError);
        string stem = Path.Combine(folder, $"search-{index:D3}");
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(entry, Json);
        Enqueue(() =>
        {
            if (request != null)
                WriteCompressed(stem + ".sreq.br", request);
            if (result != null)
                WriteCompressed(stem + ".sres.br", result);
            File.WriteAllBytes(stem + ".json", json);
        }, 512 + (request?.LongLength ?? 0) + (result?.LongLength ?? 0) + json.LongLength);
    }

    /// <summary>Saves the predicted and actual states of one deployment or boundary deviation.</summary>
    internal static void RecordDeviation(string kind, int turn, int? actionIndex,
        IReadOnlyList<string> diff, in Battle predicted, in Battle actual, Rules rules)
    {
        if (Volatile.Read(ref _current) is not { } folder)
            return;
        int index = Interlocked.Increment(ref _deviations);
        byte[] predictedBytes = BattleCodec.Encode(predicted, rules.Relics);
        byte[] actualBytes = BattleCodec.Encode(actual, rules.Relics);
        CombatDeviationLog entry = new(SchemaVersion, index, kind, turn, actionIndex,
            Volatile.Read(ref _searches), [.. diff]);
        string stem = Path.Combine(folder, $"deviation-{index:D2}");
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(entry, Json);
        Enqueue(() =>
        {
            WriteCompressed(stem + ".predicted.batl.br", predictedBytes);
            WriteCompressed(stem + ".actual.batl.br", actualBytes);
            File.WriteAllBytes(stem + ".json", json);
        }, 512 + predictedBytes.LongLength + actualBytes.LongLength + json.LongLength);
    }

    /// <summary>Called on the UI thread; the writer packages files after earlier queued writes.</summary>
    internal static Task<DiagnosticLogExport> ExportAsync()
    {
        if (_export is { IsCompleted: false })
            return _export;
        if (_root is not { } root)
            return Task.FromResult(new DiagnosticLogExport(null, SolverText.Get("ui.logging_has_not_initialized")));

        string settings = ProjectSettings.GlobalizePath(SolverSettings.RelativePath);
        string logs = ProjectSettings.GlobalizePath("user://logs");
        string exports = ProjectSettings.GlobalizePath("user://sts2solver/exports");
        TaskCompletionSource<DiagnosticLogExport> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _export = done.Task;
        string incomplete = SolverText.Get("ui.log_packaging_did_not_complete");
        Enqueue(() =>
        {
            try
            {
                done.SetResult(DiagnosticLogExporter.Write(root, settings, logs, exports));
            }
            finally
            {
                done.TrySetResult(new DiagnosticLogExport(null, incomplete));
            }
        });
        return _export;
    }

#if STS2_SOLVER_TESTING
    /// <summary>Hold the real writer to verify byte/count backpressure without losing writes.</summary>
    internal static Task<bool> CheckQueueBudgetForTest() => Task.Run(async () =>
    {
        foreach (bool byteBound in new[] { true, false })
        {
            await FlushForTest().ConfigureAwait(false);
            using ManualResetEventSlim release = new(false);
            TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int completed = 0;
            Enqueue(() => { entered.SetResult(); release.Wait(); }, byteBound ? QueueBytes : 1024);
            Task? producer = null;
            bool bounded;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                producer = Task.Run(() =>
                {
                    for (int index = 0; index < QueueItems; index++)
                        Enqueue(() => Interlocked.Increment(ref completed));
                });
                await Task.Delay(100).ConfigureAwait(false);
                lock (QueueGate)
                    bounded = !producer.IsCompleted && _queuedBytes <= QueueBytes
                        && _queuedItems <= QueueItems;
            }
            finally { release.Set(); }
            await producer!.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await FlushForTest().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (!bounded || completed != QueueItems) return false;
        }
        return true;
    });

    /// <summary>Completes once every write enqueued before the call has finished.</summary>
    internal static Task FlushForTest()
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() => done.SetResult());
        return done.Task;
    }

#endif
    private static void Enqueue(System.Action item, long bytes = 1024)
    {
        lock (QueueGate)
        {
            // A large request/result is admitted alone; its payload is already covered by the
            // request/route reservation. Ordinary queued logs use the runtime reservation.
            while (!_writerStopped && (_queuedItems >= QueueItems
                || _queuedItems > 0 && bytes > QueueBytes - _queuedBytes))
                Monitor.Wait(QueueGate);
            if (_writerStopped)
                throw new InvalidOperationException("战斗日志写入线程已停止。");
            _queuedBytes += bytes;
            _queuedItems++;
            if (!Queue.Writer.TryWrite(new PendingWrite(item, bytes)))
                throw new InvalidOperationException("战斗日志队列已关闭。");
        }
    }

    private static async Task WriteLoopAsync()
    {
        try
        {
            await foreach (PendingWrite item in Queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    item.Write();
                }
                catch (IOException error)
                {
                    ReportWriteFailure(error);
                }
                catch (UnauthorizedAccessException error)
                {
                    ReportWriteFailure(error);
                }
                finally
                {
                    lock (QueueGate)
                    {
                        _queuedBytes -= item.Bytes;
                        _queuedItems--;
                        Monitor.PulseAll(QueueGate);
                    }
                }
            }
        }
        finally
        {
            lock (QueueGate)
            {
                _writerStopped = true;
                Queue.Writer.TryComplete();
                Monitor.PulseAll(QueueGate);
            }
        }
    }

    // The game log only: ModLog would feed the failure back into events.log on the same disk.
    private static void ReportWriteFailure(Exception error)
    {
        if (Interlocked.Exchange(ref _writeFailureReported, 1) == 0)
        {
            MegaCrit.Sts2.Core.Logging.Log.Warn(
                $"[Sts2Solver] COMBAT_LOG_WRITE_FAILED kind={error.GetType().Name} reason={error.Message}");
        }
    }

    private static string[] CombatFolders(string root)
        => Directory.Exists(root)
            ? [.. Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal)]
            : [];

    private static void PruneCombats(string root, string current)
    {
        string[] combats = CombatFolders(root);
        foreach (string old in combats.Take(Math.Max(0, combats.Length - KeptCombats)))
        {
            if (old != current)
                Directory.Delete(old, recursive: true);
        }
    }

    private static void WriteCompressed(string path, byte[] bytes)
    {
        using FileStream file = new(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.None);
        using BrotliStream brotli = new(file, CompressionLevel.Optimal);
        brotli.Write(bytes);
    }

    private static void WriteJson<T>(string path, T value)
        => File.WriteAllText(path, JsonSerializer.Serialize(value, Json) + "\n");

    private static string SafeName(string text)
    {
        char[] chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(chars[i]) && chars[i] is not ('_' or '-'))
                chars[i] = '_';
        }
        return new string(chars);
    }
}

internal sealed record CombatLogInfo(int SchemaVersion, string ModVersion, string? GameVersion,
    string StartedAtUtc, string? Character, string Encounter, string? RoomType, int? ActIndex,
    int? Floor, int? Ascension, string Language);

internal sealed record CombatSearchPlanLog(int BaselineWidth, int NarrowWidth, int WideWidth,
    int OffensiveWidth, long MemoryBytes, int MillisecondsPerWidth, int NodesPerWidth,
    bool QueenStrategies, bool SetupStrategies, bool ContinuousSetupStrategies)
{
    internal static CombatSearchPlanLog From(SearchPlan plan)
        => new(plan.BaselineWidth, plan.NarrowWidth, plan.WideWidth, plan.OffensiveWidth,
            plan.MemoryBytes, plan.MillisecondsPerWidth, plan.NodesPerWidth, plan.QueenStrategies,
            plan.SetupStrategies, plan.ContinuousSetupStrategies);
}

/// <summary>
/// One portfolio member. <see cref="DeadlinePoll"/> comes from the member's own measurement: the number
/// of the deadline poll that stopped it, 0 when the deadline never expired, so the replay can stop there.
/// </summary>
internal sealed record CombatSearchMemberLog(int Width, string Evaluation, string Retention,
    string Potions, bool Ran, string? Skipped, long ElapsedMilliseconds, long ExpandedNodes,
    long? DeadlinePoll, string StopReason, bool Victory, int? HpLost, int? PotionUses, bool Adopted)
{
    internal static CombatSearchMemberLog[] From(SearchMemberResult[] members, SearchMemberRunUi[] runs)
    {
        CombatSearchMemberLog[] logs = new CombatSearchMemberLog[members.Length];
        int run = 0;
        for (int i = 0; i < members.Length; i++)
        {
            SearchMemberResult member = members[i];
            long? deadlinePoll = member.Ran && run < runs.Length ? runs[run++].DeadlineExpiredAtPoll : null;
            logs[i] = new(member.Member.Width, member.Member.Evaluation.ToString(),
                member.Member.Retention.ToString(), member.Member.Potions.ToString(), member.Ran,
                member.SkippedReason, member.ElapsedMilliseconds, member.ExpandedNodes, deadlinePoll,
                member.StopReason, member.Victory, member.HpLost, member.PotionUses, member.Adopted);
        }
        return logs;
    }
}

internal sealed record CombatSearchLog(int SchemaVersion, int Index, string Kind, int Turn,
    string Reason, bool Resumed, string Tier, int Threads, CombatSearchPlanLog? Plan, string Status,
    string Completion, int SelectedMember, long ElapsedMilliseconds, long ExpandedNodes, bool? Victory,
    double? Score, int? BestRootIndex, string[] Route, string? ErrorCode, string? ErrorDetail,
    string? EncodeError, CombatSearchMemberLog[] Members)
{
    /// <summary>The entry written when a search starts; status and completion stay <c>Running</c> until it finishes.</summary>
    internal static CombatSearchLog Started(int index, bool setup, int turn, string reason, bool resumed,
        SearchPerformanceTier tier, int threads, SearchPlan plan, string? encodeError)
        => new(CombatLogRecorder.SchemaVersion, index, setup ? "setup" : "play", turn, reason, resumed,
            tier.ToString(), threads, CombatSearchPlanLog.From(plan), "Running", "Running", -1, 0, 0,
            null, null, null, [], null, null, encodeError, []);

    internal static CombatSearchLog From(CombatSearchRun run, int index, bool setup, int turn,
        string reason, bool resumed, string? encodeError)
    {
        CombatSearchResult outcome = run.Outcome;
        BeamResult? beam = outcome.Beam;
        return new CombatSearchLog(CombatLogRecorder.SchemaVersion, index, setup ? "setup" : "play",
            turn, reason, resumed, run.Tier.ToString(), run.SearchThreads,
            run.RequestPlan is { } plan ? CombatSearchPlanLog.From(plan) : null,
            outcome.Status.ToString(), outcome.Completion.ToString(), outcome.SelectedMember,
            outcome.ElapsedMilliseconds, outcome.ExpandedNodes, beam?.BestIsVictory,
            beam != null && double.IsFinite(beam.BestScore) ? beam.BestScore : null,
            beam?.BestRootIndex,
            run.Plan is { } route ? [.. route.Actions.Select(CombatPilotAction.Describe)] : [],
            run.ErrorCode, run.ErrorDetail, encodeError,
            CombatSearchMemberLog.From(outcome.Members, run.MemberRuns));
    }
}

internal sealed record CombatDeviationLog(int SchemaVersion, int Index, string Kind, int Turn,
    int? ActionIndex, int AfterSearch, string[] Diff);
