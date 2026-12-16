// Main-thread controller for the combat panel. It ports the interaction state machine of
// CombatSolver src/Runtime/SolverController.cs and SolverControllerSessions.cs at 5c773caa
// (MIT License, Copyright (c) 2026 Torch1230 and contributors). Search execution, action
// deployment and reconciliation stay in Sts2Solver's SearchSession, ActionDeployer and
// BattleReconciler; this type only owns the session flags, commands and events.
using Sts2Solver.Ai.Combat;
using Sts2Solver.Ai.Combat.Policy;
using Sts2Solver.Autoplay;
using Sts2Solver.Import;
using Sts2Solver.Simulation.Combat;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;

namespace Sts2Solver;

internal static partial class CombatSessionController
{
    private static readonly List<CombatPilotSearchEntry> SearchLog = [];
    private static readonly List<CombatPilotDeviationEntry> DeviationLog = [];
    private static readonly List<CombatPilotFailureEntry> FailureLog = [];
    private static readonly List<string> PotionsUsed = [];

    private static CombatState? _state;
    private static Player? _player;
    private static Rules? _rules;
    private static LiveCombatTracker? _tracker;
    private static CombatDisplayNames? _names;
    private static CancellationTokenSource _combatCancellation = new();
    private static CancellationTokenSource? _turnSchedule;
    private static CombatSearchSession? _search;
    private static CombatDeploymentSession? _deployment;
    private static CombatControllerResult? _latestResult;
    // Display only: the continuation a driven setup page handed to the turn start. The panel keeps
    // its route rows while RunTurnStartedAsync waits for the game to settle and until the turn
    // reuses (or rejects) the route. Deployment, search and button rules never read it.
    private static CombatControllerResult? _handedOffContinuation;
    private static CombatControllerResult? _deploymentResult;
    private static CombatControllerResult? _continuationSource;
    private static CombatSearchContinuation? _searchContinuation;
    private static CombatStateStamp? _latestStamp;
    private static CompleteProjectionBaseline? _pendingCompleteBaseline;
    /// <summary>The auto-search switch (persisted setting): search at each player turn start.</summary>
    private static bool _autoSearch = true;
    private static bool _autoExecute;

    /// <summary>
    /// 执行本场战斗 is running: every turn is reused or searched and then executed until the combat
    /// ends, one of the run's pauses stops it or the player stops it. Per combat, never persisted.
    /// </summary>
    private static bool _runCombat;

    /// <summary>
    /// The run stopped itself with a pause (projected death, deviation, failure). The panel shows the
    /// pause; the next 执行本场战斗 press confirms the current turn (<see cref="_playerConfirmedTurn"/>).
    /// </summary>
    private static bool _runPaused;
    private static int _potionHistoryAtStart;

    /// <summary>
    /// The player turn that started a search or reused/activated a route. The panel's search stage
    /// compares it with the current turn: not searched yet, or searched (stopped or finished).
    /// </summary>
    private static int? _searchedTurn;

    /// <summary>
    /// The player turn whose route the player confirmed by pressing 执行本场战斗 after one of the run's
    /// pauses. That turn skips the before-deployment and live end-turn pause checks it was paused by;
    /// later turns are checked as usual.
    /// </summary>
    private static int? _playerConfirmedTurn;

    /// <summary>
    /// This combat already paused the run because no surviving route was found. Running again keeps it
    /// set, so later far-death routes run; only a death on the turn about to run pauses again.
    /// </summary>
    private static bool _noSurvivalPauseUsed;

    /// <summary>Whether the next deployment may still pause for a route that dies on a later turn.</summary>
    private static bool NoSurvivalPauseAvailable
    {
        get
        {
            if (_noSurvivalPauseUsed)
                return false;
#if STS2_SOLVER_TESTING
            // A test build started without the test directory behaves like the production build.
            return !ModEntry.TestMode || CombatControllerTestHooks.EnableNoSurvivalPause;
#else
            return true;
#endif
        }
    }
    private static bool _automaticSearchPaused;
    private static int? _automaticSearchPausedTurn;
    private static int? _lastSolverDeployedTurn;
    private static int? _lastTurnSupersededBySetup;
    private static int? _autoTurnStartTurn;
    private static int? _continuationSetupTurn;
#if STS2_SOLVER_TESTING
    /// <summary>
    /// The first failure that has not been followed by a successful search. Panel mode switches
    /// clear the visible error state, but a whole-combat test must still fail instead of waiting
    /// for its timeout when the controller can no longer recover on its own.
    /// </summary>
    private static string? _unrecoveredFailureForTest;

    internal static int ContinuationReuseSuccessesForTest { get; private set; }
    internal static int ContinuationReuseMissesForTest { get; private set; }
    internal static string? ContinuationReuseMissDetailForTest { get; private set; }
#endif
    private static string? _pauseCode;
    private static string? _pauseReason;
    private static int? _pausePlannedHpLost;
    private static int? _pauseLiveHpLost;
    private static bool _pausePlayerDead;
    private static string? _errorCode;
    private static string? _errorDetail;
    private static string? _importErrorCode;
    private static string? _importErrorDetail;
    private static string? _rejectCode;
    private static CombatUiPhase _phase = CombatUiPhase.Idle;
    private static bool _combatActive;
    private static bool _trackerSeeded;
    private static int _combatGeneration;
    private static int _nextSearchGeneration;
    private static int _currentActionIndex;
    private static int _completedActions;
    private static bool _actionRunning;
    private static int _searches;
    private static int _reusedTurns;
    private static int _deviations;
    private static int _deploymentFailures;
    private static int _consecutiveFailures;
    private static int? _consecutiveFailureTurn;
    private static long _combatStartedAt;
    private static long _searchStartedAt;
    private static int _searchThreads = 1;
    private static SearchPerformanceTier _searchTier = SearchPerformanceTier.Medium;
    private static SearchPerformanceProfile _searchProfile = SearchPerformanceProfile.For(SearchPerformanceTier.Medium);
    private static SearchMemberRunUi[] _memberRuns = [];
    private static SearchUiSnapshot? _finishedSearch;
    private static SearchProgressSnapshot? _lastProgress;

    /// <summary>
    /// The route preview the panel shows while searching. Once a winning preview is shown, a later
    /// preview replaces it only when it ranks at least as well by the search's own route ordering
    /// (<see cref="BeamSolver.CompareRouteKeys"/>: potions priced in HP, relic goals, death saves);
    /// before that the panel follows the running member.
    /// </summary>
    private static SearchRoutePreview? _displayRoute;
    private static SearchCurrentTurnPreview? _displayCurrentTurn;

    /// <summary>Nodes expanded by cancelled searches this combat; they are not in <see cref="SearchLog"/>.</summary>
    private static long _cancelledWorldlines;

    /// <summary>The latest search-ledger peak this combat, kept between searches for the memory bar.</summary>
    private static long _lastSearchMemoryPeakBytes;
    private static int _lastCandidateVersion;
    private static int _activeMemberRun = -1;
    private static int _activeMemberWidth;
    private static long _activeMemberStartedAt;
    private static long _lastProgressPublishAt;
    private static string? _testRoot;
    private static CombatPilotResult? _lastCompletedForTesting;
    private static PumpObservation _pumpObservation;
    private static bool _pumpObserved;
    private static CombatState? _pendingTurnStartedState;
    private static SearchTheftPolicy? _theftPolicy;
    private static CombatControllerResult? _turnSetupResult;

#if STS2_SOLVER_TESTING
    internal static Func<SearchPolicy, Player, SearchPolicy>? SearchPolicyOverrideForTest { get; set; }

