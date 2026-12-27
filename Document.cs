namespace ImgAnno;

/// <summary>The canvas content (bottom to top) with snapshot-based undo.</summary>
public sealed class Document
{
    public sealed record State(int Id, List<Element> Items);

    readonly Stack<State> _undo = new(), _redo = new();
    int _id, _lastId, _savedId;

    public List<Element> Elements { get; private set; } = [];

    /// <summary>Where Ctrl+S writes; Ctrl+E uses the same name with another extension. Null until first asked.</summary>
    public string? SvgPath { get; set; }
    public string SuggestedName { get; set; } = "annotation";

    public bool IsDirty => _id != _savedId;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public State Capture() => new(_id, [.. Elements.Select(e => e.Clone())]);

    /// <summary>Record that Elements were modified; <paramref name="before"/> was captured before the change.</summary>
    public void Commit(State before)
    {
        _undo.Push(before);
        _redo.Clear();
        _id = ++_lastId;
    }

    public void Restore(State state) => (_id, Elements) = (state.Id, state.Items);

    public void Undo()
    {
        _redo.Push(Capture());
        Restore(_undo.Pop());
    }

    public void Redo()
    {
        _undo.Push(Capture());
        Restore(_redo.Pop());
    }

    public void MarkSaved() => _savedId = _id;
}
