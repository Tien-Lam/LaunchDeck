using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>One page tab.</summary>
public sealed class PageViewModel : RenamableViewModel
{
    private string _name = "";
    private int _itemCount;
    private bool _isDefault;
    private bool _isDropTarget;

    public PageViewModel(string id)
    {
        Id = id;
    }

    public string Id { get; }

    public string Name => _name;

    protected override string CurrentName => Name;

    /// <summary>Whether the widget opens this page first.</summary>
    public bool IsDefault => _isDefault;

    public string ItemCountText => _itemCount == 1
        ? Strings.Format("ItemCountOne", _itemCount)
        : Strings.Format("ItemCountMany", _itemCount);

    /// <summary>What the tab doesn't say, shown as its tooltip and read by screen readers.</summary>
    public string Details => IsDefault ? $"{ItemCountText} · {Strings.Get("OpensFirst")}" : ItemCountText;

    public string AutomationName => $"{Name}, {Details}";

    /// <summary>Whether letting go of the dragged tile would move it here.</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        internal set => SetProperty(ref _isDropTarget, value);
    }

    internal void Update(LaunchPageConfig page, bool isDefault)
    {
        if ((_name, _itemCount, _isDefault) == (page.Name, page.Items.Count, isDefault)) return;
        (_name, _itemCount, _isDefault) = (page.Name, page.Items.Count, isDefault);
        OnPropertyChanged("");
    }
}
