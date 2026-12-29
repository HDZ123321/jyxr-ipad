using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSettingsController(
    BattleBoardView board,
    CanvasItem speedUpActive,
    Label? speedBadgeLabel,
    CanvasItem autoBattleActive,
    Func<bool> isAutoBattleEnabled,
    Action<bool> setAutoBattleEnabled,
    Func<bool> isInsideTree,
    Action<string> appendLog)
{
    private const double BaseTimeScale = 1.0d;
    private const int MinSpeedMultiplier = 2;
    private const int MaxSpeedMultiplier = 8;
    private static readonly int[] SpeedTiers = [2, 3, 5, 8];
    private bool _speedUpEnabled;
    private int _speedMultiplier = 2;

    public void Load()
    {
        var settings = Game.UserSettings.Current;
        _speedUpEnabled = settings.BattleSpeedUp;
        _speedMultiplier = Math.Clamp(
            settings.BattleSpeedMultiplier <= 1 ? 2 : settings.BattleSpeedMultiplier,
            MinSpeedMultiplier,
            MaxSpeedMultiplier);
        board.ShowBaseBoard = settings.ShowBattleBoard;
        setAutoBattleEnabled(settings.AutoBattle);
        ApplyTimeScale();
        RefreshButtons();
    }

    public void ToggleSpeedUp()
    {
        if (!_speedUpEnabled)
        {
            _speedUpEnabled = true;
            _speedMultiplier = SpeedTiers[0];
        }
        else
        {
            var nextTier = SpeedTiers.FirstOrDefault(tier => tier > _speedMultiplier);
            if (nextTier > 0)
            {
                _speedMultiplier = nextTier;
            }
            else
            {
                _speedUpEnabled = false;
            }
        }

        ApplyTimeScale();
        RefreshButtons();
        Save();
        appendLog(_speedUpEnabled ? $"战斗加速已切换为 {_speedMultiplier}x。" : "已恢复常速 1x。");
    }

    public void PresentAutoBattle(bool enabled)
    {
        appendLog(enabled ? "已开启自动战斗。" : "已关闭自动战斗。");
        if (isInsideTree())
        {
            RefreshButtons();
        }
    }

    public void RefreshButtons()
    {
        if (!isInsideTree()) return;
        speedUpActive.Visible = _speedUpEnabled;
        if (speedBadgeLabel is not null)
        {
            speedBadgeLabel.Visible = _speedUpEnabled;
            speedBadgeLabel.Text = _speedUpEnabled ? $"{_speedMultiplier}X" : string.Empty;
        }
        autoBattleActive.Visible = isAutoBattleEnabled();
    }

    public void RestoreTimeScale() => Engine.TimeScale = BaseTimeScale;

    public void Save()
    {
        Game.UserSettings.Update(settings => settings with
        {
            AutoBattle = isAutoBattleEnabled(),
            BattleSpeedUp = _speedUpEnabled,
            BattleSpeedMultiplier = _speedMultiplier,
        });
    }

    private void ApplyTimeScale() =>
        Engine.TimeScale = _speedUpEnabled ? BaseTimeScale * _speedMultiplier : BaseTimeScale;
}
