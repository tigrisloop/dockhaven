using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private SnippetHost? _snippets;

    /// <summary>"Text snippets": while it is off there is no hook and no thread, and its file is not read.</summary>
    private void StartSnippets()
    {
        _snippets = new SnippetHost(() => FeaturePreferences.Current.Snippets, SnippetStore.Shared);
        FeaturePreferences.Changed += (_, _) => _snippets.Sync();
    }
}
