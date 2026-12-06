// Adapted from CombatSolver src/UI/SolverPotionStrategyPanel.cs at 5c773caa
// (MIT License, Copyright (c) 2026 Torch1230 and contributors).
// The empty state and the ineligible tooltip are the original ones. The page is otherwise this Mod's:
// a 用药门槛 section heading on its divider like the growth page's, the rule and (in a progression-first
// boss fight) the boss conversion under it, one row per potion (icon, "#slot name", an HP box like the
// growth page and a 禁用 check box), then a set-all heading over three equal-width presets. Rows come from StrategyUiSnapshot and every change goes through ICombatUiCommands and
// only saves for the next search.
using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Models;
using Sts2Solver.Import;

namespace Sts2Solver;

/// <summary>The strategy sidebar's potion page. Main thread only.</summary>
internal sealed partial class SolverPotionStrategyPage : VBoxContainer, ISolverSidebarPage
{
    private const float IconSize = 32f;
    private const float RowHeight = 34f;
    private const float GreyedIconAlpha = 0.45f;

    private static readonly SearchPotionThresholdPreset[] Presets =
    [
        SearchPotionThresholdPreset.Conservative,
        SearchPotionThresholdPreset.Balanced,
        SearchPotionThresholdPreset.Aggressive,
    ];

    private readonly Dictionary<SearchPotionThresholdPreset, Button> _presets = [];
    private readonly Label _rule;
    private readonly Label _bossNotice;
    private readonly VBoxContainer _rows;
    private readonly Label _status;
    private readonly List<PotionRow> _potionRows = [];
    private string? _rowsKey;

    public SolverPotionStrategyPage()
    {
        Name = "PotionStrategyPage";
        MouseFilter = MouseFilterEnum.Pass;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);