    /// <summary>The last compiled request, for controller scenarios that assert policy plumbing.</summary>
    internal static SearchCase? LastSearchCaseForTest { get; private set; }

    /// <summary>The last accepted route, for controller scenarios that assert potion use.</summary>
    internal static PlayerAction[] LastSearchRouteForTest { get; private set; } = [];

    /// <summary>How the last resumed request merged its stop-time route; null when it did not resume.</summary>
    internal static SearchResumeMerge? LastResumeMergeForTest { get; private set; }

    /// <summary>Request section that differed when the exact continuation check restarted a search.</summary>
    internal static string? LastContinuationMismatchForTest { get; private set; }
#endif

    private sealed record CompleteProjectionBaseline(
        int StartTurnNumber,
        int ProjectedBattleHpLost,
        string StateDifference);

    private readonly record struct PumpObservation(
        bool Playable,
        bool ActionsIdle,
        int Turn,
        CombatSide? Side,
        PlayerTurnPhase? Phase,
        bool TurnSetupPage,
        bool TurnSetupPlan,
        bool TurnSetupDriving);

    internal static bool HasActiveSearch => _search != null;

    internal static bool HasActiveCombat => _combatActive && _state != null;

    internal static int SearchCountForTest => _searches;

    internal static bool HasActiveDeployment => _deployment != null;

    internal static bool CombatRunActive => _runCombat;

    internal static bool AutomaticSearchPaused => _automaticSearchPaused;

    internal static bool IsPaused => _phase == CombatUiPhase.Paused;

#if STS2_SOLVER_TESTING
    /// <summary>
    /// Test-only: a failure or a stopped automation that leaves the controller unable to advance
    /// the combat, with the reason the whole-combat test must report instead of waiting forever.
    /// Paused combats are excluded because the caller stops on <see cref="IsPaused"/> first and
    /// classifies expected pauses such as <c>death_turn</c> from the completed result.
    /// </summary>
    internal static string? NonProgressingReasonForTest
    {
        get
        {
            if (_unrecoveredFailureForTest is { } unrecovered)
                return $"controller_failed {unrecovered}";
            if (_phase == CombatUiPhase.Failed)
                return $"controller_failed code={_errorCode ?? "unknown"} {_errorDetail}".TrimEnd();
            if (_automaticSearchPaused && !IsBusy
                && _phase is CombatUiPhase.WaitingTurn or CombatUiPhase.Idle)
            {
                return $"controller_stopped code={_pauseCode ?? "unknown"} {_pauseReason}"
                    .TrimEnd();
            }
            return null;
        }
    }

    private static void RecordUnrecoveredFailureForTest(string code, string? detail)
        => _unrecoveredFailureForTest = $"code={code} {detail}".TrimEnd();

    private static void ClearUnrecoveredFailureForTest()
        => _unrecoveredFailureForTest = null;
#endif

    internal static bool IsBusy => _search != null || _deployment != null
        || PlayerTurnSetupRuntime.IsBusy;

    internal static CancellationToken CombatToken => _combatCancellation.Token;

    /// <summary>This controller's single-player combat is live as the game's current combat.</summary>
    private static bool TurnSetupCapable
        => _combatActive
            && _state != null
            && _player != null
            && _rules != null
            && _tracker != null
            && !IsMultiplayerSession
            && CombatManager.Instance.IsInProgress
            && ReferenceEquals(CombatManager.Instance.DebugOnlyGetState(), _state);

    /// <summary>
    /// How this turn's setup page is handled. Auto search or 执行本场战斗 takes it over. With
    /// CombatSolver also loaded only 执行本场战斗 takes it over: CombatSolver replaces the same
    /// setup task while its automatic calculation is on, so auto search alone searches the page
    /// without replacing that task; the player picks, or presses execute to have this Mod pick. A
    /// search the player stopped this turn handles nothing.
    /// </summary>
    internal static TurnSetupHandling TurnSetupHandlingNow
    {
        get
        {
            if (!TurnSetupCapable || _automaticSearchPaused && _automaticSearchPausedTurn == CurrentTurn())
                return TurnSetupHandling.None;
            if (TurnSetupTakeoverMode)
                return TurnSetupHandling.Takeover;
            return _autoSearch ? TurnSetupHandling.SearchOnly : TurnSetupHandling.None;
        }
    }

    /// <summary>
    /// The takeover gate without the current-turn stop flag: the EndTurn selector release asks
    /// whether the next turn's page could be taken over.
    /// </summary>
    internal static bool NextTurnSetupTakeoverAllowed => TurnSetupCapable && TurnSetupTakeoverMode;

    private static bool TurnSetupTakeoverMode
        => ModEntry.CombatSolverLoaded ? _runCombat : _autoSearch || _runCombat;

    /// <summary>A deployment is blocking only while it still owns the play phase.</summary>
    private static bool HasBlockingDeployment
        => _deployment is { SupersededByTurnSetup: false };

    /// <summary>
    /// The previous turn's EndTurn action from the deployment that is still waiting for its
    /// boundary. Its <c>Before</c> is the last verified prediction boundary and its choices are the
    /// old route's turn-start selections.
    /// </summary>
    internal static bool TryGetVerifiedEndTurn(int turn, out Battle before, out PlayerAction action)
    {
        if (_deploymentResult?.Plan.EndTurnAction(turn) is { } endTurn)
        {
            before = endTurn.Before;
            action = endTurn.Action;
            return true;
        }
        before = default;
        action = default;
        return false;
    }

    /// <summary>
    /// The next turn's setup page was taken over while the previous turn's EndTurn deployment was
    /// still waiting for the boundary. The old route's EndTurn prediction is superseded, not a
    /// deviation; the setup result owns the turn from here.
    /// </summary>
    internal static void OnTurnSetupIntercepted(int turn)
    {
        if (_deployment is not { SupersededByTurnSetup: false } deployment
            || deployment.Turn + 1 != turn)
        {
            return;
        }
        deployment.SupersededByTurnSetup = true;
        _lastTurnSupersededBySetup = deployment.Turn;
#if STS2_SOLVER_TESTING
        SetupSupersededDeploymentCount++;
#endif
        ModLog.Info(
            $"[Sts2Solver] CONTROLLER_TURN_SETUP_SUPERSEDES_DEPLOYMENT turn={turn} " +
            $"deployment_turn={deployment.Turn}");
    }

    internal static CombatPilotResult CapturePilotResultForTest() => BuildPilotResult();

    internal static bool AutoSearchEnabled => _autoSearch;

    internal static CombatPilotResult? LastCompletedResultForTesting
        => Volatile.Read(ref _lastCompletedForTesting);

