using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    public BattleCommandResult<BattleActionResult> CastSkill(BattleState state, string unitId, SkillInstance skill, GridPosition target)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(skill);
        using var command = state.BeginCommand();

        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        if (!ReferenceEquals(skill.Owner, unit.Character))
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.SkillOwnerMismatch,
                command.Messages);
        }

        if (!skill.IsActive)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.SkillInactive,
                command.Messages);
        }

        var availability = EvaluateSkillAvailabilityCore(state, unit, skill);
        if (!availability.IsAvailable)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                GetSkillUnavailableReason(availability),
                command.Messages);
        }

        var mpCost = ResolveSkillMpCostExecute(state, unit, skill);
        if (unit.Mp < mpCost)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.NotEnoughMp,
                command.Messages);
        }

        Dictionary<string, int>? activeBuffLevels = null;
        if (unit.Buffs.Count > 0)
        {
            activeBuffLevels = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var activeBuff in unit.Buffs)
            {
                if (!activeBuffLevels.TryGetValue(activeBuff.Definition.Id, out var currentLevel) ||
                    activeBuff.Level > currentLevel)
                {
                    activeBuffLevels[activeBuff.Definition.Id] = activeBuff.Level;
                }
            }
        }

        if (unit.Rage < skill.RageCost)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.NotEnoughRage,
                command.Messages);
        }

        var baseCastSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill, state.RuleSettings.EnableWanqianLuaCombatHooks);
        if (!BattleSkillTargeting.CanCastAt(
            unit.Position,
            target,
            baseCastSize,
            skill.CanCastAtSelf,
            state.Grid))
        {
            var reason = unit.Position == target && !skill.CanCastAtSelf
                ? BattleCommandFailureReason.SkillCannotTargetSelf
                : BattleCommandFailureReason.TargetOutOfCastRange;
            return BattleCommandResult<BattleActionResult>.Failed(reason, command.Messages);
        }

        var resolvedSkill = _legendSkillResolver.Resolve(_legendSkillsProvider(skill.Id), skill, _random, activeBuffLevels);
        var resolvedSpecialSkill = resolvedSkill as SpecialSkillInstance;
        var skillCastInfo = BattleSkillCastInfo.Create(skill, resolvedSkill);

        if (unit.Rage < resolvedSkill.RageCost)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.NotEnoughRage,
                command.Messages);
        }

        var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, resolvedSkill);

        TriggerHooks(state, HookTiming.BeforeSkillCast, unit, context =>
        {
            context.Source = unit;
            context.Skill = resolvedSkill;
        });

        if (resolvedSpecialSkill is not null)
        {
            TryRequestSpecialSkillSpeech(state, unit, resolvedSpecialSkill);
        }

        unit.SpendMp(mpCost);
        unit.SpendRage(resolvedSkill.RageCost);
        skill.CurrentCooldown = skill.Cooldown;
        resolvedSkill.CurrentCooldown = skill.Cooldown;
        UpdateFacingByTarget(unit, target);

        var impactedPositions = ResolveImpactPositions(unit.Position, target, resolvedSkill.ImpactType, impactSize)
            .Where(state.Grid.Contains)
            .ToHashSet();
        var targets = BattleSkillTargeting.ResolveEffectiveTargets(state, unit, resolvedSkill, impactedPositions);

        var battleEvent = new BattleFact(
            BattleFactKind.SkillCast,
            unit.Id,
            detail: resolvedSkill.Id,
            skillCast: skillCastInfo);
        AddMessage(state, battleEvent);
        state.LuaCurrentSkillTarget = target;
        state.LuaExtraAttackCountInCast = 0;
        var handledLuaSpecialDamage = false;
        if (state.RuleSettings.EnableWanqianLuaCombatHooks)
        {
            var preHookPosition = unit.Position;
            var preHookUnitCount = state.Units.Count;
            ExecuteWanqianBeforeSkillAnimation(state, unit, resolvedSkill, target, targets.Count);
            if (!unit.IsAlive)
            {
                state.CurrentAction = null;
                EndActionCoreIfStillActing(state, unit);
                return BattleCommandResult<BattleActionResult>.Succeeded(
                    new BattleActionResult([], [.. impactedPositions], skillCastInfo),
                    command.Messages);
            }

            if (unit.Position != preHookPosition || state.Units.Count != preHookUnitCount)
            {
                impactedPositions = ResolveImpactPositions(unit.Position, target, resolvedSkill.ImpactType, impactSize)
                    .Where(state.Grid.Contains)
                    .ToHashSet();
                targets = BattleSkillTargeting.ResolveEffectiveTargets(state, unit, resolvedSkill, impactedPositions);
            }

            if (resolvedSpecialSkill is not null)
            {
                handledLuaSpecialDamage = ExecuteWanqianSpecialSkill(state, unit, resolvedSpecialSkill, targets, target);
            }
        }
        if (handledLuaSpecialDamage && resolvedSpecialSkill is not null)
        {
            foreach (var spTarget in targets)
            {
                ApplySkillBuffs(state, unit, spTarget, resolvedSpecialSkill.Buffs);
            }
            if (resolvedSpecialSkill.Definition.Intent == SpecialSkillIntent.Offensive)
            {
                TryGainRageFromAttack(state, unit, targets);
            }
        }
        else
        {
            _skillExecutor.Execute(
                state,
                unit,
                targets,
                BattleSkillExecutionPlanFactory.Create(resolvedSkill));
        }
        if (state.RuleSettings.EnableWanqianLuaCombatHooks)
        {
            ExecuteWanqianAfterSkillAnimation(state, unit, resolvedSkill, target, targets.Count);
        }
        state.LuaCurrentSkillTarget = null;
        TriggerHooks(state, HookTiming.AfterSkillCast, unit, context =>
        {
            context.Source = unit;
            context.Skill = resolvedSkill;
        });
        _growthResolver.ApplySkillUseGrowth(state, unit, skill);
        unit.RecordUsedSkill(skill.Id);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult(
                targets.Select(static targetUnit => targetUnit.Id).ToList(),
                impactedPositions.OrderBy(static position => position.Y).ThenBy(static position => position.X).ToList(),
                skillCastInfo),
            command.Messages);
    }

    private void EndActionCoreIfStillActing(BattleState state, BattleUnit unit)
    {
        if (state.CurrentAction?.ActingUnitId == unit.Id)
        {
            EndActionCore(state, unit, committedMainAction: true);
        }
    }

    private void TryRequestSpecialSkillSpeech(
        BattleState state,
        BattleUnit source,
        SpecialSkillInstance specialSkill)
    {
        var line = BattleSpeechRuntime.TryPickLine(specialSkill.Definition.Speech, _random);
        BattleSpeechRuntime.TryEmit(state, source, line);
    }

    private static BattleCommandFailureReason GetSkillUnavailableReason(BattleSkillAvailability availability) =>
        availability.Status switch
        {
            BattleSkillAvailabilityStatus.Cooldown => BattleCommandFailureReason.SkillOnCooldown,
            BattleSkillAvailabilityStatus.Disabled => BattleCommandFailureReason.SkillDisabled,
            BattleSkillAvailabilityStatus.NotEnoughMp => BattleCommandFailureReason.NotEnoughMp,
            BattleSkillAvailabilityStatus.NotEnoughRage => BattleCommandFailureReason.NotEnoughRage,
            _ => BattleCommandFailureReason.SkillUnavailable,
        };

    public BattleCommandResult<BattleActionResult> UseItem(
        BattleState state,
        string unitId,
        ItemDefinition item,
        string targetUnitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetUnitId);
        using var command = state.BeginCommand();

        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        var target = state.TryGetUnit(targetUnitId);
        if (target is null || !target.IsAlive)
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.InvalidItemTarget,
                command.Messages);
        }

        if (target.Id != unit.Id)
        {
            if (state.AreEnemies(unit, target))
            {
                return BattleCommandResult<BattleActionResult>.Failed(
                    BattleCommandFailureReason.ItemCannotTargetEnemy,
                    command.Messages);
            }

            if (!unit.HasTrait(TraitId.CanUseItemOnAlly))
            {
                return BattleCommandResult<BattleActionResult>.Failed(
                    BattleCommandFailureReason.ItemCannotTargetAlly,
                    command.Messages);
            }

            if (unit.Position.ManhattanDistanceTo(target.Position) > 2)
            {
                return BattleCommandResult<BattleActionResult>.Failed(
                    BattleCommandFailureReason.AllyItemTargetOutOfRange,
                    command.Messages);
            }
        }
        var useItemCooldown = IsItemCooldownEnabled(state.RuleSettings);
        if (useItemCooldown && target.ItemCooldown > 0 && !unit.HasTrait(TraitId.IgnoreItemCooldown))
        {
            return BattleCommandResult<BattleActionResult>.Failed(
                BattleCommandFailureReason.ItemOnCooldown,
                command.Messages,
                remainingTurns: target.ItemCooldown);
        }

        TriggerHooks(state, HookTiming.BeforeItemUse, unit);
        ApplyItemEffects(state, unit, target, item.UseEffects);
        if (useItemCooldown)
        {
            target.AddItemCooldown(item.Cooldown);
        }
        UpdateFacingByTarget(unit, target.Position);

        var battleEvent = new BattleFact(BattleFactKind.ItemUsed, unit.Id, detail: item.Id);
        AddMessage(state, battleEvent);
        TriggerHooks(state, HookTiming.AfterItemUse, unit);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult([target.Id], []), command.Messages);
    }

    private static bool IsItemCooldownEnabled(BattleRuleSettings ruleSettings) =>
        !ruleSettings.EnableDifficultyItemCooldownRules ||
        ruleSettings.Difficulty != GameDifficulty.Normal;

    public BattleCommandResult<BattleActionResult> Rest(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: true) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        TriggerHooks(state, HookTiming.BeforeRest, unit);

        var recovery = BattleRestCalculator.Roll(unit, _random);
        var restoredHp = _recoveryResolver.Apply(
            state,
            unit,
            unit,
            BattleRecoveryKind.Hp,
            recovery.Hp).ActualAmount;
        var restoredMp = _recoveryResolver.Apply(
            state,
            unit,
            unit,
            BattleRecoveryKind.Mp,
            recovery.Mp).ActualAmount;

        var battleEvent = new BattleFact(
            BattleFactKind.Rested,
            unit.Id,
            rest: new BattleRestRecovery(restoredHp, restoredMp));
        AddMessage(state, battleEvent);
        TriggerHooks(state, HookTiming.AfterRest, unit);
        EndActionCore(state, unit, committedMainAction: true);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult([unit.Id], []), command.Messages);
    }

    public BattleCommandResult<BattleActionResult> EndAction(BattleState state, string unitId)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (ValidateActingUnit(state, unitId, requireMainActionAvailable: false) is { } failure)
        {
            return BattleCommandResult<BattleActionResult>.Failed(failure, command.Messages);
        }

        var unit = state.GetUnit(unitId);
        EndActionCore(state, unit, committedMainAction: false);
        return BattleCommandResult<BattleActionResult>.Succeeded(
            new BattleActionResult([unit.Id], []), command.Messages);
    }
}
