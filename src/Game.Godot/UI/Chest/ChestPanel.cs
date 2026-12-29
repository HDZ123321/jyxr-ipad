using Game.Application;
using Game.Application.Formatters;
using Game.Core.Model;
using Game.Godot.Resources;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public partial class ChestPanel : JyPanel
{
	[Export]
	public PackedScene ItemBoxScene { get; set; } = null!;

	private static readonly IReadOnlyList<ItemCategoryOption> Categories = ItemCatalogPresentation.Categories
		.Where(category => category.ItemType != ItemType.QuestItem)
		.ToList();

	private readonly Dictionary<string, Button> _buttonsByCategoryKey = [];
	private ChestMode _mode = ChestMode.Deposit;
	private ItemCategoryOption _selectedCategory = Categories[0];

	private Button _depositModeButton = null!;
	private Button _withdrawModeButton = null!;
	private Button _leaveButton = null!;
	private Button? _batchTransferButton;
	private CheckBox _quickTransferCheckBox = null!;
	private Label _titleLabel = null!;
	private Label _countLabel = null!;
	private Label _promptLabel = null!;
	private Label _capacityLabel = null!;
	private VirtualGrid _gridContainer = null!;
	private Label _emptyLabel = null!;
	private ItemTagBar _tagBar = null!;
	private LineEdit? _searchInput;
	private Button? _sortButton;
	private string _searchKeyword = string.Empty;
	private int _sortModeIndex;
	private static readonly string[] SortModeLabels = ["排序：默认", "排序：品质", "排序：数量"];
	private IDisposable? _saveLoadedSubscription;

	public override void _Ready()
	{
		base._Ready();
		GetNode<TextureRect>("%Background").Texture = AssetResolver.LoadTexture("场景.商店");
		_depositModeButton = GetNode<Button>("%DepositModeButton");
		_withdrawModeButton = GetNode<Button>("%WithdrawModeButton");
		_leaveButton = GetNode<Button>("%LeaveButton");
		_quickTransferCheckBox = GetNode<CheckBox>("%QuickTransferCheckBox");
		_titleLabel = GetNode<Label>("%TitleLabel");
		_countLabel = GetNode<Label>("%CountLabel");
		_promptLabel = GetNode<Label>("%PromptLabel");
		_capacityLabel = GetNode<Label>("%CapacityLabel");
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_tagBar = GetNode<ItemTagBar>("%TagButtons");
		_tagBar.SelectionChanged += Refresh;

		CreateSearchAndSortToolbar();
		InitializeCategoryButtons();

		_depositModeButton.Pressed += () => SelectMode(ChestMode.Deposit);
		_withdrawModeButton.Pressed += () => SelectMode(ChestMode.Withdraw);
		_leaveButton.Pressed += QueueFree;
		CreateBatchTransferButton();
		_saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => QueueFree());

		Refresh();
	}

	public override void _ExitTree()
	{
		_saveLoadedSubscription?.Dispose();
		_saveLoadedSubscription = null;
		base._ExitTree();
	}

	private void SelectMode(ChestMode mode)
	{
		_mode = mode;
		Refresh();
	}

	private void SelectCategory(ItemCategoryOption category)
	{
		_selectedCategory = category;
		_tagBar.ResetSelection();
		Refresh();
	}

	private void InitializeCategoryButtons()
	{
		var container = GetNode<VBoxContainer>("ContentRoot/CategoryButtons");
		var template = container.GetChildren().OfType<Button>().First();
		foreach (var child in container.GetChildren())
		{
			container.RemoveChild(child);
			child.QueueFree();
		}

		foreach (var category in Categories)
		{
			var button = (Button)template.Duplicate();
			button.Name = $"{category.Key}Button";
			button.UniqueNameInOwner = false;
			button.Text = category.DisplayName;
			button.CustomMinimumSize = new Vector2(200, category.ItemType is null ? 62 : 56);
			button.AddThemeFontSizeOverride("font_size", category.ItemType is null ? 42 : 30);
			button.Pressed += () => SelectCategory(category);
			container.AddChild(button);
			_buttonsByCategoryKey.Add(category.Key, button);
		}
	}

	private void Refresh()
	{
		UpdateModeButtons();

		var chest = Game.ChestService.Open();
		var sourceEntries = GetEntriesForCurrentMode();
		_tagBar.SetItems(sourceEntries.Select(entry => entry.Definition), _selectedCategory.ItemType);
		UpdateCategoryButtons();
		var filtered = sourceEntries
			.Where(EntryMatchesSelectedCategory)
			.Where(EntryMatchesSearch);
		var entries = ApplySort(filtered).ToList();

		_titleLabel.Text = "储物箱";
		_countLabel.Text = $"{entries.Count} 项";
		_promptLabel.Text = _mode == ChestMode.Deposit
			? "请问您存入什么物品？"
			: "请问您取出什么物品？";
		_capacityLabel.Text = $"当前总数 {chest.StoredItemCount}/{chest.Capacity}";
		_emptyLabel.Visible = entries.Count == 0;
		if (_batchTransferButton is not null)
		{
			_batchTransferButton.Text = _mode == ChestMode.Deposit ? "一键存入" : "一键全取";
			_batchTransferButton.Disabled = entries.Count == 0 ||
				(_mode == ChestMode.Deposit && chest.StoredItemCount >= chest.Capacity);
		}

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) =>
			box.SetupTransferEntry(entry, _mode == ChestMode.Deposit ? "存入" : "取出", CanSelectEntry(entry, chest)));
	}

	private IReadOnlyList<InventoryEntry> GetEntriesForCurrentMode() =>
		_mode == ChestMode.Deposit
			? Game.State.Inventory.Entries
			: Game.State.Chest.Inventory.Entries;

	private bool EntryMatchesSelectedCategory(InventoryEntry entry) =>
		_tagBar.Matches(entry.Definition);

	private bool CanSelectEntry(InventoryEntry entry, ChestView chest)
	{
		if (_mode == ChestMode.Withdraw)
		{
			return true;
		}

		return Game.ChestService.CanStore(entry.Definition) && chest.StoredItemCount < chest.Capacity;
	}

	private ShopItemBox CreateItemBox()
	{
		if (ItemBoxScene is null)
		{
			throw new InvalidOperationException("ItemBoxScene is not assigned.");
		}

		var instance = ItemBoxScene.Instantiate();
		if (instance is not ShopItemBox itemBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Chest item box scene root must be ShopItemBox.");
		}

		itemBox.InventoryEntrySelected += OnInventoryEntrySelected;
		return itemBox;
	}

	private void OnInventoryEntrySelected(InventoryEntry entry)
	{
		var chest = Game.ChestService.Open();
		var canTransfer = CanSelectEntry(entry, chest);
		if (_quickTransferCheckBox.ButtonPressed)
		{
			if (!canTransfer)
			{
				UIRoot.Instance.ShowSuggestion("当前不可存取。");
				return;
			}

			TransferEntry(entry);
			return;
		}

		var actionLabel = _mode == ChestMode.Deposit ? "存入" : "取出";
		UIRoot.Instance.ShowInventoryEntryDetailPanel(
			entry,
			new DetailPanelAction(
				canTransfer ? actionLabel : "不可存入",
				canTransfer,
				() =>
				{
					TransferEntry(entry);
					return Task.CompletedTask;
				}));
	}

	private void TransferEntry(InventoryEntry entry)
	{
		try
		{
			var result = _mode == ChestMode.Deposit
				? Game.ChestService.Deposit(entry)
				: Game.ChestService.Withdraw(entry);

			if (result.Success)
			{
				Game.Audio.PlaySfx("音效.装备");
				UIRoot.Instance.ShowToast(result.Message);
				Refresh();
				return;
			}

			UIRoot.Instance.ShowSuggestion(result.Message);
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Chest transfer failed.", exception);
			UIRoot.Instance.ShowSuggestion(exception.Message);
		}
	}

	private void UpdateModeButtons()
	{
		_depositModeButton.Disabled = _mode == ChestMode.Deposit;
		_withdrawModeButton.Disabled = _mode == ChestMode.Withdraw;
		_depositModeButton.Modulate = _mode == ChestMode.Deposit ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
		_withdrawModeButton.Modulate = _mode == ChestMode.Withdraw ? new Color(1.0f, 0.92f, 0.68f) : Colors.White;
	}

	private void CreateBatchTransferButton()
	{
		var btn = new Button
		{
			Name = "BatchTransferButton",
			Text = "一键存入",
			Position = new Vector2(618f, 60f),
			CustomMinimumSize = new Vector2(196f, 66f),
		};
		btn.AddThemeFontSizeOverride("font_size", 34);
		btn.Pressed += OnBatchTransferPressed;
		(GetNodeOrNull<Control>("ContentRoot") ?? this).AddChild(btn);
		_batchTransferButton = btn;
	}

	private void OnBatchTransferPressed()
	{
		var entries = ApplySort(GetEntriesForCurrentMode()
			.Where(EntryMatchesSelectedCategory)
			.Where(EntryMatchesSearch))
			.ToArray();
		if (entries.Length == 0)
		{
			UIRoot.Instance.ShowSuggestion("当前分类下没有可操作的物品。");
			return;
		}

		var movedUnits = 0;
		if (_mode == ChestMode.Withdraw)
		{
			foreach (var entry in entries)
			{
				var qty = entry is StackInventoryEntry stack ? stack.Quantity : 1;
				if (qty <= 0) continue;
				var res = Game.ChestService.Withdraw(entry, qty);
				if (res.Success) movedUnits += qty;
			}
		}
		else
		{
			var chest = Game.ChestService.Open();
			var remaining = chest.Capacity - chest.StoredItemCount;
			foreach (var entry in entries)
			{
				if (remaining <= 0) break;
				if (!Game.ChestService.CanStore(entry.Definition)) continue;
				var qty = entry is StackInventoryEntry stack ? Math.Min(stack.Quantity, remaining) : 1;
				if (qty <= 0) continue;
				var res = Game.ChestService.Deposit(entry, qty);
				if (res.Success)
				{
					movedUnits += qty;
					remaining -= qty;
				}
			}
		}

		if (movedUnits > 0)
		{
			Game.Audio.PlaySfx("音效.装备");
			UIRoot.Instance.ShowToast(_mode == ChestMode.Deposit
				? $"已批量存入 {movedUnits} 件物品"
				: $"已批量取出 {movedUnits} 件物品");
			Refresh();
		}
		else
		{
			UIRoot.Instance.ShowSuggestion(_mode == ChestMode.Deposit ? "储物箱已满或当前分类无允许存入的物品。" : "没有可取出的物品。");
		}
	}

	private void CreateSearchAndSortToolbar()
	{
		if (GetNodeOrNull<VBoxContainer>("ContentRoot/GoodsPanel/GoodsLayout") is not { } goodsLayout)
		{
			return;
		}

		var bar = new HBoxContainer
		{
			Name = "SearchSortToolbar",
			CustomMinimumSize = new Vector2(0f, 44f),
		};
		bar.AddThemeConstantOverride("separation", 12);

		var search = new LineEdit
		{
			PlaceholderText = "搜索名称 / 效果说明 / 装备词条…",
			ClearButtonEnabled = true,
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(280f, 42f),
		};
		search.AddThemeFontSizeOverride("font_size", 24);
		search.TextChanged += text =>
		{
			_searchKeyword = text?.Trim() ?? string.Empty;
			Refresh();
		};
		bar.AddChild(search);
		_searchInput = search;

		var sortBtn = new Button
		{
			Text = SortModeLabels[_sortModeIndex],
			CustomMinimumSize = new Vector2(168f, 42f),
		};
		sortBtn.AddThemeFontSizeOverride("font_size", 24);
		sortBtn.Pressed += () =>
		{
			_sortModeIndex = (_sortModeIndex + 1) % SortModeLabels.Length;
			sortBtn.Text = SortModeLabels[_sortModeIndex];
			Refresh();
		};
		bar.AddChild(sortBtn);
		_sortButton = sortBtn;

		goodsLayout.AddChild(bar);
		goodsLayout.MoveChild(bar, 0);
	}

	private bool EntryMatchesSearch(InventoryEntry entry)
	{
		if (string.IsNullOrWhiteSpace(_searchKeyword))
		{
			return true;
		}

		if (entry.Definition.Name.Contains(_searchKeyword, StringComparison.OrdinalIgnoreCase) ||
			(!string.IsNullOrWhiteSpace(entry.Definition.Description) &&
			 entry.Definition.Description.Contains(_searchKeyword, StringComparison.OrdinalIgnoreCase)))
		{
			return true;
		}

		if (entry is EquipmentInstanceInventoryEntry eqEntry && eqEntry.Equipment.ExtraAffixes.Count > 0)
		{
			foreach (var line in AffixFormatter.FormatEquipmentLinesCn(eqEntry.Equipment.ExtraAffixes, Game.ContentRepository))
			{
				if (line.Contains(_searchKeyword, StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}
		}

		return false;
	}

	private IEnumerable<InventoryEntry> ApplySort(IEnumerable<InventoryEntry> entries) =>
		_sortModeIndex switch
		{
			1 => entries
				.OrderByDescending(static e => e is EquipmentInstanceInventoryEntry eq
					? EquipmentAffixGroups.Count(eq.Equipment.ExtraAffixes)
					: 0)
				.ThenByDescending(static e => e.Definition.Level)
				.ThenByDescending(static e => e.Definition.Price)
				.ThenBy(static e => e.EntryNumber),
			2 => entries
				.OrderByDescending(static e => e is StackInventoryEntry stack ? stack.Quantity : 1)
				.ThenByDescending(static e => e.Definition.Price)
				.ThenBy(static e => e.EntryNumber),
			_ => entries.OrderBy(static e => e.EntryNumber),
		};

	private void UpdateCategoryButtons()
	{
		foreach (var category in Categories)
		{
			var button = _buttonsByCategoryKey[category.Key];
			var isSelected = category.Key == _selectedCategory.Key;
			button.Disabled = isSelected && _tagBar.SelectedTagId is null;
			button.Modulate = isSelected
				? new Color(1.0f, 0.92f, 0.68f)
				: Colors.White;
		}
	}

	private enum ChestMode
	{
		Deposit,
		Withdraw,
	}

}
