using Game.Application;
using Game.Core.Model;
using Godot;

namespace Game.Godot.UI;

public partial class JournalPanel : JyPanel
{
    [Export]
    public PackedScene JournalEntryScene { get; set; } = null!;

    private VBoxContainer _entryContainer = null!;
    private Label _emptyLabel = null!;
    private LineEdit? _searchInput;
    private Button? _orderToggleButton;
    private string _searchKeyword = string.Empty;
    private bool _newestFirst = true;
    private IDisposable? _saveLoadedSubscription;

    public override void _Ready()
    {
        base._Ready();
        _entryContainer = GetNode<VBoxContainer>("%EntryContainer");
        _emptyLabel = GetNode<Label>("%EmptyLabel");
        CreateToolbar();
        _saveLoadedSubscription = Game.Session.Events.Subscribe<SaveLoadedEvent>(_ => Refresh());
        Refresh();
    }

    public override void _ExitTree()
    {
        _saveLoadedSubscription?.Dispose();
        _saveLoadedSubscription = null;
        base._ExitTree();
    }

    private void Refresh()
    {
        ClearEntries();

        var entries = Game.State.Journal.Entries;
        if (entries.Count == 0)
        {
            _emptyLabel.Text = "当前还没有江湖日志。";
            _emptyLabel.Visible = true;
            return;
        }

        IEnumerable<JournalEntry> query = _newestFirst ? entries.Reverse() : entries;
        if (!string.IsNullOrWhiteSpace(_searchKeyword))
        {
            query = query.Where(e =>
                e.Text.Contains(_searchKeyword, StringComparison.OrdinalIgnoreCase) ||
                ClockFormatter.FormatLogPrefixCn(ClockState.Restore(e.Timestamp)).Contains(_searchKeyword, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query.ToList();
        if (filtered.Count == 0)
        {
            _emptyLabel.Text = "未找到匹配的江湖日志记录。";
            _emptyLabel.Visible = true;
            return;
        }

        _emptyLabel.Visible = false;
        foreach (var entry in filtered)
        {
            _entryContainer.AddChild(CreateEntry(entry));
        }
    }

    private void CreateToolbar()
    {
        var root = GetNodeOrNull<Control>("ContentRoot") ?? this;
        var bar = new HBoxContainer
        {
            Name = "JournalToolbar",
            Position = new Vector2(1185f, 152f),
            Size = new Vector2(475f, 48f),
        };
        bar.AddThemeConstantOverride("separation", 10);

        var search = new LineEdit
        {
            PlaceholderText = "搜索日志…",
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(260f, 44f),
        };
        search.AddThemeFontSizeOverride("font_size", 24);
        search.TextChanged += text =>
        {
            _searchKeyword = text?.Trim() ?? string.Empty;
            Refresh();
        };
        bar.AddChild(search);
        _searchInput = search;

        var orderBtn = new Button
        {
            Text = "最新在前",
            CustomMinimumSize = new Vector2(150f, 44f),
        };
        orderBtn.AddThemeFontSizeOverride("font_size", 24);
        orderBtn.Pressed += () =>
        {
            _newestFirst = !_newestFirst;
            orderBtn.Text = _newestFirst ? "最新在前" : "最早在前";
            Refresh();
        };
        bar.AddChild(orderBtn);
        _orderToggleButton = orderBtn;

        root.AddChild(bar);
    }

    private JournalEntryLabel CreateEntry(JournalEntry entry)
    {
        if (JournalEntryScene is null)
        {
            throw new InvalidOperationException("JournalEntryScene is not assigned.");
        }

        var instance = JournalEntryScene.Instantiate();
        if (instance is not JournalEntryLabel entryLabel)
        {
            instance.QueueFree();
            throw new InvalidOperationException("Journal entry scene root must be JournalEntryLabel.");
        }

        entryLabel.Setup(entry);
        return entryLabel;
    }

    private void ClearEntries()
    {
        foreach (var child in _entryContainer.GetChildren())
        {
            child.QueueFree();
        }
    }
}
