using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record TeamCountAttackBonusParameters(
    [property: NonNegative] double FactorPerUnit,
    [property: NonNegative] int MaximumUnits = 10);

public sealed class TeamCountAttackBonusHandler
    : CustomBattleEffectHandler<TeamCountAttackBonusParameters, IDamageCalculationEffectContext>
{
    public override bool SupportsPreview => true;
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDamageCalculation };

    public override void Execute(IDamageCalculationEffectContext context, TeamCountAttackBonusParameters parameters)
    {
        if (!ReferenceEquals(context.Source, context.Unit) || context.Skill?.Power is not > 0) return;
        var count = Math.Max(0, Math.Min(
            parameters.MaximumUnits,
            context.State.GetLivingUnits().Count(unit => unit.Team == context.Unit.Team) - 1));
        context.DamageCalculation.AddModifier(
            BattleDamageContextField.FinalDamage,
            ModifierOp.More,
            1d + parameters.FactorPerUnit * count);
    }
}
