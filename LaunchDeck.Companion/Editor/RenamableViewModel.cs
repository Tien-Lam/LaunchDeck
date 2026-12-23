namespace LaunchDeck.Companion.Editor;

/// <summary>Something whose name can be edited in place, in a box drawn over it.</summary>
public abstract class RenamableViewModel : ObservableObject
{
    private bool _isRenaming;
    private string _renameText = "";

    public bool IsRenaming
    {
        get => _isRenaming;
        private set => SetProperty(ref _isRenaming, value);
    }

    public string RenameText
    {
        get => _renameText;
        set => SetProperty(ref _renameText, value);
    }

    protected abstract string CurrentName { get; }

    internal void BeginRename()
    {
        RenameText = CurrentName;
        IsRenaming = true;
    }

    /// <summary>Stops renaming and returns the text, or null when no rename was in progress.</summary>
    internal string? EndRename()
    {
        if (!IsRenaming) return null;
        IsRenaming = false;
        return RenameText;
    }
}
