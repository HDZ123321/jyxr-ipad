using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

internal sealed class BattleSettlementService(
    GameSession session,
    ZhenlongqijuBattleFactory zhenlongqijuFactory)
{
    private GameState State => session.State;
    private int PlayerTeam => session.Config.BattlePlayerTeam;

    public OrdinaryBattleVictorySettlement PreviewVictorySettlement(
        BattleState state,
        SpecialBattleRequest request)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(request);
        var battle = session.ContentRepository.GetBattle(request.BattleId);
        return request is ZhenlongqijuBattleRequest zhenlongqiju
            ? PreviewZhenlongqijuSettlement(state, zhenlongqiju.Level)
            : PreviewOrdinarySettlement(state, battle);
    }

    public void ApplyVictorySettlement(BattleState state, OrdinaryBattleVictorySettlement settlement)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(settlement);

        foreach (var playerUnit in GetRewardUnits(state))
            session.CharacterService.GainExperience(playerUnit.Character.Id, settlement.ExperiencePerMember);

        if (settlement.Silver > 0)
        {
            State.Currency.AddSilver(settlement.Silver);
            session.Events.Publish(new CurrencyChangedEvent());
        }
        foreach (var reward in settlement.Rewards)
        {
            session.RewardGrantService.Apply(reward);
        }
    }

    private OrdinaryBattleVictorySettlement PreviewOrdinarySettlement(
        BattleState state,
        BattleDefinition battle)
    {
        var rewardUnitCount = GetRewardUnits(state).Count();
        var effectiveExpMultiplier = battle.ExperienceMultiplier * Math.Max(0d, session.Config.BattleVictoryExpMultiplier);
        var settlement = OrdinaryBattleVictorySettlementCalculator.Calculate(
            state,
            session.Config.BattleGoldDropChance,
            PlayerTeam,
            rewardUnitCount,
            effectiveExpMultiplier,
            battle.SetMoneyFormula,
            State.Adventure.Round);
        var drops = OrdinaryBattleLootGenerator.Generate(
            state,
            session.ContentRepository,
            session.Config,
            session.SkillMaxLevelPolicy,
            State.Adventure.Difficulty,
            State.Adventure.Round,
            PlayerTeam,
            session.Config.OrdinaryBattleDropChance,
            session.RandomService);

        var extraSilver = 0;
        var extraRewards = new List<RewardGrant>();
        ApplyBattleVictoryBonusOverrides(battle.Id, ref extraSilver, extraRewards);

        return settlement with
        {
            Silver = checked(settlement.Silver + extraSilver),
            Rewards = settlement.Rewards.Concat(drops).Concat(extraRewards).ToArray(),
        };
    }

    private OrdinaryBattleVictorySettlement PreviewZhenlongqijuSettlement(BattleState state, int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        var settlement = OrdinaryBattleVictorySettlementCalculator.Calculate(
            state,
            0d,
            PlayerTeam,
            GetRewardUnits(state).Count(),
            experienceMultiplier: Math.Max(0d, session.Config.BattleVictoryExpMultiplier));
        return settlement with
        {
            Rewards = settlement.Rewards
                .Append<RewardGrant>(new YuanbaoRewardGrant(level / 2 + 1))
                .Concat(zhenlongqijuFactory.GenerateDrops(level))
                .ToArray(),
        };
    }

    private void ApplyBattleVictoryBonusOverrides(
        string battleId,
        ref int extraSilver,
        List<RewardGrant> extraRewards)
    {
        foreach (var bonus in session.Config.BattleVictoryBonusOverrides)
        {
            if (!string.Equals(bonus.BattleId, battleId, StringComparison.Ordinal))
            {
                continue;
            }

            if (bonus.MaxSilver > 0 || bonus.MinSilver > 0)
            {
                var minSilver = Math.Max(0, Math.Min(bonus.MinSilver, bonus.MaxSilver));
                var maxSilver = Math.Max(minSilver, bonus.MaxSilver);
                extraSilver = checked(extraSilver + RollInclusive(minSilver, maxSilver));
            }

            if (bonus.MaxYuanbao > 0 || bonus.MinYuanbao > 0)
            {
                var minYuanbao = Math.Max(0, Math.Min(bonus.MinYuanbao, bonus.MaxYuanbao));
                var maxYuanbao = Math.Max(minYuanbao, bonus.MaxYuanbao);
                var yuanbao = RollInclusive(minYuanbao, maxYuanbao);
                if (yuanbao > 0)
                {
                    extraRewards.Add(new YuanbaoRewardGrant(yuanbao));
                }
            }

            if (bonus.GuaranteedItemIds is not null)
            {
                foreach (var itemId in bonus.GuaranteedItemIds)
                {
                    if (!string.IsNullOrWhiteSpace(itemId) &&
                        session.ContentRepository.TryGetItem(itemId, out var item))
                    {
                        extraRewards.Add(new StackItemRewardGrant(item, 1));
                    }
                }
            }
        }
    }

    private int RollInclusive(int min, int max) =>
        min >= max ? min : session.RandomService.Next(min, checked(max + 1));

    private IEnumerable<BattleUnit> GetRewardUnits(BattleState state) =>
        state.Units.Where(unit =>
            unit.Team == PlayerTeam && State.Party.ContainsMember(unit.Character.Id));
}
