using Game.Core.Model;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterAttributeTab : Control
{
	private static readonly (StatType StatType, string NodeName)[] DisplayedStats =
	[
		(StatType.Quanzhang, "QuanzhangLabel"),
		(StatType.Jianfa, "JianfaLabel"),
		(StatType.Daofa, "DaofaLabel"),
		(StatType.Qimen, "QimenLabel"),
		(StatType.Bili, "BiliLabel"),
		(StatType.Shenfa, "ShenfaLabel"),
		(StatType.Wuxing, "WuxingLabel"),
		(StatType.Fuyuan, "FuyuanLabel"),
		(StatType.Gengu, "GenguLabel"),
		(StatType.Dingli, "DingliLabel"),
	];

	private static readonly (string ButtonName, StatType StatType)[] AssignableStats =
	[
		("AddBiliButton", StatType.Bili),
		("AddShenfaButton", StatType.Shenfa),
		("AddWuxingButton", StatType.Wuxing),
		("AddFuyuanButton", StatType.Fuyuan),
		("AddGenguButton", StatType.Gengu),
		("AddDingliButton", StatType.Dingli),
	];

	private static readonly int[] StepPresets = [1, 10, 50, int.MaxValue];

	private JyButton _addPointButton = null!;
	private Label _pointLabel = null!;
	private Control _assignStatWidget = null!;
	private JyButton _assignStatCloseButton = null!;
	private Button? _stepToggleButton;
	private Label? _remainingWidgetLabel;
	private int _stepPresetIndex;
	private string _characterId = string.Empty;
	private bool _isReadOnly;

	public bool IsReadOnly
	{
		get => _isReadOnly;
		set
		{
			_isReadOnly = value;
			if (_isReadOnly && IsInsideTree())
			{
				HideAssignStatWidget();
			}
		}
	}

	public override void _Ready()
	{
		_addPointButton = GetNode<JyButton>("%AddPointButton");
		_pointLabel = GetNode<Label>("%PointLabel");
		_assignStatWidget = GetNode<Control>("%AssignStatWidget");
		_assignStatCloseButton = GetNode<JyButton>("%CloseButton");

		_addPointButton.Pressed += OnAddPointButtonPressed;
		_assignStatCloseButton.Pressed += HideAssignStatWidget;
		CreateBatchAllocationHeader();

		foreach (var (buttonName, statType) in AssignableStats)
		{
			var button = GetNode<JyButton>($"%{buttonName}");
			button.Pressed += () => OnAssignStatButtonPressed(statType);
		}

		HideAssignStatWidget();
		_addPointButton.Disabled = true;
	}

	public void Setup(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		_characterId = character.Id;
		_pointLabel.Text = character.UnspentStatPoints.ToString();
		_addPointButton.Disabled = IsReadOnly || character.UnspentStatPoints <= 0;
		if (_remainingWidgetLabel is not null)
		{
			_remainingWidgetLabel.Text = $"剩余自由属性点：{character.UnspentStatPoints}";
		}

		if (IsReadOnly || character.UnspentStatPoints <= 0)
		{
			HideAssignStatWidget();
		}

		foreach (var (statType, nodeName) in DisplayedStats)
		{
			var label = GetNode<Label>($"%{nodeName}");
			var baseValue = character.GetBaseStat(statType);
			var finalValue = Mathf.RoundToInt(character.GetStat(statType));
			label.Text = $"{baseValue}(+{finalValue - baseValue})";
		}
	}

	private void OnAddPointButtonPressed()
	{
		if (IsReadOnly || _addPointButton.Disabled)
		{
			return;
		}

		_assignStatWidget.Show();
	}

	private void OnAssignStatButtonPressed(StatType statType)
	{
		if (IsReadOnly)
		{
			return;
		}

		if (string.IsNullOrWhiteSpace(_characterId))
		{
			throw new InvalidOperationException("CharacterAttributeTab is not initialized with a character.");
		}

		var member = Game.State.Party.GetMember(_characterId);
		if (member.UnspentStatPoints <= 0)
		{
			return;
		}

		if (Game.Config.MaxAttribute > 0 && member.GetBaseStat(statType) >= Game.Config.MaxAttribute)
		{
			UIRoot.Instance.ShowToast($"该项基础属性已达上限（{Game.Config.MaxAttribute}）");
			return;
		}

		var step = StepPresets[_stepPresetIndex];
		var pointsToAllocate = Math.Max(1, Math.Min(step, member.UnspentStatPoints));
		Game.CharacterService.AllocateStat(_characterId, statType, pointsToAllocate);
		Game.Audio.PlaySfx("音效.加点");
	}

	private void CreateBatchAllocationHeader()
	{
		_stepToggleButton = new Button
		{
			Name = "StepToggleButton",
			Position = new Vector2(68f, 6f),
			CustomMinimumSize = new Vector2(210f, 44f),
		};
		_stepToggleButton.AddThemeFontSizeOverride("font_size", 24);
		_stepToggleButton.Pressed += () =>
		{
			_stepPresetIndex = (_stepPresetIndex + 1) % StepPresets.Length;
			RefreshStepButtonText();
		};
		_assignStatWidget.AddChild(_stepToggleButton);

		_remainingWidgetLabel = new Label
		{
			Name = "RemainingPointsHeaderLabel",
			Position = new Vector2(296f, 10f),
			Size = new Vector2(460f, 40f),
		};
		_remainingWidgetLabel.AddThemeFontSizeOverride("font_size", 26);
		_remainingWidgetLabel.AddThemeColorOverride("font_color", new Color(1f, 0.94f, 0.72f, 1f));
		_remainingWidgetLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
		_remainingWidgetLabel.AddThemeConstantOverride("outline_size", 5);
		_assignStatWidget.AddChild(_remainingWidgetLabel);
		RefreshStepButtonText();
	}

	private void RefreshStepButtonText()
	{
		if (_stepToggleButton is null)
		{
			return;
		}

		var step = StepPresets[_stepPresetIndex];
		_stepToggleButton.Text = step == int.MaxValue ? "单次：全部（点此切档）" : $"单次：+{step}（点此切档）";
	}

	public bool TryCloseAssignStatWidget()
	{
		if (!_assignStatWidget.IsVisibleInTree())
		{
			return false;
		}

		HideAssignStatWidget();
		return true;
	}

	private void HideAssignStatWidget()
	{
		_assignStatWidget.Hide();
	}
}
