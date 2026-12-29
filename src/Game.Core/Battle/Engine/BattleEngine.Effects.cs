using Game.Core.Affix;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Core;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    private readonly record struct BattleSkillHitResolution(
        BattleUnit Target,
        bool IsHitConfirmed,
        int Damage,
        bool IsCritical,
        bool SuppressHitEffects);

    private readonly record struct BattleSkillHitCheck(bool IsCancelled, bool SuppressHitEffects);

    internal void ExecuteSkillDamageStep(
        BattleState state,
        BattleUnit source,
        IReadOnlyList<BattleUnit> targets,
        SkillInstance skill)
    {
        foreach (var target in targets)
        {
            if (!source.IsAlive)
            {
                break;
            }

            if (!target.IsAlive)
            {
                continue;
            }

            var hit = ApplySkillDamage(state, source, target, skill);
            if (hit.IsHitConfirmed)
            {
                TriggerHooks(state, HookTiming.OnHitConfirmed, source, context =>
                {
                    context.Source = source;
                    context.Target = hit.Target;
                    context.Skill = skill;
                    context.DamageAmount = hit.Damage;
                    context.IsCritical = hit.IsCritical;
                });
            }

            if (!hit.SuppressHitEffects)
            {
                ApplySkillBuffs(state, source, hit.Target, skill.Buffs);
            }
        }
    }

    private BattleSkillHitResolution ApplySkillDamage(BattleState state, BattleUnit source, BattleUnit target, SkillInstance skill)
    {
        var hitCheck = ResolveSkillHit(state, source, target, skill);
        if (hitCheck.IsCancelled)
        {
            AddMessage(state, new BattleFact(
                BattleFactKind.Damaged,
                target.Id,
                detail: source.Id,
                damage: new BattleDamageEvent(0, SourceUnitId: source.Id)));
            return new BattleSkillHitResolution(target, false, 0, false, hitCheck.SuppressHitEffects);
        }

        var damageCalculation = _damageCalculator.CreateSkillDamageContext(
            new BattleDamageContext(source, target, skill, state.RuleSettings));
        ConfigureDamageCalculationHooks(state, source, target, skill, damageCalculation);
        if (state.RuleSettings.EnableWanqianLuaCombatHooks)
        {
            WanqianLuaCombatRules.ApplyFormulaModifiers(damageCalculation, _random);
        }
        var result = _damageCalculator.CalculateSkillDamage(damageCalculation);
        var damageMultiplier = BattleDamageRules.GetSkillDamageMultiplier(source, target);
        var resolvedDamageAmount = (int)Math.Floor(result.Amount * damageMultiplier);
        var isCritical = result.IsCritical;
        WanqianLua.WanqianLuaBattleContext? luaCtx = null;
        WanqianLua.WanqianLuaAttackResultProxy? luaResult = null;
        WanqianLua.WanqianLuaSkillProxy? luaSkill = null;
        if (state.RuleSettings.EnableWanqianLuaCombatHooks)
        {
            luaCtx = new WanqianLua.WanqianLuaBattleContext(this, state, state.LuaCurrentSkillTarget ?? target.Position, skill);
            luaResult = new WanqianLua.WanqianLuaAttackResultProxy(luaCtx, resolvedDamageAmount, 0d, isCritical);
            luaSkill = new WanqianLua.WanqianLuaSkillProxy(skill, luaResult);
            WanqianLua.WanqianLuaCombatEngine.AttackLogic_extendTalents(
                luaCtx,
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(source)),
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(target)),
                WanqianLua.LuaVal.FromObject(luaSkill),
                WanqianLua.LuaVal.FromObject(luaCtx.Field),
                WanqianLua.LuaVal.FromObject(luaResult));
            resolvedDamageAmount = Math.Clamp((int)Math.Round(luaResult.Hp), 0, 10_000_000);
            isCritical = luaResult.Critical;
            if (luaResult.Mp > 0d && target.IsAlive)
            {
                var mpDmg = target.DamageMp((int)Math.Round(luaResult.Mp));
                if (mpDmg > 0) AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, target.Id, detail: mpDmg.ToString()));
            }
            if (luaResult.CostBall > 0 && target.Rage > 0)
            {
                target.SetRage(Math.Max(0, target.Rage - luaResult.CostBall));
            }
        }
        var damageApplication = _damageResolver.Apply(
            state,
            source,
            target,
            resolvedDamageAmount,
            skill,
            isCritical,
            lifestealRateBonus: damageCalculation.AdditionalLifestealRate);

        if (luaCtx is not null && luaResult is not null && luaSkill is not null)
        {
            luaResult.Hp = damageApplication.ActualAmount;
            luaSkill.AttackResultHp = damageApplication.ActualAmount;
            WanqianLua.WanqianLuaCombatEngine.AttackLogic_extendTalents2(
                luaCtx,
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(source)),
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(damageApplication.Target)),
                WanqianLua.LuaVal.FromObject(luaSkill),
                WanqianLua.LuaVal.FromObject(luaCtx.Field),
                WanqianLua.LuaVal.FromObject(luaResult));
        }

        if (luaResult?.ClearBuffsRequested == true && damageApplication.Target.IsAlive)
        {
            _battleBuffResolver.Remove(state, source, damageApplication.Target, static _ => true);
        }

        var suppressBuffs = hitCheck.SuppressHitEffects || damageApplication.SuppressHitEffects || (luaResult?.ClearDebuffsRequested ?? false) || (luaResult?.ClearBuffsRequested ?? false);
        return new BattleSkillHitResolution(
            damageApplication.Target,
            true,
            damageApplication.ActualAmount,
            isCritical,
            suppressBuffs);
    }

    internal void ExecuteWanqianBeforeRoleAction(BattleState state, BattleUnit unit)
    {
        var luaCtx = new WanqianLua.WanqianLuaBattleContext(this, state);
        WanqianLua.WanqianLuaCombatEngine.BATTLE_BeforeRoleAction(
            luaCtx,
            WanqianLua.LuaVal.FromObject(luaCtx.Field),
            WanqianLua.LuaVal.FromObject(luaCtx.Wrap(unit)));
    }

    internal void ExecuteWanqianBeforeSkillAnimation(BattleState state, BattleUnit unit, SkillInstance skill, GridPosition target, int hitCount)
    {
        var luaCtx = new WanqianLua.WanqianLuaBattleContext(this, state, target, skill);
        var luaSkill = new WanqianLua.WanqianLuaSkillProxy(skill);
        WanqianLua.WanqianLuaCombatEngine.BATTLE_BeforeSkillAnimation(
            luaCtx,
            WanqianLua.LuaVal.FromObject(luaCtx.Field),
            WanqianLua.LuaVal.FromObject(luaCtx.Wrap(unit)),
            WanqianLua.LuaVal.FromObject(luaSkill),
            hitCount);
    }

    internal void ExecuteWanqianAfterSkillAnimation(BattleState state, BattleUnit unit, SkillInstance skill, GridPosition target, int hitCount)
    {
        var luaCtx = new WanqianLua.WanqianLuaBattleContext(this, state, target, skill);
        var luaSkill = new WanqianLua.WanqianLuaSkillProxy(skill);
        WanqianLua.WanqianLuaCombatEngine.BATTLE_AfterSkillAnimation(
            luaCtx,
            WanqianLua.LuaVal.FromObject(luaCtx.Field),
            WanqianLua.LuaVal.FromObject(luaCtx.Wrap(unit)),
            WanqianLua.LuaVal.FromObject(luaSkill),
            hitCount);
    }

    internal bool ExecuteWanqianSpecialSkill(BattleState state, BattleUnit source, SpecialSkillInstance skill, IReadOnlyList<BattleUnit> targets, GridPosition targetPos)
    {
        var luaCtx = new WanqianLua.WanqianLuaBattleContext(this, state, targetPos, skill);
        var effectiveTargets = targets.Count > 0 ? targets : [source];
        var handledAnyEffect = WanqianLua.WanqianLuaCombatEngine.CompiledSpecialSkillIds.Contains(skill.Id);
        foreach (var target in effectiveTargets)
        {
            if (!target.IsAlive) continue;
            var luaResult = new WanqianLua.WanqianLuaAttackResultProxy(luaCtx, 0d, 0d, false);
            var luaSkill = new WanqianLua.WanqianLuaSkillProxy(skill, luaResult);
            WanqianLua.WanqianLuaCombatEngine.AttackLogic_extendSpecialSkill(
                luaCtx,
                WanqianLua.LuaVal.FromObject(luaResult),
                WanqianLua.LuaVal.FromObject(luaSkill),
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(source)),
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(target)),
                WanqianLua.LuaVal.FromObject(luaCtx.Field));
            var hpAmount = (int)Math.Round(luaResult.Hp);
            var actualTarget = target;
            if (hpAmount > 0 && state.AreEnemies(source, target))
            {
                handledAnyEffect = true;
                var applied = _damageResolver.Apply(state, source, target, Math.Clamp(hpAmount, 0, 10_000_000), skill, luaResult.Critical);
                actualTarget = applied.Target;
                luaResult.Hp = applied.ActualAmount;
                luaSkill.AttackResultHp = applied.ActualAmount;
            }
            else if (hpAmount < 0 && !state.AreEnemies(source, target))
            {
                handledAnyEffect = true;
                _recoveryResolver.Apply(state, source, target, BattleRecoveryKind.Hp, Math.Clamp(-hpAmount, 0, 10_000_000));
            }
            if (luaResult.Mp > 0d && actualTarget.IsAlive)
            {
                var mpDmg = actualTarget.DamageMp((int)Math.Round(luaResult.Mp));
                if (mpDmg > 0) AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, actualTarget.Id, detail: mpDmg.ToString()));
            }
            WanqianLua.WanqianLuaCombatEngine.AttackLogic_extendTalents2(
                luaCtx,
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(source)),
                WanqianLua.LuaVal.FromObject(luaCtx.Wrap(actualTarget)),
                WanqianLua.LuaVal.FromObject(luaSkill),
                WanqianLua.LuaVal.FromObject(luaCtx.Field),
                WanqianLua.LuaVal.FromObject(luaResult));
        }
        return handledAnyEffect;
    }

    internal void ExecuteLuaExtraAttack(BattleState state, BattleUnit attacker, SkillInstance skill, GridPosition targetPos)
    {
        const int maxExtraDepth = 2;
        const int maxExtraPerCast = 24;
        if (state.LuaExtraAttackDepth >= maxExtraDepth || state.LuaExtraAttackCountInCast >= maxExtraPerCast)
        {
            return;
        }
        if (!attacker.IsAlive || !state.Grid.Contains(targetPos))
        {
            return;
        }

        var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(attacker, skill);
        var impactedPositions = ResolveImpactPositions(attacker.Position, targetPos, skill.ImpactType, impactSize)
            .Where(state.Grid.Contains)
            .ToHashSet();
        var targets = BattleSkillTargeting.ResolveEffectiveTargets(state, attacker, skill, impactedPositions)
            .Where(target => target.IsAlive && state.AreEnemies(attacker, target))
            .ToArray();
        if (targets.Length == 0)
        {
            var directTarget = state.GetUnitAt(targetPos);
            if (directTarget is null || !directTarget.IsAlive || !state.AreEnemies(attacker, directTarget))
            {
                return;
            }
            targets = [directTarget];
        }

        state.LuaExtraAttackDepth++;
        state.LuaExtraAttackCountInCast++;
        try
        {
            foreach (var target in targets)
            {
                if (!attacker.IsAlive || !target.IsAlive)
                {
                    continue;
                }
                var hit = ApplySkillDamage(state, attacker, target, skill);
                if (!hit.SuppressHitEffects && hit.Target.IsAlive)
                {
                    ApplySkillBuffs(state, attacker, hit.Target, skill.Buffs);
                }
            }
        }
        finally
        {
            state.LuaExtraAttackDepth--;
        }
    }

    private BattleSkillHitCheck ResolveSkillHit(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        SkillInstance skill)
    {
        var hitState = BattleHitState.Hit;
        var suppressHitEffects = false;

        if (Probability.RollChance(_random, target.GetStat(StatType.Evasion)))
        {
            hitState = BattleHitState.Miss;
            suppressHitEffects = true;
        }

        void Configure(BattleHookContext context)
        {
            context.Source = source;
            context.Target = target;
            context.Skill = skill;
            context.HitState = hitState;
            context.SuppressHitEffects = suppressHitEffects;
        }

        void Apply(BattleHookContext context)
        {
            hitState = context.HitState;
            suppressHitEffects = context.SuppressHitEffects;
        }

        Apply(TriggerHooks(state, HookTiming.BeforeHitResolved, target, Configure));
        if (!string.Equals(source.Id, target.Id, StringComparison.Ordinal))
        {
            Apply(TriggerHooks(
                state,
                HookTiming.BeforeHitResolved,
                source,
                Configure,
                hookFilter: static hook => hook.Conditions
                    .OfType<ContextHitStateBattleHookConditionDefinition>()
                    .Any(condition => condition.State == BattleHitState.Miss)));
            Apply(TriggerHooks(
                state,
                HookTiming.BeforeHitResolved,
                source,
                Configure,
                hookFilter: static hook => !hook.Conditions
                    .OfType<ContextHitStateBattleHookConditionDefinition>()
                    .Any()));
        }

        if (hitState == BattleHitState.Miss && Probability.RollChance(_random, source.GetStat(StatType.Accuracy)))
        {
            hitState = BattleHitState.Hit;
            suppressHitEffects = false;
        }

        return new BattleSkillHitCheck(hitState == BattleHitState.Miss, suppressHitEffects);
    }

    private void ConfigureDamageCalculationHooks(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        SkillInstance skill,
        BattleDamageCalculationContext damageCalculation)
    {
        void Configure(BattleHookContext context)
        {
            context.Source = source;
            context.Target = target;
            context.Skill = skill;
            context.DamageCalculation = damageCalculation;
        }

        TriggerHooks(state, HookTiming.BeforeDamageCalculation, source, Configure);
        if (!string.Equals(source.Id, target.Id, StringComparison.Ordinal))
        {
            TriggerHooks(state, HookTiming.BeforeDamageCalculation, target, Configure);
        }
    }

    internal void ApplySkillBuffs(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        IReadOnlyList<SkillBuffDefinition> buffs)
    {
        foreach (var buff in buffs)
        {
            var chance = BattleSkillBuffChanceResolver.Resolve(buff, source, target);
            if (!Probability.RollChance(_random, chance))
            {
                continue;
            }

            var buffTarget = buff.Buff.IsDebuff ? target : source;
            _battleBuffResolver.Apply(state, source, buffTarget, buff.Buff, buff.Level, buff.Duration);
        }
    }

    internal void ApplyHookExtraStrikeEffect(
        BattleHookContext context,
        BattleUnit target,
        ExtraStrikeBattleHookEffectDefinition effect)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(effect);

        if (context.DamageAmount is not > 0 || !target.IsAlive)
        {
            return;
        }

        var chance = Math.Clamp(
            (effect.Chance + effect.ChancePerBuffLevel * (context.Buff?.Level ?? 0)) / 100d,
            0d,
            1d);
        if (chance <= 0d)
        {
            return;
        }

        foreach (var factor in effect.DamageFactors)
        {
            if (!target.IsAlive)
            {
                return;
            }

            if (!Probability.RollChance(_random, chance))
            {
                continue;
            }

            var amount = (int)(context.DamageAmount.Value * factor);
            if (amount <= 0)
            {
                continue;
            }

            var damage = _damageResolver.Apply(
                context.State,
                context.Source ?? context.Unit,
                target,
                amount,
                context.Skill,
                context.IsCritical,
                eventTiming: context.Timing,
                detail: "extra_strike");
            if (damage.ActualAmount <= 0)
            {
                continue;
            }
        }
    }

    private void ApplyItemEffects(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        IReadOnlyList<ItemUseEffectDefinition> effects)
    {
        foreach (var effect in effects)
        {
            switch (effect)
            {
                case AddHpItemUseEffectDefinition hp:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Hp,
                        hp.Value);
                    break;
                case AddMpItemUseEffectDefinition mp:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Mp,
                        mp.Value);
                    break;
                case AddHpPercentItemUseEffectDefinition hpPercent:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Hp,
                        target.MaxHp * hpPercent.Value / 100);
                    break;
                case AddMpPercentItemUseEffectDefinition mpPercent:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Mp,
                        target.MaxMp * mpPercent.Value / 100);
                    break;
                case AddRageItemUseEffectDefinition rage:
                    BattleResourceResolver.AddRage(state, target, rage.Value, detailSource: "item");
                    break;
                case AddBuffItemUseEffectDefinition addBuff:
                {
                    var definition = _battleBuffResolver.Resolve(addBuff.BuffId);
                    _battleBuffResolver.Apply(
                        state,
                        source,
                        target,
                        definition,
                        addBuff.Level,
                        addBuff.Duration);
                    break;
                }
                case DetoxifyItemUseEffectDefinition detoxify:
                    _battleBuffResolver.Reduce(
                        state,
                        source,
                        target,
                        BattleContentIds.Poison,
                        detoxify.Values![0],
                        detoxify.Values[1]);
                    break;
                case ClearAllBuffsItemUseEffectDefinition:
                    _battleBuffResolver.Remove(state, source, target, static _ => true);
                    break;
                case ForceBattleDefeatItemUseEffectDefinition:
                {
                    var opponentTeam = state.Units
                        .Where(unit => unit.Team != source.Team)
                        .Select(static unit => (int?)unit.Team)
                        .FirstOrDefault();
                    state.ForcedOutcome = opponentTeam is { } winningTeam
                        ? new BattleOutcome(BattleOutcomeKind.Winner, winningTeam)
                        : BattleOutcome.Draw;
                    break;
                }
                case YaowangEnemyHealItemUseEffectDefinition yaowang:
                    if (target.Character.HasTalent("药王毒手"))
                    {
                        foreach (var enemy in state.Units.Where(unit => unit.IsAlive && unit.Team != target.Team))
                        {
                            _recoveryResolver.Apply(
                                state,
                                target,
                                enemy,
                                BattleRecoveryKind.Hp,
                                yaowang.Amount);
                        }
                    }
                    break;
            }
        }
    }

    private void AdvanceBuffTimelines(BattleState state, BattleUnit unit)
    {
        foreach (var buff in unit.Buffs.Where(static buff => !buff.IsExpired).ToArray())
        {
            if (!buff.AdvanceTimeline())
            {
                continue;
            }

            ApplyPeriodicBuffEffect(state, unit, buff);
            if (!unit.IsAlive)
            {
                break;
            }
            buff.ConsumeRound();
            if (buff.IsExpired)
            {
                unit.InvalidateLocalBattleProjection();
            }
            TriggerHooks(state, HookTiming.AfterBuffRound, unit, context =>
            {
                context.Source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
                context.Target = unit;
                context.Buff = buff;
            });
            if (!unit.IsAlive)
            {
                break;
            }
        }

        var expired = unit.RemoveExpiredBuffs();
        foreach (var buff in expired)
        {
            var source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
            _battleBuffResolver.NotifyRemoved(state, source, unit, buff);
        }
    }

    private void ApplyPeriodicBuffEffect(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        switch (buff.Definition.Id)
        {
            case BattleContentIds.Poison:
                ApplyPoisonTick(state, unit, buff);
                break;
            case BattleContentIds.Recovery:
                ApplyRecoveryTick(state, unit, buff);
                break;
            case BattleContentIds.InternalInjury:
                ApplyInternalInjuryTick(state, unit, buff);
                break;
            case BattleContentIds.Charge:
                ApplyChargeTick(state, unit, buff);
                break;
            default:
                if (state.RuleSettings.EnableWanqianLuaCombatHooks)
                {
                    WanqianLuaCombatRules.TryApplyRoundBuffTick(this, state, unit, buff, _random);
                }
                break;
        }
    }

    private void ApplyPoisonTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var dingli = Math.Min(unit.GetStat(StatType.Dingli), 200d);
        var resistanceFactor = 1d - dingli / 200d * 0.5d;
        var roll = 0.5d + _random.NextDouble() * 0.5d;
        var damage = Math.Max(1, (int)(35d * buff.Level * resistanceFactor * roll));
        if (unit.Hp - damage < 1)
        {
            damage = Math.Max(0, unit.Hp - 1);
        }

        if (unit.HasTrait(TraitId.PoisonResistance))
        {
            damage /= 2;
        }

        if (damage <= 0)
        {
            return;
        }

        var source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
        _damageResolver.Apply(
            state,
            source,
            unit,
            damage,
            runBeforeDamageApplied: false,
            runAfterDamageApplied: false,
            detail: buff.Definition.Id);
    }

    private void ApplyRecoveryTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var roll = 1d + _random.NextDouble() * 0.5d;
        var amount = Math.Max(1, (int)(unit.GetStat(StatType.Gengu) / 3d * buff.Level * roll));
        var source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
        var restored = _recoveryResolver.Apply(
            state,
            source,
            unit,
            BattleRecoveryKind.Hp,
            amount).ActualAmount;
        AddMessage(state, new BattleFact(BattleFactKind.Healed, unit.Id, detail: $"{buff.Definition.Id}:{restored}"));
    }

    private void ApplyInternalInjuryTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var baseValue = Math.Max(0d, (150d - unit.GetStat(StatType.Dingli)) / 4d);
        var roll = 1d + _random.NextDouble() * 0.5d;
        var amount = Math.Max(1, (int)(baseValue * buff.Level * roll));
        var drained = unit.DamageMp(amount);
        AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, unit.Id, detail: $"{buff.Definition.Id}:{drained}"));
    }

    private void ApplyChargeTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var chance = 0.15d + 0.2d * buff.Level;
        if (!Probability.RollChance(_random, chance))
        {
            return;
        }

        BattleResourceResolver.AddRage(state, unit, 1, detailSource: buff.Definition.Id);
    }

    internal void TryGainRageFromAttack(
        BattleState state,
        BattleUnit unit,
        IReadOnlyList<BattleUnit> targets)
    {
        if (!targets.Any(target => state.AreEnemies(unit, target)))
        {
            return;
        }

        BattleRageGainResolver.TryGain(state, unit, _random, timing: null, detailSource: "attack");
    }
}
