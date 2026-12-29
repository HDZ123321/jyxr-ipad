using Game.Core.Story;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Story;

internal sealed record StoryHistoryEntry(string Speaker, string Text);

internal sealed class StoryPresentationCoordinator
{
	private const int MaxHistoryEntries = 80;
	private readonly StoryDialoguePanel _dialogue;
	private readonly StoryChoicePanel _regularChoices;
	private readonly StoryChoicePanel _boldChoices;
	private readonly StoryIntertitlePanel _intertitle;
	private readonly StoryVideoPlayer _video;
	private readonly StoryVisualEffects _effects;
	private readonly List<StoryHistoryEntry> _history = [];

	public StoryPresentationCoordinator(
		StoryDialoguePanel dialogue,
		StoryChoicePanel regularChoices,
		StoryChoicePanel boldChoices,
		StoryIntertitlePanel intertitle,
		StoryVideoPlayer video,
		StoryVisualEffects effects)
	{
		_dialogue = dialogue;
		_regularChoices = regularChoices;
		_boldChoices = boldChoices;
		_intertitle = intertitle;
		_video = video;
		_effects = effects;
		_dialogue.HistoryProvider = () => _history;
	}

	public void ClearHistory() => _history.Clear();

	public Task ShowDialogueAsync(string speaker, string text, CancellationToken cancellationToken = default)
	{
		RecordHistory(ResolveSpeakerDisplayName(speaker), text);
		return _dialogue.ShowAsync(speaker, text, cancellationToken);
	}

	public Task ShowIntertitleAsync(
		string text,
		string position = "center",
		string mode = "typewriter",
		double speed = 36d,
		CancellationToken cancellationToken = default)
	{
		RecordHistory("字幕", text);
		_dialogue.HidePanel();
		_regularChoices.HidePanel();
		_boldChoices.HidePanel();
		return _intertitle.ShowAsync(text, position, mode, speed, cancellationToken);
	}

	public Task ShowVideoAsync(VideoStream stream, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(stream);
		_dialogue.HidePanel();
		_regularChoices.HidePanel();
		_boldChoices.HidePanel();
		_intertitle.ResetImmediate();
		return _video.PlayAsync(stream, cancellationToken);
	}

	public async Task<int> ShowChoicesAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style = ChoiceStyle.Regular,
		CancellationToken cancellationToken = default)
	{
		return await ShowChoicesCoreAsync(speaker, prompt, options, style, false, cancellationToken)
			?? throw new InvalidOperationException("A required choice must return a selection.");
	}

	public Task<int?> ShowCancelableChoicesAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style = ChoiceStyle.Regular,
		CancellationToken cancellationToken = default) =>
		ShowChoicesCoreAsync(speaker, prompt, options, style, true, cancellationToken);

	private async Task<int?> ShowChoicesCoreAsync(
		string? speaker,
		string prompt,
		IReadOnlyList<string> options,
		ChoiceStyle style,
		bool allowCancel,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(options);
		if (options.Count == 0 && !allowCancel)
		{
			throw new InvalidOperationException("Choices cannot be empty.");
		}

		if (!string.IsNullOrWhiteSpace(prompt))
		{
			RecordHistory(ResolveSpeakerDisplayName(speaker), prompt);
		}

		_dialogue.StopSkipping();
		_dialogue.HidePanel();
		_regularChoices.HidePanel();
		_boldChoices.HidePanel();

		var dialog = GetStoryChoicePanel(style);
		var selected = await dialog.ShowAsync(speaker, prompt, options, allowCancel, cancellationToken);
		if (selected is int idx && idx >= 0 && idx < options.Count)
		{
			RecordHistory("选择", $"▸ {options[idx]}");
		}

		return selected;
	}

	private StoryChoicePanel GetStoryChoicePanel(ChoiceStyle style) => style switch
	{
		ChoiceStyle.Regular => _regularChoices,
		ChoiceStyle.Bold => _boldChoices,
		_ => throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported story choice style."),
	};

	public void Reset()
	{
		_dialogue.ResetImmediate();
		_regularChoices.HidePanel();
		_boldChoices.HidePanel();
		_video.ResetImmediate();
		_intertitle.ResetImmediate();
		_effects.ResetImmediate();
	}

	private void RecordHistory(string speaker, string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}

		var normalizedSpeaker = string.IsNullOrWhiteSpace(speaker) ? "旁白" : speaker.Trim();
		var normalizedText = text.Trim();
		if (_history.Count > 0 &&
			_history[^1].Speaker == normalizedSpeaker &&
			_history[^1].Text == normalizedText)
		{
			return;
		}

		_history.Add(new StoryHistoryEntry(normalizedSpeaker, normalizedText));
		if (_history.Count > MaxHistoryEntries)
		{
			_history.RemoveAt(0);
		}
	}

	private static string ResolveSpeakerDisplayName(string? speaker)
	{
		if (string.IsNullOrWhiteSpace(speaker))
		{
			return "旁白";
		}

		var (displayName, _) = AssetResolver.ResolveSpeakerPresentation(speaker.Trim());
		return string.IsNullOrWhiteSpace(displayName) ? "旁白" : displayName;
	}
}
