namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// Undo and redo by snapshots. Each entry keeps the state before a change, so undoing is "restore it". The stack knows nothing about
/// what a state is: the owner provides <c>capture</c> and <c>restore</c>, and <c>sameContent</c> to drop changes that did nothing.
/// </summary>
/// <remarks>
/// Edits run in transactions: <see cref="Begin"/>, then <see cref="Transaction.Commit"/> or <see cref="Transaction.Cancel"/>.
/// Transactions may nest; only the outermost one makes an entry. Entries committed with the same coalesce key one after another merge
/// into one (typing in a spinner is one step) until <see cref="BreakCoalescing"/> is called.
/// </remarks>
public sealed class UndoStack<TState> where TState : class
{
    internal sealed record Entry(string Name, string? Key, TState State, int Token);

    private readonly Func<TState> _capture;
    private readonly Action<TState> _restore;
    private readonly Func<TState, TState, bool> _sameContent;
    private readonly List<Entry> _undo = new();
    private readonly List<Entry> _redo = new();
    private Transaction? _open;
    private bool _coalescing;
    private int _tokens;
    private int _currentToken;
    private int _savedToken;

    public UndoStack(Func<TState> capture, Action<TState> restore, Func<TState, TState, bool> sameContent, int maxDepth = 100)
    {
        _capture = capture;
        _restore = restore;
        _sameContent = sameContent;
        _maxDepth = Math.Max(1, maxDepth);
    }

    private int _maxDepth;

    public int MaxDepth
    {
        get => _maxDepth;
        set
        {
            _maxDepth = Math.Max(1, value);
            if (_undo.Count > _maxDepth)
                _undo.RemoveRange(0, _undo.Count - _maxDepth);
            HistoryChanged?.Invoke();
        }
    }

    /// <summary>Raised when the entries, or whether the document is saved, changed.</summary>
    public event Action? HistoryChanged;

    public bool CanUndo => _open == null && _undo.Count > 0;

    public bool CanRedo => _open == null && _redo.Count > 0;

    /// <summary>Names of the undoable steps, the most recent first.</summary>
    public IReadOnlyList<string> UndoNames => _undo.AsEnumerable().Reverse().Select(e => e.Name).ToList();

    /// <summary>Names of the redoable steps, the next one first.</summary>
    public IReadOnlyList<string> RedoNames => _redo.AsEnumerable().Reverse().Select(e => e.Name).ToList();

    /// <summary>True when the current state differs from the one marked by <see cref="MarkSaved"/>.</summary>
    public bool IsModified => _currentToken != _savedToken;

    public void MarkSaved()
    {
        _savedToken = _currentToken;
        _coalescing = false;
        HistoryChanged?.Invoke();
    }

    /// <summary>The next change starts a new entry even if it has the same key as the last one.</summary>
    public void BreakCoalescing() => _coalescing = false;

    /// <summary>Forgets all history; the current state becomes the saved one.</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _coalescing = false;
        _currentToken = ++_tokens;
        _savedToken = _currentToken;
        HistoryChanged?.Invoke();
    }

    /// <summary>Starts an edit. Inside an open edit it returns a nested one that only counts, so operations can call each other.</summary>
    public Transaction Begin(string name, string? coalesceKey = null)
    {
        if (_open != null)
            return new Transaction(this, null);
        _open = new Transaction(this, new Entry(name, coalesceKey, _capture(), _currentToken));
        return _open;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(new Entry(entry.Name, entry.Key, _capture(), _currentToken));
        _restore(entry.State);
        _currentToken = entry.Token;
        _coalescing = false;
        HistoryChanged?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(new Entry(entry.Name, entry.Key, _capture(), _currentToken));
        _restore(entry.State);
        _currentToken = entry.Token;
        _coalescing = false;
        HistoryChanged?.Invoke();
        return true;
    }

    /// <summary>Undoes up to <paramref name="steps"/> steps (for a history menu).</summary>
    public void Undo(int steps)
    {
        for (int i = 0; i < steps && Undo(); ++i)
        {
        }
    }

    /// <summary>An open edit. Commit it when the change is done, or cancel it to restore the state from before.</summary>
    public sealed class Transaction
    {
        private readonly UndoStack<TState> _owner;
        private readonly Entry? _entry;
        private bool _finished;

        internal Transaction(UndoStack<TState> owner, Entry? entry)
        {
            _owner = owner;
            _entry = entry;
        }

        /// <summary>True for an edit started inside another one; its commit and cancel do nothing.</summary>
        public bool IsNested => _entry == null;

        public void Commit() => Finish(true);

        public void Cancel() => Finish(false);

        private void Finish(bool commit)
        {
            if (_finished)
                return;
            _finished = true;
            if (_entry != null)
                _owner.Finish(_entry, commit);
        }
    }

    private void Finish(Entry entry, bool commit)
    {
        _open = null;
        if (!commit)
        {
            _restore(entry.State);
            return;
        }
        if (_sameContent(entry.State, _capture()))
            return;

        _redo.Clear();
        int token = ++_tokens;
        // A run of edits with one key keeps the first "before" state, so a single undo reverts the whole run.
        bool merge = entry.Key != null && _coalescing && _undo.Count > 0 && _undo[^1].Key == entry.Key;
        if (!merge)
        {
            _undo.Add(entry);
            if (_undo.Count > MaxDepth)
                _undo.RemoveAt(0);
        }
        _currentToken = token;
        _coalescing = entry.Key != null;
        HistoryChanged?.Invoke();
    }
}
