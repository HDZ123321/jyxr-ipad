using Game.Core.Definitions.Skills;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed class SpecialSkillAiScorer : IBattleSkillAiScorer
{
    public bool CanScore(SkillInstance skill) =>
        skill is SpecialSkillInstance
        {
            Definition.Intent: SpecialSkillIntent.Offensive,
            Definition.Effects: { Count: > 0 } effects
        } && effects.OfType<CustomAbilityBattleEffectDefinition>()
            .Any(effect => effect.Target is TargetBattleUnitSelectorDefinition);

    public BattleSkillAiEvaluation Score(BattleSkillAiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var skill = context.Skill as SpecialSkillInstance
            ?? throw new InvalidOperationException("Special skill scorer requires a special skill.");
        if (context.State.RuleSettings.EnableWanqianLuaCombatHooks &&
            WanqianLuaCombatRules.IsAiPrioritySpecialSkill(skill.Id))
        {
            var priorityEnemyHits = context.Targets.Count(target => context.State.AreEnemies(context.Source, target));
            if (priorityEnemyHits > 0 || WanqianLuaCombatRules.IsAiSelfCastPrioritySpecialSkill(skill.Id))
            {
                var hitCount = Math.Max(1, priorityEnemyHits);
                return new BattleSkillAiEvaluation(
                    EnemyDamage: WanqianLuaCombatRules.AiPriorityDamageValue + hitCount * 1000,
                    AllyDamage: 0,
                    EnemyKills: 0,
                    AllyKills: 0,
                    EnemyHitCount: hitCount);
            }
        }

        var enemyDamage = 0;
        var allyDamage = 0;
        var enemyKills = 0;
        var allyKills = 0;
        var enemyHitCount = 0;

        foreach (var target in context.Targets)
        {
            var damage = 0;
            foreach (var effect in skill.Definition.Effects ?? [])
            {
                if (effect is not CustomAbilityBattleEffectDefinition
                    {
                        Target: TargetBattleUnitSelectorDefinition,
                    } customAbility)
                {
                    continue;
                }

                damage += customAbility.EstimateAbilityDamage(new BattleAbilityDamageEstimateContext(
                    context.State,
                    context.Source,
                    target,
                    skill,
                    context.MoveDestination)) ?? 0;
            }

            if (context.State.AreEnemies(context.Source, target))
            {
                enemyDamage += damage;
                if (damage > 0)
                {
                    enemyHitCount++;
                }

                if (damage >= target.Hp)
                {
                    enemyKills++;
                }
            }
            else
            {
                allyDamage += damage;
                if (damage >= target.Hp)
                {
                    allyKills++;
                }
            }
        }

        return new BattleSkillAiEvaluation(
            enemyDamage,
            allyDamage,
            enemyKills,
            allyKills,
            enemyHitCount);
    }
}
