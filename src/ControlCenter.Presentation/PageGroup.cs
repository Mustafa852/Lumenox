using ControlCenter.Core;
using ControlCenter.Core.Localization;

namespace ControlCenter.Presentation;

/// <summary>Pages that answer the same kind of question, under one heading in the sidebar.</summary>
public sealed class PageGroup(Localizer text, string key, params PageViewModel[] pages) : ObservableObject
{
    public string Key { get; } = key;

    public string Title => text["NavGroup." + Key];

    public IReadOnlyList<PageViewModel> Pages { get; } = pages;

    public void OnLanguageChanged() => Raise(nameof(Title));
}
