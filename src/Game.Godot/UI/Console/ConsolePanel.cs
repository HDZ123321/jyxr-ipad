using Game.Application;
using Godot;

namespace Game.Godot.UI;

public partial class ConsolePanel : JyPanel
{
	private const int MaxConsoleLineCount = 12;
	private readonly List<string> _consoleLines = [];
	private LineEdit _consoleInput = null!;
	private RichTextLabel _consoleOutput = null!;
	private Button _executeButton = null!;
	private bool _isExecuting;

	public override void _Ready()
	{
		base._Ready();

		_consoleInput = GetNode<LineEdit>("%ConsoleInput");
		_consoleOutput = GetNode<RichTextLabel>("%ConsoleOutput");
		_executeButton = GetNode<Button>("%ExecuteButton");
		_executeButton.Pressed += OnExecutePressed;
		_consoleInput.TextSubmitted += OnConsoleTextSubmitted;

		if (!Game.Config.ConsoleEnabled)
		{
			QueueFree();
			return;
		}

		AppendConsoleLine("系统", "命令行执行剧本指令，当前不支持 jump。");
		AppendConsoleLine("系统", "输入 help 查看全部内置指令；示例：item 道口烧鸡 / log \"踏入江湖\"");
		if (!Game.IsMobilePlatform)
		{
			_consoleInput.CallDeferred(Control.MethodName.GrabFocus);
		}
	}

	private void OnExecutePressed() => SubmitConsoleCommand(_consoleInput.Text);

	private void OnConsoleTextSubmitted(string text) => SubmitConsoleCommand(text);

	private async void SubmitConsoleCommand(string text)
	{
		if (_isExecuting)
		{
			return;
		}

		var commandLine = text.Trim();
		if (string.IsNullOrWhiteSpace(commandLine))
		{
			AppendConsoleLine("控制台", "请输入有效指令。");
			return;
		}

		if (TryHandleBuiltInHelp(commandLine))
		{
			_consoleInput.Clear();
			return;
		}

		_isExecuting = true;
		_executeButton.Disabled = true;
		try
		{
			await Game.StoryService.CommandLine.ExecuteAsync(commandLine);
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
			{
				_consoleInput.Clear();
				AppendConsoleLine("控制台", $"已执行剧本指令：{commandLine}");
			}
		}
		catch (Exception exception)
		{
			Game.Logger.Error($"Console command failed: {commandLine}", exception);
			AppendConsoleLine("错误", exception.Message);
		}
		finally
		{
			_isExecuting = false;
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
			{
				_executeButton.Disabled = false;
			}
		}
	}

	private bool TryHandleBuiltInHelp(string commandLine)
	{
		if (!commandLine.Equals("help", StringComparison.OrdinalIgnoreCase) &&
			commandLine != "?" &&
			commandLine != "？" &&
			!commandLine.StartsWith("help ", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		AppendConsoleLine("帮助", "【物品/货币】item <ID> [数] | cost_item <ID> [数] | get_money <银两> | yuanbao <元宝> | chest");
		AppendConsoleLine("帮助", "【属性/成长】change_stat <角色> <属性> <值> | get_point <角色> <点> | get_exp <角色> <经验> | levelup <角色> [级]");
		AppendConsoleLine("帮助", "【武学/天赋】learn <角色> <武学> [级] | learn_special <角色> <特技> | learn_talent <角色> <天赋> | upgrade_skill <角色> <武学> [级] | maxlevel <武学> [上限]");
		AppendConsoleLine("帮助", "【队伍/外貌】join <角色> | follow <角色> | leave <角色> | head <角色> <头像ID> | animation <角色> <模型ID>");
		AppendConsoleLine("帮助", "【剧情/战斗】run_story <剧情ID> | run_battle <战斗ID> | map <地图ID> | shop <商店ID> | xilian | tower | huashan | trial | zhenlong | arena");
		AppendConsoleLine("帮助", "【进度/周目】cost_day <天> | set_round <周目> | set_difficulty <normal|hard|crazy> | daode <道德> | menpai <门派> | set_flag <名> | nextzhoumu | log \"文本\"");
		AppendConsoleLine("帮助", "【万千功能】blood_refine | directed_refine | wash_talent | batch_eat_pills | recall_party | decompose_equipment | craft_fragment [物品] | newbie_guide | wanqian_status");
		AppendConsoleLine("帮助", "【自由洗炼】custom_refine（可视化自选词条）| add_affix <装备> <词条> [目标/数值] | clear_affix <装备> [槽位]");
		AppendConsoleLine("提示", "例：add_affix 倚天剑 剑系（默认当前周目满值）| add_affix 倚天剑 外功 降龙十八掌 80 | 输入 story help 打开速查菜单。");
		return true;
	}

	private void AppendConsoleLine(string source, string message)
	{
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
		{
			return;
		}

		_consoleLines.Add($"[color=#513523]{source}[/color]  {message}");
		while (_consoleLines.Count > MaxConsoleLineCount)
		{
			_consoleLines.RemoveAt(0);
		}

		_consoleOutput.Clear();
		foreach (var line in _consoleLines)
		{
			_consoleOutput.AppendText(line + "\n");
		}
	}
}
