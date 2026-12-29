using Game.Application;
using Game.Core.Definitions;
using Godot;

namespace Game.Godot.Map;

public partial class MapScreen
{
	private LargeMapView _largeMapView = null!;
	private MapEnterResult? _currentLargeMapResult;
	private bool _isDeferringLargeMapTimeLighting;
	private bool _hasDeferredLargeMapTimeLighting;
	private Button? _locateHeroButton;
	private Button? _quickJumpToggleButton;
	private Control? _largeMapQuickBar;
	private PanelContainer? _quickJumpDrawer;
	private LineEdit? _quickJumpSearchInput;
	private VBoxContainer? _quickJumpListContainer;
	private string _quickJumpFilter = string.Empty;

	private void InitializeLargeMapNodes()
	{
		_largeMapView = GetNode<LargeMapView>("%LargeMapView");
		_largeMapView.LocationPressed += OnMapLocationRequested;
		_largeMapView.GestureStarted += () =>
		{
			_locationTooltipLayer.Dismiss();
			HideQuickJumpDrawer();
		};
		CreateLargeMapHelperControls();
	}

	private void FillLargeMap(MapEnterResult result)
	{
		_currentLargeMapResult = result;
		_largeMapView.ShowMap(result);
		ApplyLargeMapTimeLighting();
		RefreshQuickJumpControls();
	}

	private void ApplyLargeMapTimeLighting()
	{
		if (TryDeferLargeMapTimeLighting())
		{
			return;
		}

		ApplyLargeMapTimeLightingNow();
	}

	private void ApplyLargeMapTimeLightingNow()
	{
		var dimAlpha = _largeMapView.HasBackground
			? MapTimeLighting.GetDimAlpha(Game.State.Clock.TimeSlot)
			: 0f;
		_largeMapView.SetTimeDim(dimAlpha);
	}

	private void BeginLargeMapTimeLightingDeferral()
	{
		if (!_mapBigTab.Visible)
		{
			return;
		}

		_isDeferringLargeMapTimeLighting = true;
		_hasDeferredLargeMapTimeLighting = false;
	}

	private void EndLargeMapTimeLightingDeferral()
	{
		if (!_isDeferringLargeMapTimeLighting)
		{
			return;
		}

		var shouldApply = _hasDeferredLargeMapTimeLighting;
		_isDeferringLargeMapTimeLighting = false;
		_hasDeferredLargeMapTimeLighting = false;

		if (shouldApply)
		{
			ApplyLargeMapTimeLightingNow();
		}
	}

	private bool TryDeferLargeMapTimeLighting()
	{
		if (!_isDeferringLargeMapTimeLighting)
		{
			return false;
		}

		_hasDeferredLargeMapTimeLighting = true;
		return true;
	}

	private async Task PlayLargeMapInteractionMovementAsync(MapMovementResult? movement)
	{
		try
		{
			await PlayLargeMapPinMoveAsync(movement);
		}
		finally
		{
			if (GodotObject.IsInstanceValid(this))
			{
				EndLargeMapTimeLightingDeferral();
			}
		}
	}

	private async Task PlayLargeMapPinMoveAsync(MapMovementResult? movement)
	{
		if (movement is null ||
			!_mapBigTab.Visible ||
			_currentLargeMapResult is null ||
			!string.Equals(_currentLargeMapResult.Map.Id, movement.MapId, StringComparison.Ordinal))
		{
			return;
		}

		await _largeMapView.PlayHeroMovementAsync(
			movement,
			Game.Settings.LargeMapMovementAnimationEnabled);
		if (GodotObject.IsInstanceValid(this))
		{
			_currentLargeMapResult = _currentLargeMapResult with { HeroPosition = movement.To };
		}
	}