    internal static bool IsMultiplayerSession
#if STS2_SOLVER_TESTING
        => ForceMultiplayerForTest
            || RunManager.Instance.IsInProgress && RunManager.Instance.NetService.Type.IsMultiplayer();
#else
        => RunManager.Instance.IsInProgress && RunManager.Instance.NetService.Type.IsMultiplayer();
#endif

#if STS2_SOLVER_TESTING
    internal static bool ForceMultiplayerForTest { get; set; }

    internal static bool HoldAutoSearchForTest { get; set; }

    /// <summary>Deployments whose EndTurn boundary was taken over by the next turn's setup page.</summary>
    internal static int SetupSupersededDeploymentCount { get; private set; }

    internal static void ResetSetupTestState()
    {
        SetupSupersededDeploymentCount = 0;
    }

    internal static void ResumeAutoSearchForTest(bool runCombat = false)
    {
        HoldAutoSearchForTest = false;
        if (_combatActive && _state != null)
        {
            if (runCombat)
            {
                _runCombat = CanRunCombat();
                PublishSnapshot();
            }
            OnTurnStarted(_state);
        }
    }

    /// <summary>
    /// Test-only: recompile the frozen rules and tracker after the host injected cards/powers into
    /// a live turn-one Play state. Production imports happen before any injection.
    /// </summary>
    internal static void RefreshImportForTest()
    {
        RequireMainThread();
        if (!_combatActive || _state == null || _player == null
            || _state.RunState is not RunState runState)
        {
            throw new InvalidOperationException("刷新导入时没有可用的战斗状态。");
        }
        _tracker?.Detach(_state);
        _rules = RulesCompiler.Compile(_state, _player, runState);
        _tracker = new LiveCombatTracker(_state, static () => PlayerTurnSetupRuntime.NextTurnChoicesPause);
#if STS2_SOLVER_TESTING
        ClearUnrecoveredFailureForTest();
#endif
        _trackerSeeded = false;
        _names = null;
        _importErrorCode = null;
        _importErrorDetail = null;
        _errorCode = null;
        _errorDetail = null;
        _phase = CombatUiPhase.WaitingTurn;
        PublishSnapshot();
        ModLog.Info($"[Sts2Solver] CONTROLLER_IMPORT_REFRESH_FOR_TEST turn={CurrentTurn()}");
    }
#endif

    internal static bool TryGetTurnSetupContext(out CombatState? state, out Rules? rules,
        out LiveCombatTracker? tracker)
    {
        state = _state;
        rules = _rules;
        tracker = _tracker;
        return _combatActive && state != null && _player != null && rules != null && tracker != null;
    }

    internal static void NotifyTurnSetupChanged()
    {
        RequireMainThread();
        PublishSnapshot();
    }

    internal static void OnTurnSetupCompleted()
    {
        if (_pendingTurnStartedState is { } state)
        {
            _pendingTurnStartedState = null;
            OnTurnStarted(state);
        }
    }

    internal static void OnTurnSetupDriveStarted()
    {
        _phase = CombatUiPhase.WaitingTurn;
        PublishSnapshot();
        ModLog.Info($"[Sts2Solver] CONTROLLER_TURN_SETUP_DRIVE turn={CurrentTurn()}");
    }

    internal static void OnTurnSetupDriveStopped()
    {
        _automaticSearchPaused = true;
        _automaticSearchPausedTurn = CurrentTurn();
        _pauseCode = "stopped";
        _pauseReason = "stopped_by_user";
        _phase = CombatUiPhase.WaitingTurn;
        PublishSnapshot();
    }

    private static bool ShouldAutomaticallySearchNextTurn => _runCombat || _autoSearch;

    internal static void Initialize()
    {
        SolverSettingsData settings = SolverSettings.Current;
        _autoSearch = settings.Automation.AutoSearch;
        _autoExecute = settings.Automation.AutoExecute;
        SearchSession.ConfigureProgress(true, 200);
        ModLog.Info(
            $"[Sts2Solver] CONTROLLER_PROGRESS_CONFIG subscribed={SearchSession.ProgressSubscribed} " +
            $"auto_search={_autoSearch}");
    }

    internal static void SetTestRoot(string root)
    {
        _testRoot = root;
    }

    internal static void BeginCombat(CombatState? state)
    {
        RequireMainThread();
        NativeChoiceHandoff.CancelForSceneExit();
        PlayerTurnSetupRuntime.Reset("begin_combat");
        CancellationTokenSource previousCombat = _combatCancellation;
        CancelTurnSchedule();
        CancelSearch();
        CancelDeployment();
        previousCombat.Cancel();
        previousCombat.Dispose();
        _combatCancellation = new CancellationTokenSource();
        _state = state;
        _player = state == null ? null : LocalContext.GetMe(state);
        _rules = null;
        _tracker = null;
        _names = null;
        _search = null;
        _deployment = null;
        _latestResult = null;
        _handedOffContinuation = null;
        _deploymentResult = null;
        _continuationSource = null;
        _searchContinuation = null;
        _latestStamp = null;
        _pendingCompleteBaseline = null;
        _runPaused = false;
        _playerConfirmedTurn = null;
        _noSurvivalPauseUsed = false;
        _searchedTurn = null;
        _pumpObserved = false;
        ResetRouteProgress();
        if (_player != null)
            WatchRouteActions();
        _pendingTurnStartedState = null;
        _theftPolicy = state != null && SearchPolicyCapture.IsTheftApplicable(state)
            ? SearchTheftPolicy.PreserveResources
            : null;
        ReconcilePersistedPotionDirectives();
        _automaticSearchPaused = false;
        _automaticSearchPausedTurn = null;
        _lastSolverDeployedTurn = null;
        _lastTurnSupersededBySetup = null;
        _autoTurnStartTurn = null;
        _continuationSetupTurn = null;
#if STS2_SOLVER_TESTING
        ContinuationReuseSuccessesForTest = 0;
        ContinuationReuseMissesForTest = 0;
        ContinuationReuseMissDetailForTest = null;
        LastResumeMergeForTest = null;
        LastContinuationMismatchForTest = null;
#endif
        _pauseCode = null;
        _pauseReason = null;
        _pausePlannedHpLost = null;
        _pauseLiveHpLost = null;
        _pausePlayerDead = false;
        _errorCode = null;
        _errorDetail = null;
        _importErrorCode = null;
        _importErrorDetail = null;
        _rejectCode = null;
        _finishedSearch = null;
#if STS2_SOLVER_TESTING
        ClearUnrecoveredFailureForTest();
#endif
        _lastProgress = null;
        _lastProgressPublishAt = 0;
        _lastCandidateVersion = 0;
        _currentActionIndex = 0;
        _completedActions = 0;
        _actionRunning = false;
        _searches = 0;
        _reusedTurns = 0;
        _deviations = 0;
        _deploymentFailures = 0;
        _consecutiveFailures = 0;
        _consecutiveFailureTurn = null;
        _memberRuns = [];
        _cancelledWorldlines = 0;
        _lastSearchMemoryPeakBytes = 0;
        SearchLog.Clear();
        DeviationLog.Clear();
        FailureLog.Clear();
        PotionsUsed.Clear();
        _lastCompletedForTesting = null;
        _combatStartedAt = Environment.TickCount64;
        SolverSettingsData settings = SolverSettings.Current;
        _autoSearch = settings.Automation.AutoSearch;
        _autoExecute = settings.Automation.AutoExecute;
        _runCombat = false;
        _runPaused = false;
        _searchedTurn = null;
        _combatActive = state != null;
        _trackerSeeded = false;
        _combatGeneration++;
        _phase = state == null ? CombatUiPhase.Idle : CombatUiPhase.WaitingTurn;
        if (state == null)
        {
            PublishSnapshot();
            return;
        }
        if (state.Players.Count == 1 && _player != null)
            CombatLogRecorder.BeginCombat(state, _player);
        CompileCombatRules(state);
        PublishSnapshot();
        ModLog.Info(
            $"[Sts2Solver] CONTROLLER_BEGIN combat={state.GetHashCode()} players={state.Players.Count} " +
            $"auto_search={_autoSearch} run={_runCombat} " +
            $"multiplayer={IsMultiplayerSession} error={_errorCode ?? "-"}");
    }

