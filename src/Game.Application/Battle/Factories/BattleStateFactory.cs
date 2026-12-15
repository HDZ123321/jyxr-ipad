using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application;

internal sealed class BattleStateFactory
{
    private const int DefaultGridWidth = 11;
    private const int DefaultGridHeight = 4;
    private readonly GameSession _session;
    private readonly ProceduralBattleCharacterFactory _characterFactory;
    private readonly ZhenlongqijuBattleFactory _zhenlongqijuFactory;

    public BattleStateFactory(
        GameSession session,
        ProceduralBattleCharacterFactory characterFactory,
        ZhenlongqijuBattleFactory zhenlongqijuFactory)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(characterFactory);
        ArgumentNullException.ThrowIfNull(zhenlongqijuFactory);
        _session = session;
        _characterFactory = characterFactory;
        _zhenlongqijuFactory = zhenlongqijuFactory;
    }

    private GameState State => _session.State;
    private IContentRepository ContentRepository => _session.ContentRepository;
    private int PlayerTeam => _session.Config.BattlePlayerTeam;
    private GameConfig Config => _session.Config;

    public BattleState BuildBattleState(SpecialBattleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var battle = ContentRepository.GetBattle(request.BattleId);
        return request switch
        {
            OrdinaryBattleRequest ordinary => BuildBattleState(battle, ordinary.SelectedCharacterIds),
            ArenaBattleRequest arena => BuildArenaBattleState(battle, arena.SelectedCharacterIds, arena.HardLevel),
            ZhenlongqijuBattleRequest zhenlongqiju => BuildZhenlongqijuBattleState(
                battle,
                zhenlongqiju.SelectedCharacterIds,
                zhenlongqiju.Level),
            _ => throw new InvalidOperationException(
                $"Unsupported special battle request type '{request.GetType().Name}'."),
        };
    }

    private BattleState BuildArenaBattleState(
        BattleDefinition battle,
        IReadOnlyList<string> selectedCharacterIds,
        int hardLevel)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(selectedCharacterIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(hardLevel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hardLevel, 6);

        var battleDifficulty = State.Adventure.Difficulty;
        return BuildBattleStateCore(
            battle,
            selectedCharacterIds,
            (participant, index, slotCharacters, tempFactory) =>
                participant.Team == PlayerTeam
                    ? ResolveParticipantCharacter(participant, index, slotCharacters, tempFactory, battleDifficulty)
                    : _characterFactory.CreateArenaOpponentCharacter(hardLevel, index, tempFactory),
            (_, index, tempFactory) =>
                _characterFactory.CreateArenaOpponentCharacter(hardLevel, index + battle.Participants.Count, tempFactory),
            (character, _) => _characterFactory.ApplyNpcRoundPowerUp(character),
            CreateBattleRuleSettings(battleDifficulty, enableRoundEnemyAttackDefenceScaling: true));
    }

    private BattleState BuildZhenlongqijuBattleState(
        BattleDefinition battle,
        IReadOnlyList<string> selectedCharacterIds,
        int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);

        const GameDifficulty battleDifficulty = GameDifficulty.Crazy;
        return BuildBattleStateCore(
            battle,
            selectedCharacterIds,
            (participant, index, slotCharacters, tempFactory) =>
                ResolveParticipantCharacter(participant, index, slotCharacters, tempFactory, battleDifficulty),
            (participant, index, tempFactory) =>
                _characterFactory.CreateRandomParticipantCharacter(participant, index, tempFactory, battleDifficulty),
            (character, tempFactory) => _zhenlongqijuFactory.PowerUpEnemy(character, level, tempFactory),
            CreateBattleRuleSettings(battleDifficulty, enableRoundEnemyAttackDefenceScaling: false));
    }

    private BattleState BuildBattleState(BattleDefinition battle, IReadOnlyList<string> selectedCharacterIds)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(selectedCharacterIds);

        var battleDifficulty = State.Adventure.Difficulty;
        return BuildBattleStateCore(
            battle,
            selectedCharacterIds,
            (participant, index, slotCharacters, tempFactory) =>
                ResolveParticipantCharacter(participant, index, slotCharacters, tempFactory, battleDifficulty),
            (participant, index, tempFactory) =>
                _characterFactory.CreateRandomParticipantCharacter(participant, index, tempFactory, battleDifficulty),
            (character, _) => _characterFactory.ApplyNpcRoundPowerUp(character),
            CreateBattleRuleSettings(battleDifficulty, enableRoundEnemyAttackDefenceScaling: true));
    }

    private BattleState BuildBattleStateCore(
        BattleDefinition battle,
        IReadOnlyList<string> selectedCharacterIds,
        Func<BattleParticipantDefinition, int, IReadOnlyList<CharacterInstance?>, EquipmentInstanceFactory, CharacterInstance?> participantResolver,
        Func<BattleRandomParticipantDefinition, int, EquipmentInstanceFactory, CharacterInstance> randomParticipantResolver,
        Action<CharacterInstance, EquipmentInstanceFactory> npcCharacterProcessor,
        BattleRuleSettings ruleSettings)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(selectedCharacterIds);
        ArgumentNullException.ThrowIfNull(participantResolver);
        ArgumentNullException.ThrowIfNull(randomParticipantResolver);
        ArgumentNullException.ThrowIfNull(npcCharacterProcessor);

        var grid = CreateBattleGrid();
        var occupiedPositions = new HashSet<GridPosition>();
        var units = new List<BattleUnit>();
        var tempFactory = new EquipmentInstanceFactory();
        var slotCharacters = selectedCharacterIds
            .Select(ResolvePartyCharacter)
            .ToArray();

        foreach (var (participant, index) in battle.Participants.Select(static (participant, index) => (participant, index)))
        {
            var character = participantResolver(participant, index, slotCharacters, tempFactory);
            if (character is null)
            {
                continue;
            }

            if (!IsPartyCharacterInstance(character))
            {
                npcCharacterProcessor(character, tempFactory);
            }

            var resolvedPos = ResolveInitialUnitPosition(grid, participant.Position, occupiedPositions);
            occupiedPositions.Add(resolvedPos);
            units.Add(CreateUnit(
                $"participant_{index}_{character.Id}",
                character,
                participant.Team,
                resolvedPos,
                participant.Facing));
        }

        foreach (var (participant, index) in battle.RandomParticipants.Select(static (participant, index) => (participant, index)))
        {
            var character = randomParticipantResolver(participant, index, tempFactory);
            npcCharacterProcessor(character, tempFactory);
            var resolvedPos = ResolveInitialUnitPosition(grid, participant.Position, occupiedPositions);
            occupiedPositions.Add(resolvedPos);
            units.Add(CreateUnit(
                $"random_{index}_{character.Id}",
                character,
                participant.Team,
                resolvedPos,
                participant.Facing));
        }

        var state = new BattleState(grid, units, ruleSettings);
        if (!state.Units.Any(unit => unit.Team == PlayerTeam))
        {
            throw new InvalidOperationException($"Battle '{battle.Id}' must contain at least one player team unit.");
        }

        return state;
    }

    private CharacterInstance? ResolveParticipantCharacter(
        BattleParticipantDefinition participant,
        int index,
        IReadOnlyList<CharacterInstance?> slotCharacters,
        EquipmentInstanceFactory tempFactory,
        GameDifficulty battleDifficulty)
    {
        if (!string.IsNullOrWhiteSpace(participant.CharacterId))
        {
            if (participant.Team == PlayerTeam &&
                State.Party.TryGetCharacter(participant.CharacterId, out var partyCharacter))
            {
                return partyCharacter;
            }

            var definition = ContentRepository.GetCharacter(participant.CharacterId);
            var character = CharacterMapper.CreateInitial(
                $"battle_{index}_{definition.Id}",
                definition,
                tempFactory);
            if (participant.Team != PlayerTeam)
            {
                _characterFactory.ApplyDifficultyRandomTalents(character, battleDifficulty);
                character.RebuildSnapshot();
            }

            return character;
        }

        if (participant.PartyIndex is not { } partyIndex ||
            partyIndex < 0 ||
            partyIndex >= slotCharacters.Count)
        {
            return null;
        }

        return slotCharacters[partyIndex];
    }

    private bool IsPartyCharacterInstance(CharacterInstance character) =>
        State.Party.GetAllCharacters().Any(partyCharacter => ReferenceEquals(partyCharacter, character));

    private BattleRuleSettings CreateBattleRuleSettings(
        GameDifficulty battleDifficulty,
        bool enableRoundEnemyAttackDefenceScaling)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(State.Adventure.Round, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(Config.RoundEnemyAttackAddRatio);
        ArgumentOutOfRangeException.ThrowIfNegative(Config.RoundEnemyDefenceAddRatio);

        return new BattleRuleSettings
        {
            Difficulty = battleDifficulty,
            Round = State.Adventure.Round,
            PlayerTeam = PlayerTeam,
            MaxRage = Math.Max(BattleUnit.MaxRage, Config.MaxBattleRage),
            RoundEnemyAttackAddRatio = Config.RoundEnemyAttackAddRatio,
            RoundEnemyDefenceAddRatio = Config.RoundEnemyDefenceAddRatio,
            EnableRoundEnemyAttackDefenceScaling = enableRoundEnemyAttackDefenceScaling,
            EnableDifficultyDamageScaling = true,
            EnableDifficultyItemCooldownRules = true,
            EnableWanqianLuaCombatHooks = Config.EnableWanqianLuaCombatHooks,
        };
    }

    private BattleGrid CreateBattleGrid()
    {
        var width = Config.BattleGridWidth > 0 ? Config.BattleGridWidth : DefaultGridWidth;
        var height = Config.BattleGridHeight > 0 ? Config.BattleGridHeight : DefaultGridHeight;
        var blocked = Config.BattleGridBlockedCells?
            .Where(cell => cell.X >= 0 && cell.Y >= 0 && cell.X < width && cell.Y < height);
        return new BattleGrid(width, height, blocked);
    }

    private static GridPosition ResolveInitialUnitPosition(
        BattleGrid grid,
        GridPosition preferred,
        HashSet<GridPosition> occupiedPositions)
    {
        var clamped = new GridPosition(
            Math.Clamp(preferred.X, 0, grid.Width - 1),
            Math.Clamp(preferred.Y, 0, grid.Height - 1));
        if (grid.IsWalkable(clamped) && !occupiedPositions.Contains(clamped))
        {
            return clamped;
        }

        var maxRadius = grid.Width + grid.Height;
        for (var radius = 1; radius <= maxRadius; radius++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                var dyAbs = radius - Math.Abs(dx);
                var c1 = new GridPosition(clamped.X + dx, clamped.Y + dyAbs);
                if (grid.IsWalkable(c1) && !occupiedPositions.Contains(c1))
                {
                    return c1;
                }
                if (dyAbs != 0)
                {
                    var c2 = new GridPosition(clamped.X + dx, clamped.Y - dyAbs);
                    if (grid.IsWalkable(c2) && !occupiedPositions.Contains(c2))
                    {
                        return c2;
                    }
                }
            }
        }

        return clamped;
    }

    private CharacterInstance? ResolvePartyCharacter(string characterId) =>
        State.Party.TryGetCharacter(characterId, out var character) ? character : null;

    private static BattleUnit CreateUnit(
        string id,
        CharacterInstance character,
        int team,
        GridPosition position,
        int facing) =>
        new(
            id,
            character,
            team,
            position,
            facing <= 0 ? BattleFacing.Left : BattleFacing.Right,
            hp: character.CurrentHp,
            mp: character.CurrentMp,
            rage: character.CurrentRage);
}
