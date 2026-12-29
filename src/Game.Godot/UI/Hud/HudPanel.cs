using System.Linq;
using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class HudPanel : Control
{
	private Control _topBar = null!;
	private Control _bottomRight = null!;
	private float _baseTopBarLeft;
	private float _baseTopBarTop;
	private float _baseTopBarRight;
	private float _baseTopBarBottom;
	private float _baseBottomRightLeft;
	private float _baseBottomRightTop;
	private float _baseBottomRightRight;
	private float _baseBottomRightBottom;
	private Label _mapLabel = null!;
	private Label _dateTimeLabel = null!;
	private Label _silverLabel = null!;
	private Label _goldLabel = null!;
	private TextureRect _runInfo = null!;
	private AvatarBox _heroBox = null!;
	private JyButton _heroButton = null!;
	private JyButton _teamButton = null!;
	private JyButton _backpackButton = null!;
	private JyButton _logButton = null!;
	private JyButton _systemButton = null!;

	public override void _Ready()
	{
		_topBar = GetNode<Control>("TopBar");
		_bottomRight = GetNode<Control>("BottomRight");
		_baseTopBarLeft = _topBar.OffsetLeft;
		_baseTopBarTop = _topBar.OffsetTop;
		_baseTopBarRight = _topBar.OffsetRight;
		_baseTopBarBottom = _topBar.OffsetBottom;
		_baseBottomRightLeft = _bottomRight.OffsetLeft;
		_baseBottomRightTop = _bottomRight.OffsetTop;
		_baseBottomRightRight = _bottomRight.OffsetRight;
		_baseBottomRightBottom = _bottomRight.OffsetBottom;
		GetViewport().SizeChanged += ApplySafeArea;
		ApplySafeArea();

		_mapLabel = GetNode<Label>("%MapLabel");
		_dateTimeLabel = GetNode<Label>("%DataTimeLabel");
		_silverLabel = GetNode<Label>("%SilverIngotLabel");
		_goldLabel = GetNode<Label>("%GlodIngotLabel");
		_runInfo = GetNode<TextureRect>("%RunInfo");
		_heroBox = GetNode<AvatarBox>("%HeroBox");
		_heroButton = GetNode<JyButton>("%HeroButton");
		_teamButton = GetNode<JyButton>("%TeamButton");
		_backpackButton = GetNode<JyButton>("%BackpackButton");
		_logButton = GetNode<JyButton>("%LogButton");
		_systemButton = GetNode<JyButton>("%SystemButton");

		_runInfo.GuiInput += OnRunInfoGuiInput;
		_heroBox.MouseFilter = MouseFilterEnum.Stop;
		_heroBox.MouseDefaultCursorShape = CursorShape.PointingHand;
		_heroBox.TooltipText = "点击直达主角属性 / 武学 / 装备面板";
		_heroBox.GuiInput += OnHeroBoxGuiInput;
		_heroButton.Pressed += OnHeroButtonPressed;
		_teamButton.Pressed += OnTeamButtonPressed;
		_backpackButton.Pressed += () => UIRoot.Instance.ShowInventoryPanel();
		_logButton.Pressed += () => UIRoot.Instance.ShowGameLogPanel();
		_systemButton.Pressed += () => UIRoot.Instance.ShowSystemPanel();
	}

	public override void _ExitTree()
	{
		if (GetViewport() is { } viewport)
		{
			viewport.SizeChanged -= ApplySafeArea;
		}

		base._ExitTree();
	}

	private void ApplySafeArea()
	{
		var insets = SafeAreaInsets.GetViewportInsets(this);
		_topBar.OffsetLeft = _baseTopBarLeft + insets.Left;
		_topBar.OffsetTop = _baseTopBarTop + insets.Top;
		_topBar.OffsetRight = _baseTopBarRight - insets.Right;
		_topBar.OffsetBottom = _baseTopBarBottom + insets.Top;

		_bottomRight.OffsetLeft = _baseBottomRightLeft - insets.Right;
		_bottomRight.OffsetTop = _baseBottomRightTop - insets.Bottom;
		_bottomRight.OffsetRight = _baseBottomRightRight - insets.Right;
		_bottomRight.OffsetBottom = _baseBottomRightBottom - insets.Bottom;
	}

	private void OnRunInfoGuiInput(InputEvent inputEvent)
	{
		if (!Game.IsInitialized)
		{
			return;
		}

		if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
		{
			UIRoot.Instance.ShowToast(BuildAdventureInfoTooltip(Game.State.Adventure).Replace("\n", " · "));
			GetViewport().SetInputAsHandled();
		}
	}

	public void Refresh()
	{
		if (!Game.IsInitialized)
		{
			return;
		}

		_mapLabel.Text = ResolveCurrentMapName();
		_dateTimeLabel.Text = ClockFormatter.FormatDateTimeCn(Game.State.Clock);
		_silverLabel.Text = Game.State.Currency.Silver.ToString();
		_goldLabel.Text = Game.Profile.Yuanbao.ToString();
		_runInfo.TooltipText = BuildAdventureInfoTooltip(Game.State.Adventure);
		_heroBox.SetAvatarTexture(ResolveHeroPortrait());
	}

	private void OnHeroBoxGuiInput(InputEvent inputEvent)
	{
		if (!Game.IsInitialized)
		{
			return;
		}

		if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
		{
			var hero = TryGetHero();
			if (hero is not null)
			{
				UIRoot.Instance.ShowCharacterRosterPanel(hero.Id);
				GetViewport().SetInputAsHandled();
			}
		}
	}

	private void OnHeroButtonPressed() => UIRoot.Instance.ShowHeroPanel();

	private void OnTeamButtonPressed() => UIRoot.Instance.ShowPartyPanel();

	private static string ResolveCurrentMapName()
	{
		var mapId = Game.State.Location.CurrentMapId;
		if (string.IsNullOrWhiteSpace(mapId))
		{
			return string.Empty;
		}

		if (Game.ContentRepository.TryGetMap(mapId, out var map))
		{
			return map.Name;
		}

		Game.Logger.Warning($"HUD map definition is missing: {mapId}");
		return mapId;
	}

	private static Texture2D? ResolveHeroPortrait()
	{
		var hero = TryGetHero();
		return hero is null
			? null
			: AssetResolver.LoadTexture(hero.Portrait);
	}

	private static CharacterInstance? TryGetHero()
	{
		var party = Game.State.Party;
		if (party.TryGetMember(PartyAccess.HeroCharacterId, out var hero))
		{
			return hero;
		}

		return party.Members.FirstOrDefault();
	}

	private static string BuildAdventureInfoTooltip(AdventureState adventure)
	{
		var sectText = string.IsNullOrWhiteSpace(adventure.SectId) ? "无门派" : adventure.SectId;
		var playTimeText = PlayTimeFormatter.FormatHoursAndMinutes(Game.State.PlayTimeSeconds);
		return $"当前难度：{GameDifficultyFormatter.FormatNameCn(adventure.Difficulty)}\n当前周目：{adventure.Round}\n所属门派：{sectText}\n江湖道德：{adventure.Morality}\n游玩时长：{playTimeText}";
	}
}