    /// <summary>
    /// Refreshes the frozen rules and tracker after <c>Hook.BeforeCombatStart</c> and
    /// <c>Hook.BeforeCombatStartLate</c> have finished (DelicateFrond, PetrifiedToad,
    /// TeaOfDiscourtesy, GalvanicPower, VitalSparkPower). <see cref="BeginCombat"/> runs in the
    /// prefix of <c>BeforeCombatStart</c>, before those hooks populate potion slots and cards.
    /// </summary>
    internal static void OnCombatBegan(CombatState state)
    {
        RequireMainThread();
        if (!_combatActive || !ReferenceEquals(_state, state))
            return;
        ReconcilePersistedPotionDirectives();
        CompileCombatRules(state);
        if (_importErrorCode == null && _phase == CombatUiPhase.Failed)
            _phase = CombatUiPhase.WaitingTurn;
        PublishSnapshot();
    }

    private static void CompileCombatRules(CombatState state)
    {
        _tracker?.Detach(state);
        _rules = null;
        _tracker = null;
        _trackerSeeded = false;
        _names = null;
        _importErrorCode = null;
        _importErrorDetail = null;
        _errorCode = null;
        _errorDetail = null;
        if (state.Players.Count == 1 && state.RunState is RunState runState && _player != null)
        {
            try
            {
                _rules = RulesCompiler.Compile(state, _player, runState);
                _tracker = new LiveCombatTracker(state, static () => PlayerTurnSetupRuntime.NextTurnChoicesPause);
            }
            catch (UnsupportedImportException error)
            {
                _errorCode = "import_failed";
                _errorDetail = $"reason={error.Reason} {error.Detail}";
                _importErrorCode = _errorCode;
                _importErrorDetail = _errorDetail;
            }
            catch (UnsupportedException error)
            {
                _errorCode = "import_unsupported";
                _errorDetail = error.Message;
                _importErrorCode = _errorCode;
                _importErrorDetail = _errorDetail;
            }
            catch (CapacityException error)
            {
                _errorCode = "import_capacity";
                _errorDetail = $"region={error.Region} {error.Message}";
                _importErrorCode = _errorCode;
                _importErrorDetail = _errorDetail;
            }
            catch (InvalidDataException error)
            {
                _errorCode = "invalid_data";
                _errorDetail = error.Message;
                _importErrorCode = _errorCode;
                _importErrorDetail = _errorDetail;
            }
            catch (InvalidOperationException error)
            {
                _errorCode = "invalid_operation";
                _errorDetail = error.Message;
                _importErrorCode = _errorCode;
                _importErrorDetail = _errorDetail;
            }
            if (_importErrorCode != null)
                _phase = CombatUiPhase.Failed;
        }
#if STS2_SOLVER_TESTING
        if (CombatControllerTestHooks.RunCombatFromStartForTest)
            _runCombat = CanRunCombat();
#endif
        _potionHistoryAtStart = CombatManager.Instance.History.Entries.OfType<PotionUsedEntry>().Count();
    }

    internal static async Task<bool> CancelAndWaitAsync(NGame host, string reason,
        int timeoutMilliseconds)
    {
        PlayerTurnSetupRuntime.Reset(reason);
        CancelTurnSchedule();
        CancelSearch();
        CancelDeployment();
        InvalidateSearchContinuation(reason);
        _phase = _combatActive ? CombatUiPhase.WaitingTurn : CombatUiPhase.Idle;
        PublishSnapshot();
        long deadline = Environment.TickCount64 + timeoutMilliseconds;
        while (IsBusy || SearchSession.IsRunning)
        {
            if (Environment.TickCount64 >= deadline)
            {
                ModLog.Error($"[Sts2Solver] CONTROLLER_CANCEL_TIMEOUT reason={reason}");
                return false;
            }
            await CombatFrameWaiter.NextFrameAsync(host);
        }
        return true;
    }

    /// <summary>
    /// Stops automatic play when a solver callback or Harmony patch failed while the game was
    /// executing it. The guard has already logged the original failure; this method only publishes
    /// the pause and never lets a controller-side exception escape back to the native caller.
    /// </summary>
    internal static void OnNativeCallbackFailure(string callback, string detail)
    {
        if (!_combatActive)
            return;
        int turn = _state == null
            ? 0
            : LocalContext.GetMe(_state)?.PlayerCombatState?.TurnNumber ?? 0;
        _deploymentFailures++;
        PauseForTurnStop(turn, "deploy_failed",
            $"native_callback_failed: {callback}: {detail}", countDeviation: false);
    }

    /// <summary>
    /// The potions drunk so far this combat, in order (CombatSolver <c>BattleDamageTracker.PotionIdsUsedSoFar</c>
    /// at 5c773caa): the game's <see cref="PotionUsedEntry"/> history since the controller began.
    /// </summary>
    private static string[] PotionsUsedSoFar()
        => [.. CombatManager.Instance.History.Entries.OfType<PotionUsedEntry>()
            .Skip(_potionHistoryAtStart).Select(static entry => entry.Potion.Id.Entry)];

    /// <summary>
    /// The player's HP lost so far this combat, the value a live root import puts in its loss counter
    /// (CombatSolver <c>BattleDamageTracker</c> at 5c773caa reads it again for every display). A kept
    /// route shown on a later turn reads it again instead of keeping its search root's value.
    /// </summary>
    private static int BattleHpLostSoFar() => NativeHistory.HpLostSoFar(_player!.Creature);

    internal static void OnCombatEnded()
    {
        int generation = _combatGeneration;
        if (_deploymentResult is { } active)
        {
            _completedActions = active.Plan.Actions.Length;
            _currentActionIndex = active.Plan.Actions.Length;
        }
        ClearFailureState();
        _phase = CombatUiPhase.Completed;
        PublishSnapshot();
        ModLog.Info(
            $"[Sts2Solver] CONTROLLER_COMBAT_ENDED in_progress={CombatManager.Instance.IsInProgress} " +
            $"turn={CurrentTurn()} hp={_player?.Creature.CurrentHp.ToString() ?? "-"} " +
            $"enemies={_state?.Enemies.Count.ToString() ?? "-"}");
        NativeChoiceHandoff.CancelForSceneExit();
        PlayerTurnSetupRuntime.Reset("combat_ended");
        CancelTurnSchedule();
        CancelSearch();
        CancelDeployment();
        InvalidateSearchContinuation("combat_ended");
        _combatCancellation.Cancel();
        _combatActive = false;
        _runCombat = false;
        _runPaused = false;
        _playerConfirmedTurn = null;
        _noSurvivalPauseUsed = false;
        _pendingTurnStartedState = null;
        _automaticSearchPaused = false;
        _automaticSearchPausedTurn = null;
        _search = null;
        _deployment = null;
        _ = FinalizeCombatEndAsync(generation);
    }

