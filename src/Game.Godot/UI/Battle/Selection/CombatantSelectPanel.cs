using Game.Application;
using Game.Core.Definitions;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI;

public partial class CombatantSelectPanel : JyPanel
{
	[Export]
	public PackedScene CharacterCardScene { get; set; } = null!;

	[Export]
	public string PreviewBattleId { get; set; } = string.Empty;

	private static readonly List<string> RememberedLineupIds = [];
	private static WeakReference<global::Game.Core.Model.GameState>? RememberedStateRef;

	private VirtualGrid _gridContainer = null!;
	private Label _titleLabel = null!;
	private Label _capacityLabel = null!;
	private Label _selectedCountLabel = null!;
	private Label _warningLabel = null!;
	private TextureButton _confirmButton = null!;
	private Label _confirmButtonLabel = null!;
	private Button? _quickFillButton;
	private Button? _clearOptionalButton;

	private readonly HashSet<string> _requiredIds = new(StringComparer.Ordinal);
	private readonly HashSet<string> _forbiddenIds = new(StringComparer.Ordinal);
	private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
	private string _battleId = string.Empty;
	private string _battleName = string.Empty;
	private int _deploySlotCount;
	private bool _isConfigured;
	private readonly TaskCompletionSource<IReadOnlyList<string>> _deploymentCompletion =
		new(TaskCreationOptions.RunContinuationsAsynchronously);
	private int PlayerTeam => GameRoot.Config.BattlePlayerTeam;

	public IReadOnlyList<string> SelectedCharacterIds => GetSelectedCharacterIds();

	public override void _Ready()
	{
		base._Ready();
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_capacityLabel = GetNode<Label>("%CapacityLabel");
		_selectedCountLabel = GetNode<Label>("%SelectedCountLabel");
		_warningLabel = GetNode<Label>("%WarningLabel");
		_confirmButton = GetNode<TextureButton>("%ConfirmButton");
		_confirmButtonLabel = GetNode<Label>("%ConfirmButtonLabel");
		_confirmButton.Pressed += ConfirmSelection;
		CreateQuickLineupButtons();

		if (!string.IsNullOrWhiteSpace(PreviewBattleId))
		{
			Configure(PreviewBattleId);
			return;
		}

		Refresh();
	}

	public void Configure(string battleId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(battleId);
		Configure(Game.ContentRepository.GetBattle(battleId));
	}

	public void Configure(BattleDefinition battle) => Configure(battle, EmptyForbiddenSet);

	public void Configure(BattleDefinition battle, IReadOnlySet<string> forbiddenCharacterIds)
	{
		ArgumentNullException.ThrowIfNull(battle);
		ArgumentNullException.ThrowIfNull(forbiddenCharacterIds);

		_battleId = battle.Id;
		_battleName = string.IsNullOrWhiteSpace(battle.Name) ? battle.Id : battle.Name;
		_deploySlotCount = CountPlayerDeploySlots(battle);
		_requiredIds.Clear();
		_forbiddenIds.Clear();
		_selectedIds.Clear();
		foreach (var forbiddenId in forbiddenCharacterIds)
		{
			if (!string.IsNullOrWhiteSpace(forbiddenId))
			{
				_forbiddenIds.Add(forbiddenId);
			}
		}

		foreach (var characterId in battle.RequiredCharacterIds)
		{
			if (string.IsNullOrWhiteSpace(characterId))
			{
				continue;
			}

			if (!Game.State.Party.ContainsMember(characterId))
			{
				continue;
			}

			_requiredIds.Add(characterId);
			_selectedIds.Add(characterId);
		}

		PrepopulatePreferredLineup();
		_isConfigured = true;
		Refresh();
	}