	private void CreateLargeMapHelperControls()
	{
		var bar = new HBoxContainer
		{
			Name = "LargeMapQuickBar",
			Position = new Vector2(28f, 1002f),
		};
		bar.AddThemeConstantOverride("separation", 12);

		var locateBtn = new Button
		{
			Text = "定位主角",
			CustomMinimumSize = new Vector2(156f, 52f),
			TooltipText = "将镜头移回主角所在位置（再点一次重置缩放）",
		};
		locateBtn.AddThemeFontSizeOverride("font_size", 24);
		locateBtn.Pressed += () =>
		{
			HideQuickJumpDrawer();
			_largeMapView.FocusHero();
		};
		bar.AddChild(locateBtn);
		_locateHeroButton = locateBtn;

		var jumpBtn = new Button
		{
			Text = "地点速查",
			CustomMinimumSize = new Vector2(190f, 52f),
			TooltipText = "快速搜索大地图地点或定位有新剧情（!）的地标",
		};
		jumpBtn.AddThemeFontSizeOverride("font_size", 24);
		jumpBtn.Pressed += ToggleQuickJumpDrawer;
		bar.AddChild(jumpBtn);
		_quickJumpToggleButton = jumpBtn;

		_mapBigTab.AddChild(bar);
		_largeMapQuickBar = bar;

		var drawer = new PanelContainer
		{
			Name = "LargeMapQuickJumpDrawer",
			Visible = false,
			Position = new Vector2(28f, 470f),
			Size = new Vector2(380f, 520f),
		};
		var style = new StyleBoxFlat
		{
			BgColor = new Color(0.10f, 0.08f, 0.06f, 0.94f),
			BorderColor = new Color(0.76f, 0.62f, 0.36f, 0.9f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 8,
			CornerRadiusTopRight = 8,
			CornerRadiusBottomLeft = 8,
			CornerRadiusBottomRight = 8,
			ContentMarginLeft = 14,
			ContentMarginRight = 14,
			ContentMarginTop = 12,
			ContentMarginBottom = 12,
		};
		drawer.AddThemeStyleboxOverride("panel", style);

		var vbox = new VBoxContainer();
		vbox.AddThemeConstantOverride("separation", 8);
		drawer.AddChild(vbox);

		var search = new LineEdit
		{
			PlaceholderText = "搜索地点名…",
			ClearButtonEnabled = true,
			CustomMinimumSize = new Vector2(0f, 42f),
		};
		search.AddThemeFontSizeOverride("font_size", 22);
		search.TextChanged += text =>
		{
			_quickJumpFilter = text?.Trim() ?? string.Empty;
			RebuildQuickJumpList();
		};
		vbox.AddChild(search);
		_quickJumpSearchInput = search;

		var scroll = new ScrollContainer
		{
			SizeFlagsVertical = SizeFlags.ExpandFill,
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
		};
		var list = new VBoxContainer
		{
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
		};
		list.AddThemeConstantOverride("separation", 6);
		scroll.AddChild(list);
		vbox.AddChild(scroll);
		_quickJumpListContainer = list;

		_mapBigTab.AddChild(drawer);
		_quickJumpDrawer = drawer;
	}

	private void ToggleQuickJumpDrawer()
	{
		if (_quickJumpDrawer is null)
		{
			return;
		}

		if (_quickJumpDrawer.Visible)
		{
			HideQuickJumpDrawer();
			return;
		}

		_locationTooltipLayer.Dismiss();
		RebuildQuickJumpList();
		_quickJumpDrawer.Show();
	}

	private void HideQuickJumpDrawer()
	{
		if (_quickJumpDrawer is { Visible: true })
		{
			_quickJumpDrawer.Hide();
		}
	}

	private void SetLargeMapHelpersVisible(bool visible)
	{
		if (_largeMapQuickBar is not null)
		{
			_largeMapQuickBar.Visible = visible;
		}
		if (!visible)
		{
			HideQuickJumpDrawer();
		}
	}

	private void RefreshQuickJumpControls()
	{
		if (_quickJumpToggleButton is null || _currentLargeMapResult is null)
		{
			return;
		}

		var activeEventCount = _currentLargeMapResult.Locations.Count(
			static loc => loc.Event?.RepeatMode == RepeatMode.Once);
		_quickJumpToggleButton.Text = activeEventCount > 0
			? $"地点速查 (! {activeEventCount})"
			: "地点速查";
		_quickJumpToggleButton.Modulate = activeEventCount > 0
			? new Color(1f, 0.93f, 0.58f)
			: Colors.White;

		if (_quickJumpDrawer is { Visible: true })
		{
			RebuildQuickJumpList();
		}
	}

	private void RebuildQuickJumpList()
	{
		if (_quickJumpListContainer is null || _currentLargeMapResult is null)
		{
			return;
		}

		ClearChildren(_quickJumpListContainer);
		var items = _currentLargeMapResult.Locations
			.Select(loc => (
				Entry: loc,
				DisplayName: MapEntityPresentation.ResolveLocationName(loc.Location),
				HasOnceEvent: loc.Event?.RepeatMode == RepeatMode.Once))
			.Where(item => string.IsNullOrWhiteSpace(_quickJumpFilter) ||
				item.DisplayName.Contains(_quickJumpFilter, StringComparison.OrdinalIgnoreCase))
			.OrderByDescending(static item => item.HasOnceEvent)
			.ThenBy(static item => item.DisplayName, StringComparer.Ordinal)
			.ToArray();

		foreach (var item in items)
		{
			var btn = new Button
			{
				Text = item.HasOnceEvent ? $"[!] {item.DisplayName}" : item.DisplayName,
				Alignment = HorizontalAlignment.Left,
				CustomMinimumSize = new Vector2(0f, 44f),
				SizeFlagsHorizontal = SizeFlags.ExpandFill,
			};
			btn.AddThemeFontSizeOverride("font_size", 22);
			if (item.HasOnceEvent)
			{
				btn.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.36f));
			}
			var locId = item.Entry.Location.Id;
			btn.Pressed += () =>
			{
				HideQuickJumpDrawer();
				_largeMapView.FocusLocation(locId);
			};
			_quickJumpListContainer.AddChild(btn);
		}
	}
}