        VBoxContainer content = SolverSettingsControls.CreatePageContent("PotionContent");
        VBoxContainer thresholds = new()
        {
            Name = "PotionThresholds",
            MouseFilter = MouseFilterEnum.Pass,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        thresholds.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        HBoxContainer heading = SolverSettingsControls.CreateSectionHeading(SolverText.Get("ui.potion_thresholds"));
        heading.Name = "PotionThresholdHeading";
        thresholds.AddChild(heading);
        _rule = SolverUiTokens.CreateLabel(SolverText.Get("ui.potion_threshold_rule"),
            SolverUiTokens.Type.Caption, SolverUiTokens.Palette.TextSecondary);
        _rule.Name = "PotionThresholdRule";
        _rule.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        thresholds.AddChild(_rule);
        _bossNotice = SolverUiTokens.CreateLabel(string.Empty, SolverUiTokens.Type.Caption,
            SolverUiTokens.Palette.Warning);
        _bossNotice.Name = "PotionBossNotice";
        _bossNotice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _bossNotice.Visible = false;
        thresholds.AddChild(_bossNotice);
        _rows = new VBoxContainer
        {
            Name = "PotionRows",
            MouseFilter = MouseFilterEnum.Pass,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _rows.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        thresholds.AddChild(_rows);
        content.AddChild(thresholds);

        VBoxContainer setAll = new()
        {
            Name = "PotionThresholdSetAll",
            MouseFilter = MouseFilterEnum.Pass,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        setAll.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        setAll.AddChild(SolverSettingsControls.CreateSectionHeading(SolverText.Get("ui.set_all_potion_thresholds")));
        HBoxContainer presets = new()
        {
            Name = "PotionThresholdPresets",
            MouseFilter = MouseFilterEnum.Pass,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        presets.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        foreach (SearchPotionThresholdPreset preset in Presets)
            _presets[preset] = CreatePreset(presets, preset);
        setAll.AddChild(presets);
        content.AddChild(setAll);
        AddChild(SolverSettingsControls.CreatePageScroll(content));

        _status = SolverUiTokens.CreateLabel(string.Empty, SolverUiTokens.Type.Caption,
            SolverUiTokens.Palette.Success);
        _status.Name = "PotionStatus";
        _status.CustomMinimumSize = new Vector2(0, 20);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        AddChild(_status);
    }

    public SolverStrategyPageKind Kind => SolverStrategyPageKind.Potions;

    public string Title => SolverText.Get("strategy.potions");

    public Control Root => this;

    public void Opened()
    {
        _status.Text = string.Empty;
        Apply(CombatUiStore.Snapshot);
    }

    /// <summary>
    /// Shows the presets, the boss conversion and one row per potion; a box being edited keeps its text.
    /// A disabled potion's row is greyed and its box cannot be edited.
    /// </summary>
    public void Apply(CombatUiSnapshot snapshot)
    {
        StrategyUiSnapshot strategy = snapshot.Strategy;
        foreach ((SearchPotionThresholdPreset preset, Button button) in _presets)
            button.SetPressedNoSignal(!strategy.PotionThresholdsCustom && strategy.PotionThresholdPreset == preset);
        string boss = BossNotice(strategy);
        _bossNotice.Text = boss;
        _bossNotice.Visible = boss.Length != 0;

        PotionSlotUi[] potions = strategy.Potions;
        string key = string.Join('|', potions.Select(static potion =>
            $"{potion.Slot}:{potion.PotionId}:{potion.CanAssignPolicy}:{potion.ThresholdFixed}"));
        if (key != _rowsKey)
        {
            Rebuild(potions);
            _rowsKey = key;
        }
        for (int index = 0; index < potions.Length; index++)
            ApplyRow(_potionRows[index], potions[index]);
    }

    public bool CommitPending()
    {
        foreach (PotionRow row in _potionRows)
        {
            if (!Commit(row))
                return false;
        }
        return true;
    }

    public override void _Input(InputEvent inputEvent)
    {
        // Clicking outside the focused text box ends editing, so the game regains its keys.
        if (IsVisibleInTree()
            && inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click
            && GetViewport().GuiGetFocusOwner() is LineEdit focused
            && IsAncestorOf(focused)
            && !SolverSettingsControls.EditingArea(focused).GetGlobalRect().HasPoint(click.Position))
        {
            focused.ReleaseFocus();
        }
    }

    /// <summary>
    /// The boss line: a progression-first act boss converts the threshold for the act's healing, a
    /// progression-first final boss drinks only to win or survive; any other fight has none.
    /// </summary>
    internal static string BossNotice(StrategyUiSnapshot strategy) => strategy.BossHpRelief switch
    {
        "act_clear_heal" when strategy.ActTransitionBossHpStrategy == SearchBossHpStrategy.ProgressionFirst
            => strategy.ActNumber switch
            {
                1 => SolverText.Get("ui.potion_threshold_boss_act_1"),
                2 => SolverText.Get("ui.potion_threshold_boss_act_2"),
                _ => SolverText.Get("ui.potion_threshold_boss_act"),
            },
        "run_ending" when strategy.FinalBossHpStrategy == SearchBossHpStrategy.ProgressionFirst
            => SolverText.Get("ui.potion_threshold_boss_final"),
        _ => string.Empty,
    };

    /// <summary>The threshold box's hover text, naming the revive relic and potion in the game's language.</summary>
    internal static string ThresholdTooltip(string potionId)
        => potionId == "ENTROPIC_BREW"
            ? SolverText.Get("ui.entropic_threshold_tooltip")
            : SolverText.Format("ui.potion_threshold_tooltip",
                CombatDisplayNames.RelicTitle("LIZARD_TAIL"),
                CombatDisplayNames.PotionTitle("FAIRY_IN_A_BOTTLE"));

    /// <summary>
    /// One preset button. The three share the row equally; the lit one has an accent border and accent
    /// text on an accent-tinted fill.
    /// </summary>
    private Button CreatePreset(HBoxContainer row, SearchPotionThresholdPreset preset)
    {
        (string text, string tooltip) = preset switch
        {
            SearchPotionThresholdPreset.Conservative => ("ui.conservative", "ui.preset_conservative_tooltip"),
            SearchPotionThresholdPreset.Balanced => ("ui.balanced", "ui.preset_balanced_tooltip"),
            _ => ("ui.aggressive", "ui.preset_aggressive_tooltip"),
        };
        Button button = SolverUiTokens.CreateButton(SolverText.Get(text), SolverButtonStyle.Secondary);
        button.Name = $"Threshold{preset}";
        button.ToggleMode = true;
        button.TooltipText = SolverText.Get(tooltip);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.AddThemeColorOverride("font_color", SolverUiTokens.Palette.TextSecondary);
        button.AddThemeColorOverride("font_pressed_color", SolverUiTokens.Palette.Accent);
        button.AddThemeColorOverride("font_hover_pressed_color", SolverUiTokens.Palette.AccentHover);
        Color lit = SolverUiTokens.Palette.SurfaceRaised.Lerp(SolverUiTokens.Palette.Accent, 0.16f);
        button.AddThemeStyleboxOverride("pressed", SolverUiTokens.CreateBox(lit, SolverUiTokens.Palette.Accent,
            SolverUiTokens.Radius.Medium, SolverUiTokens.Spacing.Sm, SolverUiTokens.Spacing.Xs));
        button.AddThemeStyleboxOverride("hover_pressed", SolverUiTokens.CreateBox(lit,
            SolverUiTokens.Palette.AccentHover, SolverUiTokens.Radius.Medium, SolverUiTokens.Spacing.Sm,
            SolverUiTokens.Spacing.Xs));
        button.Pressed += () =>
        {
            bool accepted = CombatUiCommands.Instance.SetPotionThresholdPreset(preset);
            ModLog.Info(
                $"[Sts2Solver] UI_ACTION action=potion_threshold_preset preset={preset} accepted={accepted}");
            ShowSaved(accepted);
            Apply(CombatUiStore.Snapshot);
        };
        row.AddChild(button);
        return button;
    }

    private void Rebuild(PotionSlotUi[] potions)
    {
        foreach (Node child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        _potionRows.Clear();
        if (potions.Length == 0)
        {
            Label empty = SolverUiTokens.CreateLabel(SolverText.Get("ui.no_potions"),
                SolverUiTokens.Type.Body, SolverUiTokens.Palette.TextMuted);
            empty.Name = "NoPotions";
            empty.CustomMinimumSize = new Vector2(0, 32);
            _rows.AddChild(empty);
            return;
        }
        foreach (PotionSlotUi potion in potions)
            _potionRows.Add(CreateRow(potion));
    }

    private PotionRow CreateRow(PotionSlotUi potion)
    {
        HBoxContainer row = new()
        {
            Name = $"PotionRow{potion.Slot}",
            MouseFilter = MouseFilterEnum.Pass,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, RowHeight),
        };
        row.AddThemeConstantOverride("separation", SolverUiTokens.Spacing.Sm);
        TextureRect icon = new()
        {
            Name = "PotionIcon",
            Texture = PotionImage(potion.PotionId),
            CustomMinimumSize = new Vector2(IconSize, IconSize),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(icon);
        Label title = SolverUiTokens.CreateLabel(
            $"#{potion.Slot + 1} {CombatDisplayNames.PotionTitle(potion.PotionId)}",
            SolverUiTokens.Type.Body, SolverUiTokens.Palette.TextPrimary);
        title.Name = "PotionTitle";
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.AddChild(title);
        (PanelContainer box, LineEdit edit) = SolverSettingsControls.CreateHpInput();
        box.Name = "PotionThreshold";
        string tooltip = !potion.CanAssignPolicy
            ? SolverText.Get("ui.this_potion_has_no_selectable_use_policy")
            : potion.ThresholdFixed
                ? SolverText.Get("ui.potion_threshold_fixed")
                : ThresholdTooltip(potion.PotionId);
        box.TooltipText = tooltip;
        edit.TooltipText = tooltip;
        row.AddChild(box);
        CheckBox disabled = CreateDisableBox();
        disabled.TooltipText = potion.CanAssignPolicy
            ? SolverText.Get("ui.potion_disable_tooltip")
            : SolverText.Get("ui.this_potion_has_no_selectable_use_policy");
        row.AddChild(disabled);
        _rows.AddChild(row);
        PotionRow potionRow = new(potion.Slot, potion.PotionId, potion.CanAssignPolicy, potion.ThresholdFixed,
            icon, title, edit, disabled);
        disabled.Toggled += pressed => SetDisabled(potionRow, pressed);
        edit.TextSubmitted += _ => Commit(potionRow);
        edit.FocusExited += () => Commit(potionRow);
        edit.TextChanged += _ => ColorNumber(potionRow);
        return potionRow;
    }

    private static CheckBox CreateDisableBox()
    {
        CheckBox box = new()
        {
            Name = "PotionDisabled",
            Text = SolverText.Get("ui.disable"),
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        box.AddThemeFontSizeOverride("font_size", SolverUiTokens.Type.Body);
        Texture2D on = SolverUiTokens.CheckTexture(true);
        Texture2D off = SolverUiTokens.CheckTexture(false);
        box.AddThemeIconOverride("checked", on);
        box.AddThemeIconOverride("unchecked", off);
        box.AddThemeIconOverride("checked_disabled", on);
        box.AddThemeIconOverride("unchecked_disabled", off);
        box.AddThemeConstantOverride("h_separation", SolverUiTokens.Spacing.Xs);
        StyleBoxEmpty empty = new();
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus", "disabled" })
            box.AddThemeStyleboxOverride(state, empty);
        foreach (string color in new[] { "font_color", "font_hover_color", "font_pressed_color",
                     "font_hover_pressed_color", "font_focus_color" })
            box.AddThemeColorOverride(color, SolverUiTokens.Palette.TextSecondary);
        box.AddThemeColorOverride("font_disabled_color", SolverUiTokens.Palette.TextMuted);
        return box;
    }

    private static void ApplyRow(PotionRow row, PotionSlotUi potion)
    {
        bool disabled = potion.Mode == "disabled";
        row.Disabled.SetPressedNoSignal(disabled);
        row.Disabled.Disabled = !row.CanAssign;
        bool editable = row.CanAssign && !row.Fixed && !disabled;
        if (!editable && row.Edit.HasFocus())
            row.Edit.ReleaseFocus();
        row.Edit.Editable = editable;
        row.Edit.FocusMode = editable ? FocusModeEnum.All : FocusModeEnum.None;
        bool active = row.CanAssign && !disabled;
        row.Title.AddThemeColorOverride("font_color",
            active ? SolverUiTokens.Palette.TextPrimary : SolverUiTokens.Palette.TextMuted);
        row.Icon.Modulate = new Color(1f, 1f, 1f, active ? 1f : GreyedIconAlpha);
        if (!row.Edit.HasFocus())
            Show(row, row.CanAssign ? potion.Threshold.ToString(SolverText.Culture) : "—");
    }

    private void SetDisabled(PotionRow row, bool disabled)
    {
        SolverPotionMode mode = disabled ? SolverPotionMode.Disabled : SolverPotionMode.Smart;
        bool accepted = CombatUiCommands.Instance.SetPotionDirective(row.Slot, row.PotionId, mode);
        ModLog.Info(
            $"[Sts2Solver] UI_ACTION action=potion_disabled slot={row.Slot} potion={row.PotionId} " +
            $"disabled={disabled} accepted={accepted}");
        ShowSaved(accepted);
        Apply(CombatUiStore.Snapshot);
    }

    private bool Commit(PotionRow row)
    {
        if (row.Edit.Text == row.Shown || !row.Edit.Editable)
            return true;
        if (!int.TryParse(row.Edit.Text.Trim(), NumberStyles.None, SolverText.Culture, out int value)
            || value > PotionThresholds.Maximum)
        {
            row.Edit.AddThemeColorOverride("font_color", SolverUiTokens.Palette.Danger);
            SetStatus(SolverText.Format("ui.enter_an_integer_from_to",
                    PotionThresholds.Minimum, PotionThresholds.Maximum),
                SolverUiTokens.Palette.Danger);
            row.Edit.GrabFocus();
            return false;
        }
        Show(row, value.ToString(SolverText.Culture));
        bool accepted = CombatUiCommands.Instance.SetPotionThreshold(row.PotionId, value);
        ModLog.Info(
            $"[Sts2Solver] UI_ACTION action=potion_threshold potion={row.PotionId} value={value} accepted={accepted}");
        ShowSaved(accepted);
        // Rows holding the same potion type share the threshold.
        Apply(CombatUiStore.Snapshot);
        return accepted;
    }

    private void ShowSaved(bool accepted)
        => SetStatus(accepted
                ? SolverText.Get("ui.saved_applies_to_the_next_search")
                : SolverText.Get("ui.saving_failed_details_are_in_the_game_log"),
            accepted ? SolverUiTokens.Palette.Success : SolverUiTokens.Palette.Danger);

    private void SetStatus(string text, Color color)
    {
        _status.AddThemeColorOverride("font_color", color);
        _status.Text = text;
    }

    /// <summary>Displays a saved value; a box still showing it has nothing to commit.</summary>
    private static void Show(PotionRow row, string text)
    {
        row.Shown = text;
        if (row.Edit.Text != text)
        {
            row.Edit.Text = text;
            // Setting the text puts the caret at the start; typing then would go in front of the number.
            row.Edit.CaretColumn = text.Length;
        }
        ColorNumber(row);
    }

    /// <summary>Zero and boxes that cannot be edited are muted; other numbers use the primary text color.</summary>
    private static void ColorNumber(PotionRow row)
        => row.Edit.AddThemeColorOverride("font_color", !row.Edit.Editable || row.Edit.Text.Trim() == "0"
            ? SolverUiTokens.Palette.TextMuted
            : SolverUiTokens.Palette.TextPrimary);

    private static Texture2D PotionImage(string nativeId)
        => ModelDb.All.OfType<PotionModel>().FirstOrDefault(potion => potion.Id.Entry == nativeId)?.Image
            ?? throw new InvalidDataException($"找不到药水 {nativeId} 的图标。");

    private sealed class PotionRow(int slot, string potionId, bool canAssign, bool fixedThreshold,
        TextureRect icon, Label title, LineEdit edit, CheckBox disabled)
    {
        public int Slot { get; } = slot;

        public string PotionId { get; } = potionId;

        public bool CanAssign { get; } = canAssign;

        public bool Fixed { get; } = fixedThreshold;

        public TextureRect Icon { get; } = icon;

        public Label Title { get; } = title;

        public LineEdit Edit { get; } = edit;

        public CheckBox Disabled { get; } = disabled;

        public string Shown { get; set; } = string.Empty;
    }

#if STS2_SOLVER_TESTING
    internal Button PresetButtonForTest(SearchPotionThresholdPreset preset) => _presets[preset];

    internal Label RuleLabelForTest => _rule;

    internal Label BossNoticeForTest => _bossNotice;

    internal string StatusTextForTest => _status.Text;

    internal IReadOnlyList<(int Slot, string PotionId, bool CanAssign, LineEdit Edit, CheckBox Disabled, Label Title)>
        RowsForTest
        => [.. _potionRows.Select(static row => (row.Slot, row.PotionId, row.CanAssign, row.Edit, row.Disabled, row.Title))];
#endif
}