    private static async Task FinalizeCombatEndAsync(int generation)
    {
        NGame? host = NGame.Instance;
        if (host != null)
        {
            for (int frame = 0; frame < 4; frame++)
                await CombatFrameWaiter.NextFrameAsync(host);
        }
        if (generation != _combatGeneration)
            return;
        CaptureCompletedSummary();
        _phase = CombatUiPhase.Completed;
        PublishSnapshot();
        ClearCombatState();
        _phase = CombatUiPhase.Idle;
        PublishSnapshot();
        ModLog.Info(
            $"[Sts2Solver] CONTROLLER_END searches={_searches} reused={_reusedTurns} " +
            $"deviations={_deviations} failures={_deploymentFailures} " +
            $"status={Volatile.Read(ref _lastCompletedForTesting)?.Status ?? "-"}");
    }

    private static void ClearCombatState()
    {
        _state = null;
        _player = null;
        _rules = null;
        _tracker = null;
        _names = null;
        _search = null;
        _deployment = null;
        _latestResult = null;
        _handedOffContinuation = null;
        _deploymentResult = null;
        _continuationSource = null;
        _latestStamp = null;
        _searchContinuation = null;
        _pendingCompleteBaseline = null;
        _turnSetupResult = null;
        _runPaused = false;
        _playerConfirmedTurn = null;
        _noSurvivalPauseUsed = false;
        _pumpObserved = false;
        ResetRouteProgress();
        _pendingTurnStartedState = null;
        _theftPolicy = null;
        _automaticSearchPaused = false;
        _automaticSearchPausedTurn = null;
        _lastSolverDeployedTurn = null;
        _lastTurnSupersededBySetup = null;
        _autoTurnStartTurn = null;
        _continuationSetupTurn = null;
        _runCombat = false;
        _pauseCode = null;
        _pauseReason = null;
        _pausePlannedHpLost = null;
        _pauseLiveHpLost = null;
        _pausePlayerDead = false;
        _consecutiveFailures = 0;
        _consecutiveFailureTurn = null;
        _errorCode = null;
        _errorDetail = null;
        _importErrorCode = null;
        _importErrorDetail = null;
        _rejectCode = null;
        _finishedSearch = null;
        _lastProgress = null;
        _lastProgressPublishAt = 0;
        _lastCandidateVersion = 0;
        _currentActionIndex = 0;
        _completedActions = 0;
        _actionRunning = false;
#if STS2_SOLVER_TESTING
        LastResumeMergeForTest = null;
        LastContinuationMismatchForTest = null;
#endif
    }

    internal static void Reset(string reason)
    {
        RequireMainThread();
        _combatGeneration++;
        if (_combatActive)
            CaptureCompletedSummary();
        NativeChoiceHandoff.CancelForSceneExit();
        PlayerTurnSetupRuntime.Reset(reason);
        CancelTurnSchedule();
        CancelSearch();
        CancelDeployment();
        _combatCancellation.Cancel();
        ClearCombatState();
        _combatActive = false;
        _phase = CombatUiPhase.Idle;
        PublishSnapshot();
        ModLog.Info($"[Sts2Solver] CONTROLLER_RESET reason={reason}");
    }

    internal static void OnTurnStarted(CombatState state)
    {
        RequireMainThread();
        if (!_combatActive || !ReferenceEquals(state, _state))
            return;
        if (PlayerTurnSetupRuntime.IsBusy)
        {
            // The native turn-start event can fire at the setup pause, before the page closes.
            // Keep the state and resume once the setup transaction has released the page. Do not
            // clear a setup failure here: the panel must keep showing it while the page is open.
            _pendingTurnStartedState = state;
            return;
        }
#if STS2_SOLVER_TESTING
        bool repeatedAutoTurnStart = CombatControllerTestHooks.AllowRepeatedAutoTurnStartForTest;
#else
        const bool repeatedAutoTurnStart = false;
#endif
        if (!repeatedAutoTurnStart && _autoTurnStartTurn is { } handledTurn
            && LocalContext.GetMe(state)?.PlayerCombatState is { } handledPlayerState
            && handledPlayerState.TurnNumber == handledTurn)
        {
            // TurnStarted can be delivered again for the turn whose automatic search was already
            // dispatched (native event plus pending replay). Keep the current phase and error;
            // a repeated event must not clear a failure or queue another search.
            ModLog.Info($"[Sts2Solver] CONTROLLER_TURN_START_SKIP turn={handledTurn} " +
                "reason=auto_search_already_requested");
            return;
        }
        ClearFailureState();
#if STS2_SOLVER_TESTING
        if (HoldAutoSearchForTest)
            return;
#endif
        if (IsMultiplayerSession || state.CurrentSide != CombatSide.Player)
            return;
        Player? player = LocalContext.GetMe(state);
        if (player?.PlayerCombatState is not { } playerState)
            return;
        int turn = playerState.TurnNumber;
        if (_searchContinuation is { } continuation && continuation.StartTurn != turn)
            InvalidateSearchContinuation("turn_changed");
        if (_search is { IsTurnSetup: true })
        {
            _pendingTurnStartedState = state;
            return;
        }
        if (_deployment != null)
        {
            _pendingTurnStartedState = state;
            return;
        }
        ResetConsecutiveFailures(turn);
        if (_automaticSearchPaused
            && _automaticSearchPausedTurn is { } stoppedTurn
            && stoppedTurn != turn)
        {
            _automaticSearchPaused = false;
            _automaticSearchPausedTurn = null;
            if (_pauseCode == "stopped" || IsTurnStopPause(_pauseCode))
            {
                _pauseCode = null;
                _pauseReason = null;
            }
            ModLog.Info(
                $"[Sts2Solver] CONTROLLER_AUTO_PAUSE_CLEARED stopped_turn={stoppedTurn} turn={turn}");
        }
        if (_automaticSearchPaused)
        {
            if (!IsTurnStopPause(_pauseCode))
            {
                _pauseCode = "stopped";
                _pauseReason = "stopped_by_user";
            }
            _phase = CombatUiPhase.Paused;
            PublishSnapshot();
            return;
        }
        if (TryActivateTurnSetup(turn))
            return;
        if (_search != null || _deployment != null)
            return;
        CancelTurnSchedule();
        CancellationTokenSource schedule =
            CancellationTokenSource.CreateLinkedTokenSource(_combatCancellation.Token);
        _turnSchedule = schedule;
        _ = RunTurnStartedAsync(state, turn, schedule);
    }

