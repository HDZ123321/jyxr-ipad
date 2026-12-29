using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Story;

public partial class StoryDialoguePanel : Control
{
	private const double TypewriterCharactersPerSecond = 36d;
	private const double HoldFastForwardDelaySeconds = 0.32d;
	private const double HoldFastForwardIntervalSeconds = 0.055d;
	private TaskCompletionSource<bool>? _completionSource;
	private string _speaker = string.Empty;
	private string _text = string.Empty;
	private AvatarBox _avatarBox = null!;
	private Label _speakerLabel = null!;
	private RichTextLabel _contentLabel = null!;
	private Control _contentViewport = null!;
	private readonly List<DialoguePage> _pages = [];
	private int _pageIndex;
	private Button _skipButton = null!;
	private Button? _historyButton;
	private Control? _historyOverlay;
	private RichTextLabel? _historyContentLabel;
	private bool _isTyping;
	private bool _isSkipping;
	private bool _isPointerHeld;
	private double _pointerHeldDuration;
	private double _holdFastForwardCooldown;
	private double _typewriterProgress;
	private int _typewriterTargetCharacters;
	private sealed record DialoguePage(float Offset, int Start, int End);

	internal Func<IReadOnlyList<StoryHistoryEntry>>? HistoryProvider { get; set; }

	public int PresentationVersion { get; private set; }

	public override void _Ready()
	{
		_avatarBox = GetNode<AvatarBox>("%AvatarBox");
		_speakerLabel = GetNode<Label>("%SpeakerLabel");
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		_contentViewport = GetNode<Control>("%ContentViewport");
		_skipButton = GetNode<Button>("%SkipButton");

		_skipButton.Pressed += RequestSkip;
		CreateHistoryControls();
		SetProcess(false);
		Apply();
	}

	public override void _Process(double delta)
	{
		if (_isPointerHeld && !Input.IsMouseButtonPressed(MouseButton.Left))
		{
			EndPointerHold();
		}

		if (_isPointerHeld && Visible && _completionSource is { Task.IsCompleted: false })
		{
			_pointerHeldDuration += delta;
			if (_pointerHeldDuration >= HoldFastForwardDelaySeconds)
			{
				_holdFastForwardCooldown -= delta;
				if (_holdFastForwardCooldown <= 0d)
				{
					_holdFastForwardCooldown = HoldFastForwardIntervalSeconds;
					Advance();
				}
			}
		}

		if (!_isTyping)
		{
			if (!_isPointerHeld)
			{
				SetProcess(false);
			}
			return;
		}

		_typewriterProgress += delta * TypewriterCharactersPerSecond;
		var visibleCharacters = Math.Min(
			_typewriterTargetCharacters,
			Math.Max(1, (int)Math.Floor(_typewriterProgress)));
		_contentLabel.VisibleCharacters = _pages[_pageIndex].Start + visibleCharacters;

		if (visibleCharacters >= _typewriterTargetCharacters)
		{
			RevealCurrentPage();
		}
	}

	public override void _GuiInput(InputEvent @event)
	{
		OnAdvanceGuiInput(@event);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!Visible || _completionSource is null || _completionSource.Task.IsCompleted)
		{
			return;
		}

