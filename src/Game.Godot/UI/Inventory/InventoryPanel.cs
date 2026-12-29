using Game.Application;
using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Presentation.Items;
using Godot;

namespace Game.Godot.UI;

public partial class InventoryPanel : JyPanel
{
	[Export]
	public PackedScene InventoryItemBoxScene { get; set; } = null!;

	[Export]
	public PackedScene ItemTargetSelectionPanelScene { get; set; } = null!;

	private static readonly IReadOnlyList<ItemCategoryOption> Categories = ItemCatalogPresentation.Categories;

	private readonly List<IDisposable> _subscriptions = [];
	private readonly Dictionary<string, Button> _buttonsByCategoryKey = [];

	private VirtualGrid _gridContainer = null!;
	private Label _emptyLabel = null!;
	private Label _countLabel = null!;
	private ItemTagBar _tagBar = null!;
	private LineEdit? _searchInput;
	private Button? _sortButton;
	private string _searchKeyword = string.Empty;
	private int _sortModeIndex;
	private static readonly string[] SortModeLabels = ["排序：默认", "排序：品质", "排序：数量"];
	private ItemCategoryOption _selectedCategory = Categories[0];

	public override void _Ready()
	{
		base._Ready();
		_gridContainer = GetNode<VirtualGrid>("%VirtualGrid");
		_emptyLabel = GetNode<Label>("%EmptyLabel");
		_countLabel = GetNode<Label>("%CountLabel");
		_tagBar = GetNode<ItemTagBar>("%TagButtons");
		_tagBar.SelectionChanged += Refresh;

		CreateSearchAndSortToolbar();
		InitializeCategoryButtons();

		_subscriptions.Add(Game.Session.Events.Subscribe<InventoryChangedEvent>(OnInventoryChanged));
		_subscriptions.Add(Game.Session.Events.Subscribe<SaveLoadedEvent>(OnSaveLoaded));
		Refresh();
	}

	public override void _ExitTree()
	{
		foreach (var subscription in _subscriptions)
		{
			subscription.Dispose();
		}

		_subscriptions.Clear();
		base._ExitTree();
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
			button.CustomMinimumSize = new Vector2(200, category.ItemType is null ? 70 : 62);
			button.AddThemeFontSizeOverride("font_size", category.ItemType is null ? 50 : 34);
			button.Pressed += () => SelectCategory(category);
			container.AddChild(button);
			_buttonsByCategoryKey.Add(category.Key, button);
		}
	}

	private void Refresh()
	{
		var sourceEntries = Game.State.Inventory.Entries;
		_tagBar.SetItems(sourceEntries.Select(entry => entry.Definition), _selectedCategory.ItemType);
		UpdateCategoryButtons();
		var filtered = sourceEntries
			.Where(EntryMatchesSelectedCategory)
			.Where(EntryMatchesSearch);
		var entries = ApplySort(filtered).ToList();

		_countLabel.Text = $"{entries.Count} 项";
		_emptyLabel.Text = string.IsNullOrWhiteSpace(_searchKeyword) ? "当前分类下没有物品。" : "未找到匹配搜索关键词的物品。";
		_emptyLabel.Visible = entries.Count == 0;

		_gridContainer.SetItems(entries, CreateItemBox, (box, entry, _) => box.Setup(entry));
	}

	private void CreateSearchAndSortToolbar()
	{
		if (GetNodeOrNull<VBoxContainer>("ContentRoot/GoodsLayout") is not { } goodsLayout)
		{
			return;
		}

		var bar = new HBoxContainer
		{
			Name = "SearchSortToolbar",
			CustomMinimumSize = new Vector2(0f, 46f),
		};
		bar.AddThemeConstantOverride("separation", 12);

		var search = new LineEdit
		{
			PlaceholderText = "搜索名称 / 效果说明 / 装备词条…",
			ClearButtonEnabled = true,
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
			CustomMinimumSize = new Vector2(320f, 44f),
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
			CustomMinimumSize = new Vector2(168f, 44f),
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

	private bool EntryMatchesSelectedCategory(InventoryEntry entry) =>
		_tagBar.Matches(entry.Definition);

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
		var analysis = Game.ItemUseService.Analyze(entry);
		var action = new DetailPanelAction(
			analysis.IsSupported ? ResolveEntryActionLabel(entry) : "不可使用",
			analysis.IsSupported,
			() =>
			{
				ShowTargetSelectionPanel(entry);
				return Task.CompletedTask;
			});
		UIRoot.Instance.ShowInventoryEntryDetailPanel(entry, action);
	}

	private void ShowTargetSelectionPanel(InventoryEntry entry)
	{
		if (ItemTargetSelectionPanelScene is null)
		{
			throw new InvalidOperationException("ItemTargetSelectionPanelScene is not assigned.");
		}

		var instance = ItemTargetSelectionPanelScene.Instantiate();
		if (instance is not ItemTargetSelectionPanel panel)
		{
			instance.QueueFree();
			throw new InvalidOperationException("ItemTargetSelectionPanel scene root must be ItemTargetSelectionPanel.");
		}

		panel.Configure(entry);
		UIRoot.Instance.ShowModalPanel(panel);
	}

	private static string ResolveEntryActionLabel(InventoryEntry entry) =>
		entry.Definition.Type == ItemType.Equipment ? "装备" : "使用";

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

	private void OnInventoryChanged(InventoryChangedEvent _) => Refresh();

	private void OnSaveLoaded(SaveLoadedEvent _) => Refresh();

	private static void ClearChildren(Node parent)
	{
		foreach (var child in parent.GetChildren())
		{
			parent.RemoveChild(child);
			child.QueueFree();
		}
	}
}
