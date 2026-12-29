using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    internal const int TimelineTicksPerRound = BattleBuffInstance.TimelineTicksPerRound;
    private const double ActionGaugeThreshold = 100d;
    private const int DefaultBattleExperienceTeam = 1;
    private static readonly GrowTemplateDefinition EmptyGrowTemplate = new()
    {
        Id = CharacterExperienceProgression.DefaultGrowTemplateId,
        Name = CharacterExperienceProgression.DefaultGrowTemplateId,
    };

    private readonly BattleDamageCalculator _damageCalculator;
    private readonly BattleDamageResolver _damageResolver;
    private readonly BattleBuffResolver _battleBuffResolver;
    private readonly BattleEffectExecutor _effectExecutor;
    private readonly BattleSkillExecutor _skillExecutor;
    private readonly BattleGrowthResolver _growthResolver;
    private readonly BattleRecoveryResolver _recoveryResolver;
    private readonly BattleHookExecutor _hookExecutor;
    private readonly BattleHookRunner _hookRunner;
    private readonly LegendSkillResolver _legendSkillResolver;
    private readonly Func<string, IReadOnlyList<LegendSkillDefinition>> _legendSkillsProvider;
    private readonly IRandomService _random;
    private readonly Func<string, BuffDefinition?>? _tryBuffResolver;
    private readonly Func<string, BuffDefinition>? _rawBuffResolver;
    private readonly Func<string, CharacterDefinition?>? _characterResolver;
    private int _summonSerial;

    public BattleEngine(
        BattleDamageCalculator? damageCalculator = null,
        BattleHookExecutor? hookExecutor = null,
        IRandomService? random = null,
        Func<string, BuffDefinition>? buffResolver = null,
        LegendSkillResolver? legendSkillResolver = null,
        Func<string, IReadOnlyList<LegendSkillDefinition>>? legendSkillsProvider = null,
        Func<SkillInstance, int>? skillMaxLevelResolver = null,
        Func<CharacterInstance, GrowTemplateDefinition>? characterGrowTemplateResolver = null,
        Func<CharacterInstance, int>? characterMaxLevelResolver = null,
        Func<BattleUnit, bool>? battleExperienceEligibilityResolver = null,
        Func<string, BuffDefinition?>? tryBuffResolver = null,
        Func<string, CharacterDefinition?>? characterResolver = null)
    {
        _damageCalculator = damageCalculator ?? new BattleDamageCalculator();
        _damageResolver = new BattleDamageResolver(this);
        _effectExecutor = new BattleEffectExecutor(this);
        _skillExecutor = new BattleSkillExecutor(this, _effectExecutor);
        _hookExecutor = hookExecutor ?? new BattleHookExecutor();
        _hookExecutor.EffectExecutor = _effectExecutor;
        _legendSkillResolver = legendSkillResolver ?? new LegendSkillResolver();
        _legendSkillsProvider = legendSkillsProvider ?? EmptyLegendSkillProvider;
        _random = random ?? SharedRandomService.Instance;
        _tryBuffResolver = tryBuffResolver;
        _rawBuffResolver = buffResolver;
        _characterResolver = characterResolver;
        _hookRunner = new BattleHookRunner(this, _hookExecutor, _random);
        _battleBuffResolver = new BattleBuffResolver(
            (state, timing, unit, configure) => TriggerHooks(state, timing, unit, configure),
            _random,
            buffResolver ?? MissingBuffResolver);
        _growthResolver = new BattleGrowthResolver(
            skillMaxLevelResolver ?? DefaultSkillMaxLevelResolver,
            characterGrowTemplateResolver ?? DefaultCharacterGrowTemplateResolver,
            characterMaxLevelResolver ?? DefaultCharacterMaxLevelResolver,
            battleExperienceEligibilityResolver ?? DefaultBattleExperienceEligibilityResolver);
        _recoveryResolver = new BattleRecoveryResolver(
            (state, timing, unit, configure) => TriggerHooks(state, timing, unit, configure));
    }

    internal BattleRecoveryResolver RecoveryResolver => _recoveryResolver;

    internal BattleBuffResolver BuffResolver => _battleBuffResolver;

    private static BattleCommandFailureReason? ValidateActingUnit(
        BattleState state,
        string unitId,
        bool requireMainActionAvailable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        if (state.CurrentAction is null)
        {
            return BattleCommandFailureReason.NoUnitActing;
        }

        if (!string.Equals(state.CurrentAction.ActingUnitId, unitId, StringComparison.Ordinal))
        {
            return BattleCommandFailureReason.WrongActingUnit;
        }

        if (requireMainActionAvailable && state.CurrentAction.HasCommittedMainAction)
        {
            return BattleCommandFailureReason.MainActionCommitted;
        }

        return null;
    }

    private void EndActionCore(BattleState state, BattleUnit unit, bool committedMainAction)
    {
        var context = state.CurrentAction;
        if (context is null || context.ActingUnitId != unit.Id)
        {
            throw new InvalidOperationException($"Unit '{unit.Id}' is not acting.");
        }

        context.HasCommittedMainAction = committedMainAction;
        TriggerHooks(state, HookTiming.AfterActionEnd, unit);
        unit.ActionGauge = Math.Max(0, unit.ActionGauge - ActionGaugeThreshold);
        state.CurrentAction = null;

        AddMessage(state, new BattleFact(BattleFactKind.ActionEnded, unit.Id));
    }

    private static void UpdateFacingByMovement(BattleUnit unit, IReadOnlyList<GridPosition> path)
    {
        if (path.Count == 0)
        {
            return;
        }

        UpdateFacingByTarget(unit, path[^1]);
    }

    private static void UpdateFacingByTarget(BattleUnit unit, GridPosition target)
    {
        if (target.X < unit.Position.X)
        {
            unit.Facing = BattleFacing.Left;
        }
        else if (target.X > unit.Position.X)
        {
            unit.Facing = BattleFacing.Right;
        }
    }

    internal static void AddMessage(BattleState state, BattleMessage message) => state.AddMessage(message);

    internal IRandomService RandomService => _random;

    internal BuffDefinition? TryResolveBuff(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId)) return null;
        if (_tryBuffResolver is not null) return _tryBuffResolver(buffId);
        if (_rawBuffResolver is null) return null;
        try { return _rawBuffResolver(buffId); }
        catch (KeyNotFoundException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    internal BattleUnit? TrySummonLuaUnit(BattleState state, string roleKey, GridPosition position, int team)
    {
        if (_characterResolver is null || string.IsNullOrWhiteSpace(roleKey)) return null;
        var spawnPosition = FindNearestSummonPosition(state, position);
        if (spawnPosition is null) return null;
        var def = _characterResolver(roleKey);
        if (def is null) return null;
        var id = $"lua_summon_{++_summonSerial}_{def.Id}";
        var instance = CharacterMapper.CreateInitial(id, def, new EquipmentInstanceFactory());
        var unit = new BattleUnit(id, instance, team, spawnPosition.Value);
        return state.TryAddUnit(unit) ? unit : null;
    }

    internal static GridPosition? FindNearestSummonPosition(BattleState state, GridPosition origin, string? ignoreUnitId = null)
    {
        if (state.Grid.IsWalkable(origin) && !state.IsOccupied(origin, ignoreUnitId))
        {
            return origin;
        }

        var maxRadius = state.Grid.Width + state.Grid.Height;
        for (var radius = 1; radius <= maxRadius; radius++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                var dyAbs = radius - Math.Abs(dx);
                var candidate1 = new GridPosition(origin.X + dx, origin.Y + dyAbs);
                if (state.Grid.IsWalkable(candidate1) && !state.IsOccupied(candidate1, ignoreUnitId))
                {
                    return candidate1;
                }
                if (dyAbs != 0)
                {
                    var candidate2 = new GridPosition(origin.X + dx, origin.Y - dyAbs);
                    if (state.Grid.IsWalkable(candidate2) && !state.IsOccupied(candidate2, ignoreUnitId))
                    {
                        return candidate2;
                    }
                }
            }
        }

        return null;
    }

    private sealed class SharedRandomService : IRandomService
    {
        public static SharedRandomService Instance { get; } = new();

        public double NextDouble() => System.Random.Shared.NextDouble();

        public int Next(int minInclusive, int maxExclusive) => System.Random.Shared.Next(minInclusive, maxExclusive);
    }

    private static BuffDefinition MissingBuffResolver(string buffId) =>
        throw new InvalidOperationException($"Battle engine cannot resolve buff '{buffId}'.");

    private static IReadOnlyList<LegendSkillDefinition> EmptyLegendSkillProvider(string startSkillId) => [];

    private static GrowTemplateDefinition DefaultCharacterGrowTemplateResolver(CharacterInstance _) => EmptyGrowTemplate;

    private static int DefaultCharacterMaxLevelResolver(CharacterInstance _) => CharacterLevelProgression.DefaultMaxLevel;

    private static bool DefaultBattleExperienceEligibilityResolver(BattleUnit unit) => unit.Team == DefaultBattleExperienceTeam;

    private static int DefaultSkillMaxLevelResolver(SkillInstance skill) =>
        skill switch
        {
            FormSkillInstance formSkill => DefaultSkillMaxLevelResolver(formSkill.Parent),
            LegendSkillInstance legendSkill => DefaultSkillMaxLevelResolver(legendSkill.Parent),
            ExternalSkillInstance or InternalSkillInstance => SkillExperienceProgression.DefaultMaxLevel,
            _ => skill.Level,
        };
}
