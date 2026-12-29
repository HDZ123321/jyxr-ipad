using Game.Core.Abstractions;
using Game.Core.Model;

namespace Game.Application;

public sealed class NewGameStateFactory
{
    private readonly IContentRepository _contentRepository;
    private readonly GameConfig _config;
    private readonly SkillMaxLevelPolicy? _skillMaxLevelPolicy;
    private readonly Func<GameProfile> _profileProvider;

    public NewGameStateFactory(
        IContentRepository contentRepository,
        GameConfig? config = null,
        SkillMaxLevelPolicy? skillMaxLevelPolicy = null,
        Func<GameProfile>? profileProvider = null)
    {
        ArgumentNullException.ThrowIfNull(contentRepository);
        _contentRepository = contentRepository;
        _config = config ?? new GameConfig();
        _skillMaxLevelPolicy = skillMaxLevelPolicy;
        _profileProvider = profileProvider ?? (() => new GameProfile());
    }

    public GameState Create(
        IReadOnlyList<string> initialPartyCharacterIds,
        int round = 1,
        ChestState? chest = null,
        long initialEquipmentNextNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(initialPartyCharacterIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        if (initialPartyCharacterIds.Count == 0)
        {
            throw new InvalidOperationException("Session flow requires at least one initial party character.");
        }

        var resolvedNextNumber = Math.Max(1L, Math.Max(initialEquipmentNextNumber, ResolveNextNumberAfterChest(chest)));
        var equipmentInstanceFactory = EquipmentInstanceFactory.Restore(resolvedNextNumber);
        var party = new Party();
        var initialCharacterFactory = CreateInitialCharacterFactory(round);
        foreach (var characterId in initialPartyCharacterIds)
        {
            party.AddMember(initialCharacterFactory.Create(characterId, characterId, equipmentInstanceFactory));
        }

        var adventure = new AdventureState();
        adventure.SetRound(round);

        var currency = new CurrencyState();

        var state = new GameState();
        state.SetAdventure(adventure);
        state.SetParty(party);
        state.SetChest(chest ?? new ChestState());
        state.SetEquipmentInstanceFactory(equipmentInstanceFactory);
        state.SetCurrency(currency);
        return state;
    }

    private InitialCharacterFactory CreateInitialCharacterFactory(int round)
    {
        var skillMaxLevelPolicy = _skillMaxLevelPolicy ??
            new SkillMaxLevelPolicy(_config, _profileProvider(), round);
        return new InitialCharacterFactory(_contentRepository, _config, skillMaxLevelPolicy);
    }

    private static long ResolveNextNumberAfterChest(ChestState? chest)
    {
        if (chest is null)
        {
            return 1L;
        }

        var maxNumber = 0L;
        foreach (var entry in chest.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>())
        {
            var id = entry.Equipment.Id;
            var underscoreIndex = id.LastIndexOf('_');
            if (underscoreIndex >= 0 &&
                underscoreIndex + 1 < id.Length &&
                long.TryParse(id.AsSpan(underscoreIndex + 1), out var parsed) &&
                parsed > maxNumber)
            {
                maxNumber = parsed;
            }
        }

        return checked(maxNumber + 1L);
    }
}
