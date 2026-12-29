using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterEquipmentSelectionPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	private VirtualGrid _gridContainer = null!;
	private Label _titleLabel = null!;
	private Label _emptyLabel = null!;
	private Label _hintLabel = null!;
	private Button? _viewCurrentButton;
	private Button? _unequipCurrentButton;

	private string _characterId = string.Empty;
	private EquipmentSlotType _slotType;
	private IDisposable? _saveLoadedSubscription;

	public override void _Ready()
	{
		base._Ready();
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_hintLabel = GetNode<Label>("%HintLabel");
		_viewCurrentButton = CreateViewCurrentButton();
		_unequipCurrentButton = CreateUnequipCurrentButton();
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());
		Refresh();
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
	}

	public void Configure(string characterId, EquipmentSlotType slotType)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(characterId);
		_characterId = characterId;
		_slotType = slotType;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || string.IsNullOrWhiteSpace(_characterId))
		{
			return;
		}

		var character = Game.State.Party.GetMember(_characterId);
		var equipped = character.GetEquipment(_slotType);
		var entries = Game.State.Inventory.Entries
			.Where(IsMatchingEquipmentSlot)
			.Where(entry => Game.ItemUseService.AnalyzeTarget(entry, character).CanUse)
			.OrderBy(entry => entry.EntryNumber)
			.ToList();

		_titleLabel.Text = $"选择{FormatSlotName(_slotType)}";
		_hintLabel.Text = equipped is null
			? $"为【{character.Name}】选择可装备的{FormatSlotName(_slotType)}。"
			: $"当前穿戴：【{equipped.Definition.Name}】 · 点击候选装备可同屏对比词条并一键替换。";
		if (_viewCurrentButton is not null)
		{
			_viewCurrentButton.Visible = equipped is not null;
		}
		if (_unequipCurrentButton is not null)
		{
			_unequipCurrentButton.Visible = equipped is not null;
			_unequipCurrentButton.Text = equipped is null ? "卸下" : $"卸下【{equipped.Definition.Name}】";
		}
		_emptyLabel.Visible = entries.Count == 0;

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) => box.Setup(entry));
	}

	private bool IsMatchingEquipmentSlot(InventoryEntry entry) =>
		entry.Definition is EquipmentDefinition equipment &&
		equipment.SlotType == _slotType;

	private InventoryItemBox CreateItemBox()
	{
		if (InventoryItemBoxScene is null)
		{
			throw new InvalidOperationException("InventoryItemBoxScene is not assigned.");
		}

		var instance = InventoryItemBoxScene.Instantiate();
		if (instance is not InventoryItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("InventoryItemBox scene root must be InventoryItemBox.");
		}

		itemBox.EntrySelected += OnEntrySelected;
		return itemBox;
	}

	private void OnEntrySelected(InventoryEntry entry)
	{
		var character = Game.State.Party.GetMember(_characterId);
		var equipped = character.GetEquipment(_slotType);
		var candidate = Game.ItemUseService.AnalyzeTarget(entry, character);
		Control? detailPanel = null;
		var actionLabel = !candidate.CanUse
			? "不可装备"
			: (equipped is null ? "装备" : "替换装备");
		var action = new DetailPanelAction(
			actionLabel,
			candidate.CanUse,
			() => EquipEntryAsync(entry, detailPanel),
			CloseAfterExecute: false);
		detailPanel = UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, action, equipped);
	}

	private Button CreateViewCurrentButton()
	{
		var btn = new Button
		{
			Name = "ViewCurrentButton",
			Text = "查看当前装备",
			Visible = false,
			Position = new Vector2(1144f, 84f),
			CustomMinimumSize = new Vector2(220f, 54f),
		};
		btn.AddThemeFontSizeOverride("font_size", 26);
		btn.Pressed += OnViewCurrentPressed;
		(GetNodeOrNull<Control>("ContentRoot") ?? this).AddChild(btn);
		return btn;
	}

	private void OnViewCurrentPressed()
	{
		if (string.IsNullOrWhiteSpace(_characterId))
		{
			return;
		}

		var character = Game.State.Party.GetMember(_characterId);
		if (character.GetEquipment(_slotType) is { } equipped)
		{
			UIRoot.Instance.ShowEquipmentDetailPanel(equipped);
		}
	}

	private Button CreateUnequipCurrentButton()
	{
		var btn = new Button
		{
			Name = "UnequipCurrentButton",
			Text = "卸下当前装备",
			Visible = false,
			Position = new Vector2(1380f, 84f),
			CustomMinimumSize = new Vector2(280f, 54f),
		};
		btn.AddThemeFontSizeOverride("font_size", 26);
		btn.Pressed += OnUnequipCurrentPressed;
		(GetNodeOrNull<Control>("ContentRoot") ?? this).AddChild(btn);
		return btn;
	}

	private void OnUnequipCurrentPressed()
	{
		if (string.IsNullOrWhiteSpace(_characterId))
		{
			return;
		}

		var character = Game.State.Party.GetMember(_characterId);
		if (character.GetEquipment(_slotType) is null)
		{
			return;
		}

		try
		{
			var unequipped = Game.InventoryService.UnequipToInventory(character, _slotType);
			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast($"卸下【{unequipped.Definition.Name}】");
			QueueFree();
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Unequipping current equipment from selection panel failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
	}

	private async Task EquipEntryAsync(InventoryEntry entry, Control? detailPanel)
	{
		try
		{
			var result = await Game.ItemUseService.UseAsync(entry, _characterId);
			if (!result.Success)
			{
				UIRoot.Instance.ShowSuggestion(result.Message);
				return;
			}

			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast(result.Message);
			if (detailPanel is not null && GodotObject.IsInstanceValid(detailPanel))
			{
				detailPanel.QueueFree();
			}

			QueueFree();
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Equipping character equipment failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
	}

	private static string FormatSlotName(EquipmentSlotType slotType) =>
		slotType switch
		{
			EquipmentSlotType.Weapon => "武器",
			EquipmentSlotType.Armor => "防具",
			EquipmentSlotType.Accessory => "饰品",
			EquipmentSlotType.Book => "法宝/经书",
			EquipmentSlotType.Title => "称号",
			_ => slotType.ToString(),
		};
}