    private static async Task RunTurnStartedAsync(CombatState state, int turn,
        CancellationTokenSource schedule)
    {
        CancellationToken token = schedule.Token;
        try
        {
            NGame? host = NGame.Instance;
            if (host == null)
                return;
            // Native turn-start card selection keeps PlayerTurnPhase at Start while the setup
            // task awaits a player choice. The action queue can already be empty at that point,
            // so there is no frame bound here: wait until Play, or until the schedule is canceled
            // by a turn change, combat end or leaving the scene.
            int frame = 0;
            while (frame < 2 || !IsPlayable(state, turn)
                || RunManager.Instance.ActionExecutor.IsPaused)
            {
                token.ThrowIfCancellationRequested();
                if (!_combatActive
                    || !ReferenceEquals(state, _state)
                    || !CombatManager.Instance.IsInProgress)
                {
                    return;
                }
                await CombatFrameWaiter.NextFrameAsync(host);
                frame++;
            }
            await CombatFrameWaiter.SettleAsync(host,
                SolverSettings.Current.Automation.DeploymentSpeed, token);
            token.ThrowIfCancellationRequested();
            if (TryActivateTurnSetup(turn))
                return;
#if STS2_SOLVER_TESTING
            await CombatControllerTestHooks.BeforeAutoSearchAsync(state, turn, token);
#endif
            if (!_combatActive
                || IsMultiplayerSession
                || _automaticSearchPaused
                || _search != null
                || _deployment != null
                || !ReferenceEquals(state, _state)
                || !IsPlayable(state, turn))
            {
                return;
            }
            bool manualSetup = PlayerTurnSetupRuntime.LastTurnSetupManuallyMatched(turn);
            bool deployAfterSetup = PlayerTurnSetupRuntime.LastTurnSetupDeployAfterSetup(turn);
            PlayerTurnSetupRuntime.ConsumeLastTurnSetup();
            // From here the reuse below (or a search) decides what the panel shows.
            _handedOffContinuation = null;
            if (SearchAlreadyOwned(turn))
                return;
            if (_continuationSource != null
                && TryReuseContinuation(turn, deployWhenReady: deployAfterSetup,
                    out bool stoppedForDeviation, manualSetup))
            {
                LogTurnStart(turn, stoppedForDeviation ? "boundary_deviation" : "reuse");
                return;
            }
            if (!ShouldAutomaticallySearchNextTurn)
            {
                _phase = CombatUiPhase.WaitingTurn;
                PublishSnapshot();
                LogTurnStart(turn, "manual");
                return;
            }
            RequestAutoTurnStartSearch(turn);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            NativeCallbackGuard.Report("RunTurnStarted", error);
        }
        finally
        {
            if (ReferenceEquals(_turnSchedule, schedule))
            {
                _turnSchedule = null;
                _handedOffContinuation = null;
            }
            schedule.Dispose();
        }
    }

    internal static void Pump()
    {
        if (!_combatActive)
            return;
        if (_search != null)
        {
            PumpSearch(_search);
            return;
        }
        if (_deployment != null)
            return;
        PumpIdle();
    }

    /// <summary>See <see cref="_displayRoute"/>.</summary>
    private static bool DisplayAccepts(SearchRoutePreview candidate)
    {
        if (_displayRoute is not { } shown || !shown.Victory)
            return true;
        if (!candidate.Victory)
            return false;
        return BeamSolver.CompareRouteKeys(candidate.RankKey, shown.RankKey) <= 0;
    }

    /// <summary>Worldlines reviewed this combat before the next search starts.</summary>
    private static long ReviewedWorldlinesSoFar()
        => SearchLog.Sum(static entry => entry.ExpandedNodes) + _cancelledWorldlines;

    /// <summary>Counts a cancelled search's work; finished searches are counted by their log entry.</summary>
    private static void CountCancelledSearch()
        => _cancelledWorldlines += _lastProgress?.RequestExpandedNodes ?? 0;

    private static void PumpSearch(CombatSearchSession search)
    {
#if STS2_SOLVER_TESTING
        if (CombatControllerTestHooks.StopTurnSetupSearchOnStart
            && search.IsTurnSetup && !search.StopRequested)
        {
            StopSearch();
            return;
        }
#endif
        if (!ReferenceEquals(_portfolioOwner, search))
            return;
        SearchProgressSnapshot? progress = SearchSession.LatestProgress;
        if (progress == null)
            return;
        bool changed = !ReferenceEquals(progress, _lastProgress);
        _lastProgress = progress;
        if (progress.Route != null && progress.CandidateVersion > search.RenderedCandidateVersion)
            search.RenderedCandidateVersion = progress.CandidateVersion;
        SearchRoutePreview? preview = progress.BestVictoryRoute ?? progress.Route;
        if (changed && preview is { } route && DisplayAccepts(route))
        {
            _displayRoute = route;
            search.RenderedCandidateVersion = Math.Max(search.RenderedCandidateVersion,
                route.CandidateVersion);
            _displayCurrentTurn = progress.BestVictoryRoute is not null
                ? progress.BestVictoryCurrentTurn : progress.CurrentTurn;
        }
        if (progress.SearchMemoryPeakBytes > _lastSearchMemoryPeakBytes)
            _lastSearchMemoryPeakBytes = progress.SearchMemoryPeakBytes;
#if STS2_SOLVER_TESTING
        if (CombatControllerTestHooks.AutoStopOnCandidate
            && search.RenderedCandidateVersion > 0 && !search.StopRequested)
        {
            StopSearch();
        }
        if (CombatControllerTestHooks.StopAtMemberForTest is { } stopMember
            && stopMember >= 0 && progress.MemberIndex >= stopMember
            && search.RenderedCandidateVersion > 0 && !search.StopRequested)
        {
            StopSearch();
        }
#endif
        if (progress.CandidateVersion > _lastCandidateVersion)
            _lastCandidateVersion = progress.CandidateVersion;
        _activeMemberRun = progress.MemberIndex;
        _activeMemberWidth = progress.Member.Width;
        int runningExpanded = _memberRuns.Sum(static run => run.ExpandedNodes);
        if (progress.ExpandedNodes > runningExpanded)
            _activeMemberStartedAt = Math.Max(0,
                Environment.TickCount64 - Math.Max(0, progress.ElapsedMilliseconds));
        long now = Environment.TickCount64;
        if (!changed && now - _lastProgressPublishAt < 100)
            return;
        _lastProgressPublishAt = now;
        _phase = CombatUiPhase.Searching;
        PublishSnapshot();
    }

    // A card or potion awaiting a choice leaves the executor idle but remains in the player's queue.
    private static bool ActionsSettled()
        => RunManager.Instance.ActionExecutor.FinishedExecutingActions().IsCompleted
            && RunManager.Instance.ActionQueueSet.IsEmpty;

