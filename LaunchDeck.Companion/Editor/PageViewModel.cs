using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>One page in the sidebar.</summary>
public sealed class PageViewModel : ObservableObject
{
    private string _name = "";
    private int _itemCount;

    public PageViewModel(string id)
    {
        Id = id;
    }

    public string Id { get; }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    public string ItemCountText => _itemCount == 1
        ? Strings.Format("ItemCountOne", _itemCount)
        : Strings.Format("ItemCountMany", _itemCount);

    internal void Update(LaunchPageConfig page)
    {
        Name = page.Name;
        if (SetProperty(ref _itemCount, page.Items.Count, nameof(ItemCountText)))
            OnPropertyChanged(nameof(AutomationName));
    }

    public string AutomationName => $"{Name}, {ItemCountText}";
}
