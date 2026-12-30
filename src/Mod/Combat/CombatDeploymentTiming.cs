// Deployment speed and inter-action wait, translated from CombatSolver src/Runtime/SolverController.cs
// (ResolveDeploymentFastMode, DeployCurrentTurn and WaitForDeploymentDelayAsync) at 5c773caa
// (MIT License, Copyright (c) 2026 Torch1230 and contributors).
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace Sts2Solver;

/// <summary>Maps the persisted deployment speed to the game's own fast-mode value.</summary>
internal static class CombatDeploymentTiming
{
    internal static FastModeType? ResolveFastMode(SolverDeploymentSpeed speed) => speed switch
    {
        SolverDeploymentSpeed.FollowGame => null,
        SolverDeploymentSpeed.Normal => FastModeType.Normal,
        SolverDeploymentSpeed.Fast => FastModeType.Fast,
        _ => throw new ArgumentOutOfRangeException(nameof(speed), speed, "未知自动出牌速度。"),
    };

    internal static FastModeType CaptureFastMode() => SaveManager.Instance.PrefsSave.FastMode;

    internal static void ApplyFastMode(FastModeType? mode)
    {
        if (mode is { } requested)
            SaveManager.Instance.PrefsSave.FastMode = requested;
    }

    internal static void RestoreFastMode(FastModeType original)
        => SaveManager.Instance.PrefsSave.FastMode = original;

    internal static bool IsSuspended(NGame host)
        => host.GetTree().Paused || NativeChoiceSurface.CombatCovered
            || RunManager.Instance.IsInProgress && RunManager.Instance.ActionExecutor.IsPaused;

    // 帧间隔属于上一帧。只累计连续可执行的帧，跳过开始等待前和从覆盖界面返回的间隔。
    internal struct ActiveClock
    {
        private bool _active;
        internal TimeSpan Elapsed { get; private set; }

        internal void Tick(NGame host)
        {
            bool active = !IsSuspended(host);
            if (_active && active)
                Elapsed += TimeSpan.FromSeconds(host.GetProcessDeltaTime());
            _active = active;
        }
    }

    internal static async Task WaitForTaskAsync(NGame host, Task task, TimeSpan timeout,
        string reason, string detail, CancellationToken token)
    {
        if (task.IsCompleted)
        {
            await task;
            return;
        }

        SceneTree tree = host.GetTree();
        using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        ActiveClock clock = new();
        void OnFrame()
        {
            clock.Tick(host);
            if (clock.Elapsed >= timeout)
                wait.Cancel();
        }

        tree.ProcessFrame += OnFrame;
        try
        {
            await task.WaitAsync(wait.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && clock.Elapsed >= timeout)
        {
            throw new DeploymentFailureException(reason, detail);
        }
        finally
        {
            tree.ProcessFrame -= OnFrame;
        }
    }

    internal static async Task WaitAsync(NGame host, double seconds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (seconds <= 0d)
            return;
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnTimeout() => completion.TrySetResult();
        using CancellationTokenRegistration registration = token.Register(
            static state => ((TaskCompletionSource)state!).TrySetCanceled(), completion);
        SceneTreeTimer timer = host.GetTree().CreateTimer(
            seconds,
            processAlways: false,
            processInPhysics: false,
            ignoreTimeScale: false);
        timer.Timeout += OnTimeout;
        try
        {
            await completion.Task;
        }
        finally
        {
            timer.Timeout -= OnTimeout;
        }
        token.ThrowIfCancellationRequested();
    }
}