    /// <summary>
    /// Refreshes the search/execute gates while no worker is owned by the controller. The only
    /// expensive check is the live-state comparison, and it runs when the turn side, the player
    /// phase, the turn number or the action queue changes, not on every frame.
    /// </summary>
    private static void PumpIdle()
    {
        CombatSide? side = _state?.CurrentSide;
        PlayerTurnPhase? phase = _player?.PlayerCombatState?.Phase;
        int turn = CurrentTurn();
        bool playable = _state is { } state && IsPlayable(state, turn);
        bool actionsIdle = ActionsSettled();
        PumpObservation observation = new(playable, actionsIdle, turn, side, phase,
            PlayerTurnSetupRuntime.HasActivePage, _turnSetupResult != null,
            PlayerTurnSetupRuntime.IsDriving);
        bool routeChanged = RefreshRouteProgress(playable, actionsIdle, turn);
        if (_pumpObserved && observation == _pumpObservation)
        {
            if (routeChanged)
                PublishSnapshot();
            return;
        }
        _pumpObservation = observation;
        _pumpObserved = true;
        bool canStart = _search == null && _deployment == null && !SearchSession.IsRunning
            && CanSolve(out _);
        string? block = null;
        if (!canStart && _search == null && _deployment == null)
            block = CanSolve(out string reason) ? "searching" : reason;
        bool routeReady = _latestResult is { } result && CurrentRouteMatches(result);
        CombatUiSnapshot current = CombatUiStore.Snapshot;
        if (!routeChanged
            && current.CanStartSearch == canStart
            && current.SearchBlockReason == block
            && current.CurrentTurnRouteReady == routeReady)
        {
            return;
        }
        PublishSnapshot();
    }

    internal static void OnSettingsChanged()
    {
        if (!_combatActive)
            return;
        SolverSettingsData settings = SolverSettings.Current;
        if (_autoSearch != settings.Automation.AutoSearch)
            SetAutoSearch(settings.Automation.AutoSearch, persist: false);
        if (_autoExecute != settings.Automation.AutoExecute)
            SetAutoExecute(settings.Automation.AutoExecute, persist: false);
        PublishSnapshot();
    }

    private static bool IsPlayable(CombatState state, int turn)
    {
        if (!ReferenceEquals(CombatManager.Instance.DebugOnlyGetState(), state)
            || !CombatManager.Instance.IsInProgress
            || state.Players.Count != 1
            || state.CurrentSide != CombatSide.Player)
        {
            return false;
        }
        Player? player = LocalContext.GetMe(state);
        return player?.PlayerCombatState is { Phase: PlayerTurnPhase.Play } playerState
            && playerState.TurnNumber == turn;
    }

    private static void ResumePendingTurnStarted()
    {
        if (_pendingTurnStartedState is not { } state)
            return;
        _pendingTurnStartedState = null;
        if (!_combatActive || !ReferenceEquals(state, _state))
            return;
        OnTurnStarted(state);
    }

    private static void LogTurnStart(int turn, string action)
        => ModLog.Info($"[Sts2Solver] CONTROLLER_TURN_START turn={turn} action={action} auto_search={_autoSearch} run={_runCombat}");

    private static void ResetConsecutiveFailures(int turn)
    {
        if (_consecutiveFailureTurn == turn)
            return;
        _consecutiveFailureTurn = turn;
        _consecutiveFailures = 0;
    }

    private static void ClearConsecutiveFailures(int turn)
    {
        _consecutiveFailureTurn = turn;
        _consecutiveFailures = 0;
    }

    /// <summary>
    /// Clears the transient failure shown on the main panel. A new search, a turn change, a mode
    /// change and combat end all start from a clean panel.
    /// </summary>
    private static void ClearFailureState()
    {
        if (_phase != CombatUiPhase.Failed)
            return;
        _phase = _combatActive ? CombatUiPhase.WaitingTurn : CombatUiPhase.Idle;
        _errorCode = null;
        _errorDetail = null;
    }

    /// <summary>
    /// Counts one search/deployment failure in the current turn. The third consecutive failure
    /// pauses the run for this turn and prevents another automatic search.
    /// </summary>
    private static bool RecordConsecutiveFailure(int turn, string reason, string detail)
    {
        ResetConsecutiveFailures(turn);
        _consecutiveFailures++;
        FailureLog.Add(new CombatPilotFailureEntry(turn, reason, detail));
        if (!CombatFailureLimit.Reached(_consecutiveFailures))
        {
            ModLog.Warn(
                $"[Sts2Solver] CONTROLLER_FAILURE_COUNT turn={turn} count={_consecutiveFailures} " +
                $"reason={reason} {detail}");
            return false;
        }
        StopRun("pause");
        _runPaused = true;
        _continuationSource = null;
        _automaticSearchPaused = true;
        _automaticSearchPausedTurn = turn;
        _pauseCode = "repeated_failure";
        _pauseReason = $"consecutive_failures={_consecutiveFailures}";
        _phase = CombatUiPhase.Paused;
        PublishSnapshot();
        ModLog.Warn(
            $"[Sts2Solver] CONTROLLER_REPEATED_FAILURE turn={turn} count={_consecutiveFailures} " +
            $"last_reason={reason} {detail}");
        return true;
    }

    /// <summary>
    /// Whether 执行本场战斗 may run in this combat: a live single-player combat without an import
    /// error. Play phase is deliberately not part of it; execution waits for the turn-start event.
    /// </summary>
    private static bool CanRunCombat()
    {
        if (!_combatActive
            || _state == null
            || _player == null
            || _rules == null
            || _tracker == null
            || IsMultiplayerSession
            || _state.Players.Count != 1
            || _importErrorCode != null)
        {
            return false;
        }
        return CombatManager.Instance.IsInProgress
            && ReferenceEquals(CombatManager.Instance.DebugOnlyGetState(), _state);
    }

    private static bool CanSolve(out string rejection, bool allowDeployment = false)
    {
        if (!_combatActive || _state == null)
        {
            rejection = "not_in_combat";
            return false;
        }
        if (IsMultiplayerSession)
        {
            rejection = "multiplayer";
            return false;
        }
        if (!ReferenceEquals(CombatManager.Instance.DebugOnlyGetState(), _state)
            || !CombatManager.Instance.IsInProgress
            || _state.Players.Count != 1
            || _player == null
            || _rules == null
            || _tracker == null)
        {
            rejection = "not_playable";
            return false;
        }
        if (_deployment != null && !allowDeployment && !_deployment.SupersededByTurnSetup)
        {
            rejection = "executing";
            return false;
        }
        bool actionsRunning = !ActionsSettled();
#if STS2_SOLVER_TESTING
        actionsRunning |= CombatControllerTestHooks.ForceActionsRunningForTest;
#endif
        if (actionsRunning)
        {
            rejection = "actions_running";
            return false;
        }
        if (_state.CurrentSide != CombatSide.Player)
        {
            rejection = "enemy_turn";
            return false;
        }
#if STS2_SOLVER_TESTING
        if (CombatControllerTestHooks.ForceTurnStartForTest)
        {
            rejection = "turn_start";
            return false;
        }
#endif
        if (_player.PlayerCombatState is not { Phase: PlayerTurnPhase.Play })
        {
            rejection = "turn_start";
            return false;
        }
        rejection = "";
        return true;
    }

    private static int CurrentTurn()
        => _player?.PlayerCombatState?.TurnNumber ?? 0;

    /// <summary>
    /// A pause that stops the current turn and asks the player to search again: a prediction
    /// deviation or a deployment that could not be executed. These codes survive a pending
    /// turn-start event in the same turn and are cleared when the turn changes.
    /// </summary>
    internal static bool IsTurnStopPause(string? code)
        => code is "action_deviation" or "boundary_deviation" or "deployment_deviation"
            or "deploy_failed";

