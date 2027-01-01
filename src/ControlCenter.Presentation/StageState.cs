namespace ControlCenter.Presentation;

/// <summary>What the computer drawn behind the pages is busy with.</summary>
public enum StageScene
{
    None,
    Home,
    Processes,
    Cleaner,
    Network,
    Repair
}

/// <summary>In the order in which a check passes over them, from left to right.</summary>
public enum StagePart
{
    Ports,
    Processor,
    Graphics,
    Board,
    Memory,
    Disk
}

/// <summary>A pile of files on the drive.</summary>
public sealed record StageBlock(int Group, bool IsSelected);

/// <summary>A program; its height is the memory it holds.</summary>
/// <param name="Slot">Its place on the plate and its colour; it keeps both while it is shown.</param>
public sealed record StageTower(string Name, string Letter, double Size, int Slot, bool IsHighlighted)
{
    public const int Slots = 9;
}

/// <summary>A station a packet passes on its way, with the time it took once that is known.</summary>
public sealed record StageHop(string Name, string? Result);

/// <summary>
/// What the drawing shows. The pages set it from what really happens, so a block leaves the drive
/// only after its files are gone. Nothing here knows how it is drawn.
/// </summary>
public sealed class StageState
{
    /// <summary>The same colours mark a row of a list and what stands for it in the drawing.</summary>
    public static IReadOnlyList<string> Colors { get; } =
        ["#FFD45C", "#8FA2FF", "#79DDB6", "#FF9F8A", "#9AD3F5", "#D2A8FF", "#C9CEEE"];

    public static string ColorOf(int group) => Colors[group % Colors.Count];

    private StageScene _scene;
    private double _memory;
    private IReadOnlyList<StageBlock> _blocks = [];
    private int _cleared;
    private IReadOnlyList<StageTower> _towers = [];
    private IReadOnlyList<StageHop> _hops = [];
    private int? _packet;
    private StagePart? _scan;
    private IReadOnlyDictionary<StagePart, bool> _marks = new Dictionary<StagePart, bool>();

    public event Action? Changed;

    public StageScene Scene
    {
        get => _scene;
        set => Set(ref _scene, value);
    }

    /// <summary>How full the memory is, 0 to 100.</summary>
    public double Memory
    {
        get => _memory;
        set => Set(ref _memory, value);
    }

    public IReadOnlyList<StageBlock> Blocks
    {
        get => _blocks;
        set
        {
            _cleared = 0;
            Set(ref _blocks, value);
        }
    }

    /// <summary>How many of the selected blocks are gone for good.</summary>
    public int Cleared
    {
        get => _cleared;
        set => Set(ref _cleared, value);
    }

    public IReadOnlyList<StageTower> Towers
    {
        get => _towers;
        set => Set(ref _towers, value);
    }

    public IReadOnlyList<StageHop> Hops
    {
        get => _hops;
        set => Set(ref _hops, value);
    }

    /// <summary>The station a packet is on its way to right now.</summary>
    public int? Packet
    {
        get => _packet;
        set => Set(ref _packet, value);
    }

    /// <summary>The part that is being looked at right now.</summary>
    public StagePart? Scan
    {
        get => _scan;
        set => Set(ref _scan, value);
    }

    /// <summary>Parts that were checked: true when all is well.</summary>
    public IReadOnlyDictionary<StagePart, bool> Marks
    {
        get => _marks;
        set => Set(ref _marks, value);
    }

    private void Set<T>(ref T field, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            Changed?.Invoke();
        }
    }
}