	private void PrepopulatePreferredLineup()
	{
		if (_deploySlotCount <= 0 || _selectedIds.Count >= _deploySlotCount)
		{
			return;
		}

		EnsureRememberedStateCurrent();
		foreach (var rememberedId in RememberedLineupIds)
		{
			if (_selectedIds.Count >= _deploySlotCount)
			{
				break;
			}

			if (!_forbiddenIds.Contains(rememberedId) && Game.State.Party.ContainsMember(rememberedId))
			{
				_selectedIds.Add(rememberedId);
			}
		}

		// Always fill any remaining empty slots (e.g. after a 1v1 solo fight or newly recruited teammates).
		AutoFillRemainingSlots();
	}

	private static void EnsureRememberedStateCurrent()
	{
		if (RememberedStateRef is null || !RememberedStateRef.TryGetTarget(out var prevState) || !ReferenceEquals(prevState, Game.State))
		{
			RememberedLineupIds.Clear();
			RememberedStateRef = new WeakReference<global::Game.Core.Model.GameState>(Game.State);
		}
	}

	private void AutoFillRemainingSlots()
	{
		foreach (var member in Game.State.Party.Members)
		{
			if (_selectedIds.Count >= _deploySlotCount)
			{
				break;
			}

			if (!_forbiddenIds.Contains(member.Id))
			{
				_selectedIds.Add(member.Id);
			}
		}
	}

	private void ClearOptionalSelections()
	{
		_selectedIds.RemoveWhere(id => !_requiredIds.Contains(id));
	}

	private void CreateQuickLineupButtons()
	{
		var parent = GetNodeOrNull<Control>("ContentRoot") ?? this;
		_quickFillButton = new Button
		{
			Name = "QuickFillButton",
			Text = "一键满编",
			Position = new Vector2(1468f, 608f),
			CustomMinimumSize = new Vector2(138f, 54f),
		};
		_quickFillButton.AddThemeFontSizeOverride("font_size", 26);
		_quickFillButton.Pressed += () =>
		{
			AutoFillRemainingSlots();
			_gridContainer.RefreshItems();
			RefreshFooter();
		};
		parent.AddChild(_quickFillButton);

		_clearOptionalButton = new Button
		{
			Name = "ClearOptionalButton",
			Text = "清空重选",
			Position = new Vector2(1616f, 608f),
			CustomMinimumSize = new Vector2(138f, 54f),
		};
		_clearOptionalButton.AddThemeFontSizeOverride("font_size", 26);
		_clearOptionalButton.Pressed += () =>
		{
			ClearOptionalSelections();
			_gridContainer.RefreshItems();
			RefreshFooter();
		};
		parent.AddChild(_clearOptionalButton);
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (!IsVisibleInTree() || !_isConfigured || @event is not InputEventKey { Pressed: true, Echo: false } key)
		{
			return;
		}

		if (key.Keycode is Key.Enter or Key.KpEnter or Key.Space && !_confirmButton.Disabled)
		{
			ConfirmSelection();
			GetViewport().SetInputAsHandled();
		}
	}

