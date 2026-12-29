using Game.Core;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Application;

public sealed class WorldTriggerService
{
    private readonly GameSession _session;
    private readonly GameConditionExpressionService _conditions;
    private GameState? _pendingState;
    private GameState? _executingState;
    private readonly HashSet<string> _executedInCheck = new(StringComparer.Ordinal);
    private HashSet<string>? _sharedOnceTargetStoryIds;

    public WorldTriggerService(GameSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _conditions = new GameConditionExpressionService(session);
    }

    private GameState State => _session.State;

    public bool HasPendingCheck => ReferenceEquals(_pendingState, State);

    public void RequestCheck()
    {
        // Map commands inside a global event must not schedule that event again.
        if (!ReferenceEquals(_executingState, State))
        {
            if (!HasPendingCheck) _executedInCheck.Clear();
            _pendingState = State;
        }
    }

    public async Task<bool> ExecutePendingAsync(CancellationToken cancellationToken = default)
    {
        if (!HasPendingCheck || _executingState is not null || State.WorldTriggers.IsBlocked || !_session.Execution.CanSave)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _pendingState = null;
        var trigger = _session.ContentRepository.GetWorldTriggers().FirstOrDefault(candidate =>
            !_executedInCheck.Contains(candidate.Id) && !IsCompleted(candidate) && _conditions.Evaluate(candidate.When));
        if (trigger is null)
        {
            return false;
        }

        var executionState = State;
        using var execution = _session.Execution.Begin($"world trigger '{trigger.Id}'", cancellationToken);
        _executingState = executionState;
        try
        {
            await _session.StoryService.CommandDispatcher.ExecuteCallAsync(trigger.Action, execution.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if (execution.Outcome != StoryOutcome.Completed)
            {
                return false;
            }

            if (trigger.RepeatMode == RepeatMode.Once)
            {
                executionState.WorldTriggers.MarkCompleted(trigger.Id);
            }

            _executedInCheck.Add(trigger.Id);
            execution.Complete();
            _session.MapService.ReturnToMap(executionState, $"world trigger '{trigger.Id}' completed");
            _pendingState = executionState;
            return true;
        }
        finally
        {
            _executingState = null;
        }
    }

    public void Block() => State.WorldTriggers.Block();

    public void Unblock() => State.WorldTriggers.Unblock();

    private bool IsCompleted(WorldTriggerDefinition trigger)
    {
        if (trigger.RepeatMode != RepeatMode.Once)
        {
            return false;
        }

        if (State.WorldTriggers.IsCompleted(trigger.Id))
        {
            return true;
        }

        return TryGetTargetStoryId(trigger.Action, out var storyId) &&
               !GetSharedOnceTargetStoryIds().Contains(storyId) &&
               State.Story.IsStoryCompleted(storyId);
    }

    private HashSet<string> GetSharedOnceTargetStoryIds()
    {
        if (_sharedOnceTargetStoryIds is not null)
        {
            return _sharedOnceTargetStoryIds;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var shared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in _session.ContentRepository.GetWorldTriggers())
        {
            if (candidate.RepeatMode != RepeatMode.Once || !TryGetTargetStoryId(candidate.Action, out var storyId))
            {
                continue;
            }

            if (!seen.Add(storyId))
            {
                shared.Add(storyId);
            }
        }

        _sharedOnceTargetStoryIds = shared;
        return shared;
    }

    private static bool TryGetTargetStoryId(ParsedCall action, out string storyId)
    {
        if (string.Equals(action.Root.Name, "story", StringComparison.Ordinal) &&
            action.Root.Arguments.Count == 1 &&
            action.Root.Arguments[0] is LiteralExpressionSyntax
            {
                Value.Kind: ExpressionValueKind.String,
                Value.Text: { Length: > 0 } target,
            })
        {
            storyId = target;
            return true;
        }

        storyId = string.Empty;
        return false;
    }
}
