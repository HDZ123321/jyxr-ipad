using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class SessionFlowService
{
    private const int NextRoundInitialSilver = 100;
    private static readonly string[] CrossRoundTokenItemIds =
    [
        "武轮之令【2020专属】",
        "千面之令【2024专属】",
    ];

    private readonly GameSession _session;
    private readonly NewGameStateFactory _newGameStateFactory;

    public SessionFlowService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _newGameStateFactory = new NewGameStateFactory(
            session.ContentRepository,
            session.Config,
            profileProvider: () => session.Profile);
    }

    private GameConfig Config => _session.Config;
    private IContentRepository ContentRepository => _session.ContentRepository;
    private GameState State => _session.State;

    public void StartNewGame()
    {
        _session.PlayTimeService.Stop();
        ReplaceState(_newGameStateFactory.Create(Config.InitialPartyCharacterIds));
        _session.PlayTimeService.ResetInterval();
        _session.ProfileService.RecordRoundReached(State.Adventure.Round);
    }

    public void RestartCurrentRound()
    {
        StartRound(State.Adventure.Round);
    }

    public void StartNextRound()
    {
        StartRound(checked(State.Adventure.Round + 1));
    }

    public async ValueTask<StoryCommandResult> EndAsync(
        StoryOutcome outcome,
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = State;
        if (_session.Execution.IsTerminal && outcome != StoryOutcome.MainMenu)
        {
            return StoryCommandResult.End(_session.Execution.GetOutcome(state));
        }

        _session.Execution.End(outcome);
        switch (outcome)
        {
            case StoryOutcome.Defeated:
                _session.ProfileService.AddDeaths();
                await host.GameOverAsync(cancellationToken);
                break;
            case StoryOutcome.GameCompleted:
                _session.ProfileService.RecordCompletion(state.Adventure.Round);
                await host.GameCompleteAsync(cancellationToken);
                break;
            case StoryOutcome.MainMenu:
                await host.MainMenuAsync(cancellationToken);
                break;
        }
        return StoryCommandResult.End(_session.Execution.GetOutcome(state));
    }

    private void StartRound(int round)
    {
        _session.PlayTimeService.Checkpoint();
        var lastTrialCount = State.SpecialBattle.TrialCompletedCharacterIds.Count;
        var carriedChest = State.Chest.Clone(ContentRepository);
        AutoRescueCrossRoundTokensToChest(carriedChest);
        var nextState = _newGameStateFactory.Create(
            Config.InitialPartyCharacterIds,
            round,
            carriedChest,
            State.EquipmentInstanceFactory.NextNumber);
        nextState.Currency.AddSilver(NextRoundInitialSilver);
        nextState.SetPlayTimeSeconds(State.PlayTimeSeconds);
        nextState.Story.SetVariable("last_trial_count", ExpressionValue.FromNumber(lastTrialCount));
        foreach (var (key, value) in State.Story.Variables)
        {
            if (key.StartsWith(WanqianCustomUiService.PackedBagVarPrefix, StringComparison.Ordinal))
            {
                nextState.Story.SetVariable(key, value);
            }
        }

        ReplaceState(nextState);
        _session.ProfileService.RecordRoundReached(round);
    }

    private void AutoRescueCrossRoundTokensToChest(ChestState carriedChest)
    {
        foreach (var tokenId in CrossRoundTokenItemIds)
        {
            AutoRescueSingleTokenToChest(carriedChest, tokenId);
        }
    }

    private void AutoRescueSingleTokenToChest(ChestState carriedChest, string tokenItemId)
    {
        if (!ContentRepository.TryGetItem(tokenItemId, out var tokenDef))
        {
            return;
        }

        var alreadyInChest = carriedChest.Inventory.Entries.Any(
            e => string.Equals(e.Definition.Id, tokenItemId, StringComparison.Ordinal));
        if (alreadyInChest)
        {
            return;
        }

        var hasInBag = State.Inventory.Entries.Any(
            e => string.Equals(e.Definition.Id, tokenItemId, StringComparison.Ordinal));
        var equippedInstance = State.Party.GetAllCharacters()
            .SelectMany(static m => new[]
            {
                m.GetEquipment(EquipmentSlotType.Weapon),
                m.GetEquipment(EquipmentSlotType.Armor),
                m.GetEquipment(EquipmentSlotType.Accessory),
                m.GetEquipment(EquipmentSlotType.Book),
                m.GetEquipment(EquipmentSlotType.Title),
            })
            .FirstOrDefault(eq => eq is not null && string.Equals(eq.Definition.Id, tokenItemId, StringComparison.Ordinal));

        if (!hasInBag && equippedInstance is null)
        {
            return;
        }

        if (equippedInstance is not null)
        {
            carriedChest.Inventory.AddEquipmentInstance(equippedInstance);
        }
        else if (tokenDef is Game.Core.Definitions.EquipmentDefinition eqDef)
        {
            var bagInst = State.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>()
                .FirstOrDefault(e => string.Equals(e.Definition.Id, tokenItemId, StringComparison.Ordinal));
            carriedChest.Inventory.AddEquipmentInstance(
                bagInst?.Equipment ?? State.EquipmentInstanceFactory.Create(eqDef));
        }
        else
        {
            carriedChest.Inventory.AddItem(tokenDef, 1);
        }
    }

    private void ReplaceState(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _session.ReplaceState(state);
        _session.Events.Publish(new SaveLoadedEvent());
    }
}