	public async Task<IReadOnlyList<string>> AwaitDeploymentAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_deploymentCompletion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _deploymentCompletion.Task;
	}

	public override void _ExitTree()
	{
		base._ExitTree();
		if (!_deploymentCompletion.Task.IsCompleted)
		{
			_deploymentCompletion.TrySetCanceled();
		}
	}

	private void Refresh()
	{
		if (!IsInsideTree() || !_isConfigured)
		{
			return;
		}

		_titleLabel.Text = string.IsNullOrWhiteSpace(_battleName)
			? "出战人物选择"
			: $"出战人物选择 - {_battleName}";

		var members = Game.State.Party.Members;
		_gridContainer.SetItems(members, CreateCard, (card, member, _) =>
		{
			var isRequired = _requiredIds.Contains(member.Id);
			card.Setup(member, _selectedIds.Contains(member.Id), isRequired,
				_forbiddenIds.Contains(member.Id) && !isRequired);
		});

		RefreshFooter();
	}

	private CombatantSelectCard CreateCard()
	{
		if (CharacterCardScene is null)
		{
			throw new InvalidOperationException("Combatant select card scene is not assigned.");
		}

		var instance = CharacterCardScene.Instantiate();
		if (instance is not CombatantSelectCard card)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Combatant select card scene root must be CombatantSelectCard.");
		}

		card.SelectionRequested += ToggleSelection;
		return card;
	}

	private void ToggleSelection(string characterId)
	{
		if (_requiredIds.Contains(characterId))
		{
			return;
		}

		if (_forbiddenIds.Contains(characterId))
		{
			RefreshFooter("该角色本轮不能重复出战。");
			return;
		}

		if (_selectedIds.Contains(characterId))
		{
			_selectedIds.Remove(characterId);
			_gridContainer.RefreshItems();
			RefreshFooter();
			return;
		}

		if (_selectedIds.Count >= _deploySlotCount)
		{
			RefreshFooter("出战人数已满。");
			return;
		}

		_selectedIds.Add(characterId);
		_gridContainer.RefreshItems();
		RefreshFooter();
	}

	private void ConfirmSelection()
	{
		var validationMessage = GetValidationMessage();
		if (!string.IsNullOrEmpty(validationMessage))
		{
			RefreshFooter(validationMessage);
			return;
		}

		var selected = GetSelectedCharacterIds();
		EnsureRememberedStateCurrent();
		var preservedTail = RememberedLineupIds
			.Where(id => !selected.Contains(id, StringComparer.Ordinal))
			.ToArray();
		RememberedLineupIds.Clear();
		RememberedLineupIds.AddRange(selected);
		RememberedLineupIds.AddRange(preservedTail);
		Game.Logger.Info($"Battle deployment selected for '{_battleId}': {string.Join(", ", selected)}");
		if (_deploymentCompletion.TrySetResult(selected))
		{
			QueueFree();
		}
	}

	private void RefreshFooter(string? transientWarning = null)
	{
		_capacityLabel.Text = $"可选择{_deploySlotCount}人";
		_selectedCountLabel.Text = $"已选择{_selectedIds.Count}人";

		var warning = transientWarning ?? GetValidationMessage();
		_warningLabel.Text = warning;
		_warningLabel.Visible = !string.IsNullOrWhiteSpace(warning);

		var canConfirm = string.IsNullOrEmpty(GetValidationMessage());
		_confirmButton.Disabled = !canConfirm;
		_confirmButton.Modulate = canConfirm ? Colors.White : new Color(0.55f, 0.55f, 0.55f, 0.8f);
		_confirmButtonLabel.Modulate = canConfirm ? Colors.White : new Color(0.75f, 0.75f, 0.75f, 1f);
	}

	private string GetValidationMessage()
	{
		if (_deploySlotCount <= 0)
		{
			return "当前战斗没有可部署的玩家位置。";
		}

		if (_requiredIds.Count > _deploySlotCount)
		{
			return "必选角色数量超过可部署人数。";
		}

		if (_selectedIds.Count == 0)
		{
			return "至少选择1名角色。";
		}

		if (_selectedIds.Any(selectedId => _forbiddenIds.Contains(selectedId) && !_requiredIds.Contains(selectedId)))
		{
			return "已选择角色中包含本轮禁选角色。";
		}

		if (_selectedIds.Count > _deploySlotCount)
		{
			return "已选择人数超过可部署人数。";
		}

		return string.Empty;
	}

	private IReadOnlyList<string> GetSelectedCharacterIds() =>
		Game.State.Party.Members
			.Where(member => _selectedIds.Contains(member.Id))
			.Select(member => member.Id)
			.ToArray();

	private int CountPlayerDeploySlots(BattleDefinition battle) =>
		battle.Participants.Count(participant =>
			participant.Team == PlayerTeam &&
			participant.PartyIndex is not null &&
			participant.CharacterId is null);

	private static IReadOnlySet<string> EmptyForbiddenSet { get; } = new HashSet<string>(StringComparer.Ordinal);
}
