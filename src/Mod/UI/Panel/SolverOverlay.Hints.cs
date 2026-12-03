// Theft controls adapted from CombatSolver src/UI/SolverOverlay.cs at 5c773caa
// (MIT License, Copyright (c) 2026 Torch1230 and contributors).
using Godot;
using Sts2Solver.Import;

namespace Sts2Solver;

internal sealed partial class SolverOverlay
{
    private PanelContainer? _theftNotice;
    private Label? _theftNoticeLabel;
    private Button? _theftNoticeButton;
    private bool _theftApplicable;

    private Control CreateTheftNotice()
    {
        _theftApplicable = false;
        _theftNotice = new PanelContainer
        {
            Name = "TheftNotice",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Pass,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 44),
        };
        _theftNotice.AddThemeStyleboxOverride("panel", CreateNoticeBox());
        HBoxContainer row = new()
        {
            MouseFilter = Control.MouseFilterEnum.Pass,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        row.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Md);
        _theftNoticeLabel = SolverUiTokens.CreateLabel(string.Empty, SolverUiTokens.Type.Body,
            SolverUiTokens.Palette.TextPrimary);
        _theftNoticeLabel.Name = "TheftNoticeText";
        _theftNoticeLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _theftNoticeLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(_theftNoticeLabel);
        _theftNoticeButton = SolverUiTokens.CreateButton(string.Empty, SolverButtonStyle.Secondary);
        _theftNoticeButton.Name = "TheftNoticeButton";
        _theftNoticeButton.CustomMinimumSize = new Vector2(80, SolverUiTokens.Size.ButtonHeight);
        _theftNoticeButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _theftNoticeButton.Pressed += ToggleTheftPolicy;
        row.AddChild(_theftNoticeButton);
        _theftNotice.AddChild(row);
        return _theftNotice;
    }

    /// <summary>Shows the theft bar in fights with a thief; the backend resets the policy every combat.</summary>
    private void ApplyTheftNotice(StrategyUiSnapshot strategy)
    {
        _theftApplicable = strategy.TheftApplicable;
        if (_theftApplicable && _theftNoticeLabel != null && _theftNoticeButton != null)
        {
            (string text, string button) = strategy.TheftPolicy switch
            {
                "preserve_resources" => (SolverText.Get("ui.thief_in_this_fight_recover_stolen_cards_and_gold"),
                    SolverText.Get("ui.let_escape")),
                "let_escape" => (SolverText.Get("ui.thief_in_this_fight_let_it_escape_with_stolen_cards"),
                    SolverText.Get("ui.recover")),
                _ => throw new InvalidDataException($"未知的盗贼策略码：{strategy.TheftPolicy ?? "null"}"),
            };
            _theftNoticeLabel.Text = text;
            _theftNoticeButton.Text = button;
        }
        ApplyNoticeVisibility();
    }

    private void ToggleTheftPolicy()
    {
        SearchTheftPolicy next = _lastSnapshot?.Strategy.TheftPolicy == "let_escape"
            ? SearchTheftPolicy.PreserveResources
            : SearchTheftPolicy.LetEscape;
        bool accepted = CombatUiCommands.Instance.SetTheftPolicy(next);
        ModLog.Info($"[Sts2Solver] UI_ACTION action=theft_policy policy={next} accepted={accepted}");
    }

    /// <summary>The settings page takes the panel body; notices about the route wait until it closes.</summary>
    private void ApplyNoticeVisibility()
    {
        bool settingsShown = _settingsVisible && !_collapsed;
        bool visible = _theftApplicable && !settingsShown;
        if (_theftNotice != null && _theftNotice.Visible != visible)
        {
            _theftNotice.Visible = visible;
            QueueLayout();
        }
    }

    private static StyleBoxFlat CreateNoticeBox()
        => SolverUiTokens.CreateBox(
            SolverUiTokens.Palette.SurfaceRaised,
            SolverUiTokens.Palette.BorderSubtle,
            SolverUiTokens.Radius.Small,
            SolverUiTokens.Spacing.Md,
            SolverUiTokens.Spacing.Xxs);
}