		if (IsHistoryOverlayVisible)
		{
			if (@event.IsActionPressed("ui_cancel") ||
				(@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.L }))
			{
				HideHistoryOverlay();
				AcceptEvent();
			}
			return;
		}

		if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.L })
		{
			ShowHistoryOverlay();
			AcceptEvent();
			return;
		}

		if (@event.IsActionPressed("ui-ctrl"))
		{
			Complete();
			AcceptEvent();
			return;
		}

		if (@event.IsActionPressed("ui_accept") ||
			@event.IsActionPressed("ui_select") ||
			@event.IsActionPressed("ui_text_submit"))
		{
			Advance();
			AcceptEvent();
		}
	}

	public async Task ShowAsync(string? speaker, string? text, CancellationToken cancellationToken = default)
	{
		Configure(speaker, text);
		var version = PresentationVersion;
		try
		{
			await AwaitCompletionAsync(cancellationToken);
		}
		finally
		{
			_ = HideWhenIdleAsync(version);
		}
	}

	private async Task HideWhenIdleAsync(int version)
	{
		if (!IsInsideTree())
		{
			return;
		}

		await ToSignal(GetTree().CreateTimer(0.01d), SceneTreeTimer.SignalName.Timeout);
		if (GodotObject.IsInstanceValid(this) && IsInsideTree() && PresentationVersion == version)
		{
			HidePanel();
		}
	}

	private void Configure(string? speaker, string? text)
	{
		_completionSource?.TrySetCanceled();
		_speaker = speaker?.Trim() ?? string.Empty;
		_text = text ?? string.Empty;
		_completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
		PresentationVersion += 1;

		if (_isSkipping)
		{
			_completionSource.TrySetResult(true);
			HidePanel();
			return;
		}

		if (IsInsideTree())
		{
			Apply();
		}

		Show();
	}

	private async Task AwaitCompletionAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var completion = _completionSource;
		if (completion is null)
		{
			throw new InvalidOperationException("Dialogue panel must be configured before awaiting completion.");
		}

		using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
		if (!completion.Task.IsCompleted && Input.IsActionPressed("ui-ctrl"))
		{
			await ToSignal(GetTree().CreateTimer(0.1d), SceneTreeTimer.SignalName.Timeout);
			return;
		}

		await completion.Task;
	}

	private void Apply()
	{
		if (!IsInsideTree())
		{
			return;
		}

		var (displayName, portrait) = AssetResolver.ResolveSpeakerPresentation(_speaker);
		var hasSpeaker = !string.IsNullOrWhiteSpace(displayName);

		_avatarBox.Visible = portrait is not null;
		_avatarBox.SetAvatarTexture(portrait);
		_speakerLabel.Visible = hasSpeaker;
		_speakerLabel.Text = displayName;
		_contentLabel.Text = _text;
		_skipButton.Text = "跳过";
		BuildPages();
		ShowPage(0);
	}

	private void BuildPages()
	{
		_pages.Clear();
		_contentLabel.VisibleCharacters = -1;
		_contentLabel.Position = Vector2.Zero;
		_contentLabel.Size = _contentViewport.Size;
		var lineCount = _contentLabel.GetLineCount();
		var characterCount = _contentLabel.GetTotalCharacterCount();
		var firstLine = 0;
		while (firstLine < lineCount)
		{
			var offset = _contentLabel.GetLineOffset(firstLine);
			var nextLine = firstLine + 1;
			while (nextLine < lineCount &&
				_contentLabel.GetLineOffset(nextLine) - offset + _contentLabel.GetLineHeight(nextLine)
				<= _contentViewport.Size.Y)
			{
				nextLine++;
			}

			var start = firstLine == 0 ? 0 : _contentLabel.GetLineRange(firstLine).X;
			var end = nextLine < lineCount ? _contentLabel.GetLineRange(nextLine).X : characterCount;
			_pages.Add(new DialoguePage(offset, start, end));
			firstLine = nextLine;
		}

		if (_pages.Count == 0)
		{
			_pages.Add(new DialoguePage(0, 0, 0));
		}

		// Keep one shaped document so BBCode spans and wrapping survive page changes.
		_contentLabel.Size = new Vector2(_contentViewport.Size.X,
			Math.Max(_contentViewport.Size.Y, _contentLabel.GetContentHeight()));
	}

	private void ShowPage(int index)
	{
		_pageIndex = index;
		_contentLabel.Position = new Vector2(0, -_pages[index].Offset);

		if (_completionSource is null || _pages[index].End == _pages[index].Start)
		{
			RevealCurrentPage();
			return;
		}

		if (global::Game.Godot.Game.Settings.DialogueTypewriterEnabled)
		{
			StartTypewriter();
			return;
		}

		RevealCurrentPage();
	}

	private void OnAdvanceGuiInput(InputEvent @event)
	{
		if (IsHistoryOverlayVisible)
		{
			return;
		}

		if (@event is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true })
		{
			ShowHistoryOverlay();
			AcceptEvent();
			return;
		}

		// Note: Godot's emulate_mouse_from_touch=true synthesizes InputEventMouseButton(Left) for touch taps;
		// handling both ScreenTouch and MouseButton would double-fire Advance() on iPad/Android and skip lines.
		if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouseBtn)
		{
			if (mouseBtn.Pressed)
			{
				BeginPointerHold();
				Advance();
				AcceptEvent();
			}
			else
			{
				EndPointerHold();
			}
		}
	}

	private void BeginPointerHold()
	{
		_isPointerHeld = true;
		_pointerHeldDuration = 0d;
		_holdFastForwardCooldown = 0d;
		SetProcess(true);
	}

	private void EndPointerHold()
	{
		_isPointerHeld = false;
		_pointerHeldDuration = 0d;
		_holdFastForwardCooldown = 0d;
		if (!_isTyping)
		{
			SetProcess(false);
		}
	}

	private void StartTypewriter()
	{
		_typewriterProgress = 0d;
		_typewriterTargetCharacters = _pages[_pageIndex].End - _pages[_pageIndex].Start;
		_contentLabel.VisibleCharacters = _pages[_pageIndex].Start;
		_isTyping = true;
		SetProcess(true);
	}

	private void RevealCurrentPage()
	{
		_isTyping = false;
		if (!_isPointerHeld)
		{
			SetProcess(false);
		}
		_contentLabel.VisibleCharacters = _pages.Count == 0 ? 0 : _pages[_pageIndex].End;
	}

	private void Advance()
	{
		if (!Visible || IsHistoryOverlayVisible || _completionSource is null || _completionSource.Task.IsCompleted)
		{
			return;
		}

		if (_isTyping)
		{
			RevealCurrentPage();
			return;
		}

		if (_pageIndex + 1 < _pages.Count)
		{
			ShowPage(_pageIndex + 1);
			return;
		}

		Complete();
	}

	private void RequestSkip()
	{
		if (IsHistoryOverlayVisible)
		{
			return;
		}

		_isSkipping = true;
		Complete();
	}

	public void StopSkipping() => _isSkipping = false;

	private void Complete()
	{
		RevealCurrentPage();
		_completionSource?.TrySetResult(true);
	}

	public void ResetImmediate()
	{
		var completion = _completionSource;
		_completionSource = null;
		PresentationVersion += 1;
		StopSkipping();
		HidePanel();
		completion?.TrySetCanceled();
	}

	public override void _ExitTree()
	{
		_completionSource?.TrySetCanceled();
		_completionSource = null;
	}

	public void HidePanel()
	{
		HideHistoryOverlay();
		EndPointerHold();
		RevealCurrentPage();
		Hide();
		_avatarBox.SetAvatarTexture(null);
	}

	private bool IsHistoryOverlayVisible => _historyOverlay is { Visible: true };

	private void CreateHistoryControls()
	{
		var contentRoot = GetNodeOrNull<Control>("ContentRoot") ?? this;
		var historyBtn = new Button
		{
			Name = "HistoryButton",
			Text = "回顾",
			Flat = true,
			Position = new Vector2(1176f, 564f),
			Size = new Vector2(165f, 60f),
			Scale = _skipButton.Scale,
			TooltipText = "查看最近剧情对话记录（快捷键 L / 鼠标上滚轮）",
		};
		var skipFontSize = _skipButton.GetThemeFontSize("font_size");
		if (skipFontSize > 0)
		{
			historyBtn.AddThemeFontSizeOverride("font_size", skipFontSize);
		}
		historyBtn.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
		historyBtn.AddThemeConstantOverride("outline_size", 4);
		historyBtn.Pressed += ShowHistoryOverlay;
		contentRoot.AddChild(historyBtn);
		_historyButton = historyBtn;

		var overlay = new ColorRect
		{
			Name = "HistoryOverlay",
			Visible = false,
			Color = new Color(0.05f, 0.04f, 0.03f, 0.86f),
			MouseFilter = MouseFilterEnum.Stop,
		};
		overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		overlay.GuiInput += @event =>
		{
			if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
			{
				HideHistoryOverlay();
				overlay.AcceptEvent();
			}
		};

		var card = new PanelContainer
		{
			LayoutMode = 1,
			AnchorsPreset = (int)LayoutPreset.Center,
			AnchorLeft = 0.5f,
			AnchorRight = 0.5f,
			AnchorTop = 0.5f,
			AnchorBottom = 0.5f,
			OffsetLeft = -680f,
			OffsetRight = 680f,
			OffsetTop = -430f,
			OffsetBottom = 430f,
		};
		var style = new StyleBoxFlat
		{
			BgColor = new Color(0.12f, 0.09f, 0.07f, 0.96f),
			BorderColor = new Color(0.76f, 0.62f, 0.36f, 0.9f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 10,
			CornerRadiusTopRight = 10,
			CornerRadiusBottomLeft = 10,
			CornerRadiusBottomRight = 10,
			ContentMarginLeft = 28,
			ContentMarginRight = 28,
			ContentMarginTop = 20,
			ContentMarginBottom = 22,
		};
		card.AddThemeStyleboxOverride("panel", style);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 14);
		card.AddChild(vbox);

		var header = new HBoxContainer();
		var title = new Label
		{
			Text = "剧情回顾",
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
		};
		title.AddThemeFontSizeOverride("font_size", 36);
		title.AddThemeColorOverride("font_color", new Color(0.96f, 0.88f, 0.66f));
		header.AddChild(title);

		var closeBtn = new Button
		{
			Text = "关闭 (Esc)",
			CustomMinimumSize = new Vector2(156f, 48f),
		};
		closeBtn.AddThemeFontSizeOverride("font_size", 24);
		closeBtn.Pressed += HideHistoryOverlay;
		header.AddChild(closeBtn);
		vbox.AddChild(header);

		var rich = new RichTextLabel
		{
			BbcodeEnabled = true,
			ScrollActive = true,
			ScrollFollowing = true,
			SelectionEnabled = true,
			SizeFlagsVertical = SizeFlags.ExpandFill,
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
		};
		rich.AddThemeFontSizeOverride("normal_font_size", 28);
		rich.AddThemeColorOverride("default_color", new Color(0.93f, 0.90f, 0.84f));
		vbox.AddChild(rich);

		overlay.AddChild(card);
		AddChild(overlay);
		_historyOverlay = overlay;
		_historyContentLabel = rich;
	}

	private void ShowHistoryOverlay()
	{
		if (_historyOverlay is null || _historyContentLabel is null)
		{
			return;
		}

		EndPointerHold();
		var entries = HistoryProvider?.Invoke() ?? [];
		if (entries.Count == 0)
		{
			_historyContentLabel.Text = "[color=#998b74]暂无剧情对话记录。[/color]";
		}
		else
		{
			var sb = new System.Text.StringBuilder(entries.Count * 64);
			foreach (var entry in entries)
			{
				var speakerColor = entry.Speaker == "选择" ? "#7fe08a" : "#f2cf7e";
				sb.Append("[color=").Append(speakerColor).Append("]【")
					.Append(entry.Speaker).Append("】[/color] ")
					.Append(entry.Text).Append("\n\n");
			}
			_historyContentLabel.Text = sb.ToString();
		}

		_historyOverlay.Show();
		_historyOverlay.MoveToFront();
		_historyContentLabel.ScrollToLine(Math.Max(0, _historyContentLabel.GetLineCount() - 1));
	}

	private void HideHistoryOverlay()
	{
		_historyOverlay?.Hide();
	}
}