    /// <summary>Ends 执行本场战斗; a running action, search or setup drive is handled by the caller.</summary>
    private static void StopRun(string source)
    {
        if (_runCombat)
            ModLog.Info($"[Sts2Solver] CONTROLLER_RUN_OFF source={source} pause={_pauseCode ?? "-"}");
        _runCombat = false;
    }

    private static void CancelSearch()
    {
        CombatSearchSession? search = _search;
        _search = null;
        if (search == null)
        {
            _turnSchedule?.Cancel();
            return;
        }
        if (!search.Cancellation.IsCancellationRequested)
            search.Cancellation.Cancel();
    }

    private static void CancelDeployment()
    {
        CombatDeploymentSession? deployment = _deployment;
        _deployment = null;
        _actionRunning = false;
        if (deployment == null)
            return;
        if (!deployment.Cancellation.IsCancellationRequested)
            deployment.Cancellation.Cancel();
        deployment.Cancellation.Dispose();
    }

    private static void CancelTurnSchedule()
    {
        CancellationTokenSource? schedule = _turnSchedule;
        _turnSchedule = null;
        if (schedule == null)
            return;
        if (!schedule.IsCancellationRequested)
            schedule.Cancel();
        schedule.Dispose();
    }

    /// <summary>The profile of the next search; test scenarios can shorten the member slots.</summary>
    private static SearchPerformanceProfile CaptureSearchProfile()
    {
        SearchPerformanceProfile profile = SearchPerformanceProfile.For(_searchTier);
#if STS2_SOLVER_TESTING
        if (CombatControllerTestHooks.SearchMillisecondsPerWidthForTest is { } milliseconds)
            profile = profile with { MillisecondsPerWidth = milliseconds };
#endif
        return profile;
    }

    /// <summary>
    /// Drops the stop-continuation state. A turn change, a deployment, combat end, leaving the
    /// scene or a new search invalidates it; the panel then offers a fresh search.
    /// </summary>
    private static void InvalidateSearchContinuation(string reason)
    {
        if (_searchContinuation == null)
            return;
        _searchContinuation = null;
        ModLog.Info($"[Sts2Solver] CONTROLLER_CONTINUATION_DROPPED reason={reason} turn={CurrentTurn()}");
    }

#if STS2_SOLVER_TESTING
    /// <summary>
    /// Publishes a fresh snapshot after a scenario changed live state without an action. The real
    /// panel refreshes on the action-queue and phase observations; an injected HP change has none.
    /// </summary>
    internal static void RefreshSnapshotForTest()
    {
        RequireMainThread();
        PublishSnapshot();
    }
#endif

    /// <summary>
    /// Drops persisted potion directives whose slot no longer holds the same potion, matching
    /// CombatSolver's <c>ReconcilePersistedPotionDirectives</c>. New potions therefore default to
    /// Smart and a changed slot cannot inherit the previous potion's mode.
    /// </summary>
    private static void ReconcilePersistedPotionDirectives()
    {
        if (_player == null)
            return;
        SolverPotionSettings potions = SolverSettings.Current.Search.Potions;
        if (potions.Directives.Length == 0)
            return;
        List<(int Slot, string PotionId)> current = [];
        for (int slot = 0; slot < _player.PotionSlots.Count; slot++)
        {
            if (_player.GetPotionAtSlotIndex(slot) is { } potion)
                current.Add((slot, potion.Id.Entry));
        }
        PotionSlotDirective[] retained = SolverPotionDirectives.Reconcile(
            potions.Directives, current);
        if (retained.Length == potions.Directives.Length)
            return;
        if (!SolverSettings.Update(settings => settings with
            {
                Search = settings.Search with
                {
                    Potions = settings.Search.Potions with { Directives = retained },
                },
            }))
        {
            ModLog.Error("[Sts2Solver] CONTROLLER_POTION_DIRECTIVES_RECONCILE_FAILED");
            return;
        }
        ModLog.Info(
            $"[Sts2Solver] CONTROLLER_POTION_DIRECTIVES_RECONCILED " +
            $"previous={potions.Directives.Length} current={retained.Length}");
    }

    private static void CaptureCompletedSummary()
    {
        CombatPilotResult summary = BuildPilotResult();
        _lastCompletedForTesting = summary;
    }

    private static string? TerminalStatus()
    {
        if (_pauseCode != null && _combatActive)
            return "paused";
        if (_state == null)
            return null;
        Player? player = LocalContext.GetMe(_state);
        if (player == null)
            return null;
        bool alive = player.Creature.IsAlive;
        bool enemiesAlive = _state.Enemies.Any(static enemy => enemy.IsAlive);
        if (!alive)
            return "defeat";
        return !enemiesAlive ? "victory" : null;
    }

    private static async Task KickAutoSearchIfNeededAsync()
    {
        if (!_combatActive
            || _search != null
            || _deployment != null
            || !ShouldAutomaticallySearchNextTurn
            || _automaticSearchPaused
            || _state == null
            || _player?.PlayerCombatState is not { Phase: PlayerTurnPhase.Play } state)
        {
            return;
        }
        int turn = state.TurnNumber;
        if (!IsPlayable(_state, turn))
            return;
        NGame? host = NGame.Instance;
        if (host != null)
            await CombatFrameWaiter.NextFrameAsync(host);
        if (!IsPlayable(_state!, turn) || _search != null || _deployment != null)
            return;
#if STS2_SOLVER_TESTING
        await CombatControllerTestHooks.BeforeAutoSearchAsync(_state!, turn,
            _combatCancellation.Token);
        if (!IsPlayable(_state!, turn) || _search != null || _deployment != null)
            return;
#endif
        RequestAutoTurnStartSearch(turn);
    }

    /// <summary>
    /// Dispatches the one automatic search owned by a turn start. Native TurnStarted can arrive
    /// more than once for the same turn (the event itself plus a pending replay after a setup page
    /// or deployment releases), and the deployment fallback can race the scheduled turn-start
    /// task. Both routes come through here so a turn never issues two automatic searches.
    /// It re-checks the auto-search switch, so a search scheduled before the player turns it off is
    /// dropped when it finally runs.
    /// </summary>
    private static void RequestAutoTurnStartSearch(int turn)
    {
        if (!ShouldAutomaticallySearchNextTurn)
            return;
#if STS2_SOLVER_TESTING
        bool repeated = CombatControllerTestHooks.AllowRepeatedAutoTurnStartForTest;
#else
        const bool repeated = false;
#endif
        if (_autoTurnStartTurn == turn && !repeated)
        {
            ModLog.Info(
                $"[Sts2Solver] CONTROLLER_AUTO_TURN_START_SKIP turn={turn} reason=already_requested");
            return;
        }
        _autoTurnStartTurn = turn;
        ModLog.Info($"[Sts2Solver] CONTROLLER_AUTO_SEARCH turn={turn} run={_runCombat}");
        RequestSearch(CombatSearchReason.AutoTurnStart, deployWhenReady: false);
    }

    private static void RequireMainThread()
    {
        if (!NGame.IsMainThread())
            throw new InvalidOperationException("战斗控制状态只能在游戏主线程修改。");
    }
}
