using Game.Core.Battle;

namespace Game.Application;

internal sealed class BattleCarryoverService(GameSession session)
{
    public void ApplyPlayerBattleCarryover(BattleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        foreach (var playerUnit in GetPlayerPartyUnits(state))
        {
            session.CharacterResourceLimitPolicy.ClampBaseResourceStats(playerUnit.Character);
            playerUnit.Character.ApplyBattleCarryover(
                playerUnit.Hp,
                playerUnit.Mp,
                playerUnit.Rage,
                Math.Max(playerUnit.MaxRageLimit, session.Config.MaxBattleRage));
        }

        var luaSilverDelta = state.ConsumeLuaSilverDelta();
        if (luaSilverDelta > 0)
        {
            session.State.Currency.AddSilver(luaSilverDelta);
            session.Events.Publish(new CurrencyChangedEvent());
        }
    }

    public void RestorePartyBattleResources()
    {
        foreach (var member in session.State.Party.GetAllCharacters())
        {
            member.RestoreBattleResources();
        }
    }

    private IEnumerable<BattleUnit> GetPlayerPartyUnits(BattleState state) =>
        state.Units.Where(unit =>
            unit.Team == session.Config.BattlePlayerTeam &&
            (session.State.Party.ContainsMember(unit.Character.Id) ||
             session.State.Party.ContainsFollower(unit.Character.Id)));
}
