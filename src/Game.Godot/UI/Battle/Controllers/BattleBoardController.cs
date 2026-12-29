using Game.Core.Battle;
using Game.Presentation.Battle;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleBoardController(
    BattleBoardView board,
    BattlePresenter presenter,
    int playerTeam,
    Func<BattleState?> stateProvider,
    Func<IReadOnlyDictionary<GridPosition, int>> reachablePositionsProvider)
{
    private const int ClassicCellWidth = 144;
    private const int ClassicCellHeight = 144;
    private const int ClassicCellGap = 6;
    private static readonly Vector2 ClassicBoardOffset = new(237f, 242f);
    private const int ExpandedCellGap = 4;
    private const int ExpandedMaxBoardWidth = 1760;
    private const int ExpandedMaxBoardHeight = 680;
    private const float ViewportDesignWidth = 1920f;
    private const float ExpandedBoardTopY = 172f;
    private static readonly Color DefaultCellColor = new(0.2f, 0.2f, 0.2f, 0.2f);
    private static readonly Color MoveColor = new(0.2f, 0.6f, 1f, 0.35f);
    private static readonly Color ActingColor = new(1f, 1f, 0.2f, 0.5f);
    private static readonly Color PlayerColor = new(0.2f, 1f, 0.2f, 0.25f);
    private static readonly Color EnemyColor = new(1f, 0.2f, 0.2f, 0.25f);
    private static readonly Color TargetColor = new(1f, 0.95f, 0.55f, 0.8f);
    private static readonly Color PossibleImpactColor = new(0.2f, 0.2f, 0.2f, 0.5f);
    private static readonly Color ActualImpactColor = new(1f, 0.3f, 0.2f, 1f);
    public void Commit(BattleInteractionState interaction)
    {
        var state = stateProvider();
        if (state is null) return;

        var layout = ResolveBoardLayout(state.Grid.Width, state.Grid.Height);
        board.ConfigureLayout(
            state.Grid.Width,
            state.Grid.Height,
            layout.CellWidth,
            layout.CellHeight,
            layout.CellGap,
            layout.BoardPosition,
            layout.UnitScale);
        RefreshUnits(state);
        RenderInteraction(interaction);
    }

    public void RenderInteraction(BattleInteractionState interaction)
    {
        var state = stateProvider();
        if (state is null) return;
        board.RequireTwoTapActivation = Game.IsMobilePlatform &&
            interaction.Kind == BattleFlowStateKind.SelectingSkillTarget;
        var layout = ResolveBoardLayout(state.Grid.Width, state.Grid.Height);
        var highlights = ResolveHighlights(state, interaction);
        var cells = presenter.CreateCells(state, board.PresentedUnitPositions)
            .Select(cell => new BattleBoardCellVisual(
                cell.Position,
                cell.Label,
                ResolveCellColor(cell, highlights),
                CanClick(cell.Position, highlights),
                HasOverlay(cell, highlights)))
            .ToArray();
        board.Position = layout.BoardPosition;
        board.RenderGrid(
            state.Grid.Width,
            state.Grid.Height,
            layout.CellWidth,
            layout.CellHeight,
            layout.CellGap,
            cells,
            layout.UnitScale);
    }

    private static BoardLayout ResolveBoardLayout(int gridWidth, int gridHeight)
    {
        if (gridWidth <= 11 && gridHeight <= 4)
        {
            return new BoardLayout(
                ClassicCellWidth,
                ClassicCellHeight,
                ClassicCellGap,
                ClassicBoardOffset,
                1f);
        }

        var cellWidth = Math.Clamp(
            (ExpandedMaxBoardWidth - Math.Max(0, gridWidth - 1) * ExpandedCellGap) / Math.Max(1, gridWidth),
            36,
            ClassicCellWidth);
        var cellHeight = Math.Clamp(
            (ExpandedMaxBoardHeight - Math.Max(0, gridHeight - 1) * ExpandedCellGap) / Math.Max(1, gridHeight),
            36,
            ClassicCellHeight);
        var totalWidth = gridWidth * cellWidth + Math.Max(0, gridWidth - 1) * ExpandedCellGap;
        var totalHeight = gridHeight * cellHeight + Math.Max(0, gridHeight - 1) * ExpandedCellGap;
        var offsetX = (ViewportDesignWidth - totalWidth) * 0.5f;
        var offsetY = ExpandedBoardTopY + Math.Max(0f, (ExpandedMaxBoardHeight - totalHeight) * 0.5f);
        var unitScale = Math.Clamp(Math.Min(cellWidth, cellHeight) / (float)ClassicCellWidth * 1.18f, 0.50f, 1f);
        return new BoardLayout(
            cellWidth,
            cellHeight,
            ExpandedCellGap,
            new Vector2(offsetX, offsetY),
            unitScale);
    }

    private readonly record struct BoardLayout(
        int CellWidth,
        int CellHeight,
        int CellGap,
        Vector2 BoardPosition,
        float UnitScale);

    private void RefreshUnits(BattleState state)
    {
        var actingUnitId = state.CurrentAction?.ActingUnitId;
        board.RenderUnits(state.Units.Select(unit => new BattleBoardUnitVisual(
            unit.Id,
            unit.Character.Name,
            unit.Position,
            unit.Facing,
            (!string.IsNullOrWhiteSpace(unit.OverrideAnimation)
                ? AssetResolver.LoadCombatantAnimation(unit.OverrideAnimation)
                : null) ?? AssetResolver.LoadCombatantAnimation(unit.Character),
            unit.Id == actingUnitId,
            unit.IsAlive,
            unit.Team == playerTeam,
            unit.Hp,
            unit.MaxHp,
            unit.Mp,
            unit.MaxMp,
            unit.Rage,
            (int)Math.Round(unit.ActionGauge, MidpointRounding.AwayFromZero),
            AssetResolver.LoadTexture(unit.Character.Portrait),
            unit.ActiveBuffs.Select(static buff => new BattleBoardBuffVisual(
                buff.Definition.Name, buff.Definition.IsDebuff, buff.Level, buff.RemainingTurns)).ToArray(),
            unit.MaxRageLimit))
            .ToArray());
    }

    private Highlights ResolveHighlights(BattleState state, BattleInteractionState interaction)
    {
        var actingUnit = BattlePresenter.TryGetActingUnit(state);
        if (actingUnit is null) return Highlights.Empty;
        return interaction.Kind switch
        {
            BattleFlowStateKind.SelectingMove => new Highlights(
                move: reachablePositionsProvider().Keys.ToHashSet()),
            BattleFlowStateKind.SelectingSkillTarget when interaction.SelectedSkill is { } skill =>
                ResolveSkillHighlights(state, actingUnit, skill, interaction.HoveredPosition),
            BattleFlowStateKind.SelectingItemTarget => new Highlights(items: ResolveItemTargets(state, actingUnit)),
            _ => Highlights.Empty,
        };
    }

    private static Highlights ResolveSkillHighlights(
        BattleState state,
        BattleUnit unit,
        SkillInstance skill,
        GridPosition? hoveredPosition)
    {
        var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill, state.RuleSettings.EnableWanqianLuaCombatHooks);
        var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill);
        var targets = BattleSkillTargeting.EnumerateCastTargets(
            unit.Position,
            castSize,
            skill.CanCastAtSelf,
            state.Grid);
        var possible = targets.SelectMany(target => BattleEngine.GetImpactPositions(
                unit.Position, target, skill.ImpactType, impactSize).Where(state.Grid.Contains))
            .ToHashSet();
        var actual = hoveredPosition is { } hovered && targets.Contains(hovered)
            ? BattleEngine.GetImpactPositions(unit.Position, hovered, skill.ImpactType, impactSize)
                .Where(state.Grid.Contains).ToHashSet()
            : [];
        return new Highlights(skill: targets, possible: possible, actual: actual);
    }

    private static IReadOnlySet<GridPosition> ResolveItemTargets(BattleState state, BattleUnit unit) =>
        !unit.HasTrait(TraitId.CanUseItemOnAlly)
            ? new HashSet<GridPosition> { unit.Position }
            : state.Units.Where(candidate => candidate.IsAlive && candidate.Team == unit.Team &&
                    candidate.Position.ManhattanDistanceTo(unit.Position) <= 2)
                .Select(static candidate => candidate.Position).ToHashSet();

    private static bool CanClick(GridPosition position, Highlights value) =>
        value.Move.Contains(position) || value.Skill.Contains(position) || value.Items.Contains(position);

    private static Color ResolveCellColor(BattleCellView cell, Highlights value)
    {
        if (value.Actual.Contains(cell.Position)) return ActualImpactColor;
        if (value.Skill.Contains(cell.Position)) return TargetColor;
        if (cell.IsActing) return ActingColor;
        if (value.Move.Contains(cell.Position)) return MoveColor;
        if (value.Items.Contains(cell.Position)) return TargetColor;
        if (cell.HasUnit) return cell.IsPlayerUnit ? PlayerColor : EnemyColor;
        return value.Possible.Contains(cell.Position) ? PossibleImpactColor : DefaultCellColor;
    }

    private static bool HasOverlay(BattleCellView cell, Highlights value) =>
        cell.HasUnit || cell.IsActing || value.Move.Contains(cell.Position) || value.Items.Contains(cell.Position) ||
        value.Skill.Contains(cell.Position) || value.Possible.Contains(cell.Position) || value.Actual.Contains(cell.Position);

    private sealed record Highlights(
        IReadOnlySet<GridPosition>? move = null,
        IReadOnlySet<GridPosition>? skill = null,
        IReadOnlySet<GridPosition>? possible = null,
        IReadOnlySet<GridPosition>? actual = null,
        IReadOnlySet<GridPosition>? items = null)
    {
        public static Highlights Empty { get; } = new();
        public IReadOnlySet<GridPosition> Move { get; } = move ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Skill { get; } = skill ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Possible { get; } = possible ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Actual { get; } = actual ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Items { get; } = items ?? new HashSet<GridPosition>();
    }
}
