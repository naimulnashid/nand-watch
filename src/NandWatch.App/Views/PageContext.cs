using Microsoft.UI.Xaml;
using NandWatch.App.State;

namespace NandWatch.App.Views;

public enum PageKind
{
    Overview,
    Apps,
    Events,
    Sync,
    /// <summary>One app's days and programs, reached from its name on Apps.</summary>
    App,
}

public sealed record Route(PageKind Kind, string? App = null);

/// <summary>What every page needs from the shell.</summary>
public sealed class PageContext
{
    public required AppState State { get; init; }
    public required Action<Route> Navigate { get; init; }

    /// <summary>The drive every page is about, chosen in the sidebar; null is all of them.</summary>
    public long? Drive { get; set; }

    /// <summary>Chooses a drive and shows its Overview, at a chart when one is named (<see cref="IPage.Section"/>).</summary>
    public required Action<long, string?> OpenDrive { get; init; }

    /// <summary>Reloads and rebuilds the current page in place, keeping the scroll position.</summary>
    public required Action Redraw { get; init; }

    /// <summary>Sync now: read every drive and write the backup.</summary>
    public required Func<Task> SyncNow { get; init; }

    public required Window Window { get; init; }

    /// <summary>What Apps is showing, kept while the window is open: back from an app, the list is as it was left.</summary>
    public AppsFilter AppsFilter { get; } = new();
}

/// <summary>
/// A page reads its data off the UI thread, then builds its tree from it.
/// Keeping the two apart is what keeps the window responsive.
/// </summary>
public interface IPage
{
    /// <summary>Runs on a worker thread: queries only, no UI.</summary>
    void Load();

    /// <summary>Runs on the UI thread, after <see cref="Load"/>.</summary>
    UIElement Build();

    /// <summary>
    /// Fills the page with stand-in data in place of <see cref="Load"/>, so
    /// <see cref="Build"/> can draw its loading skeleton. No database access.
    /// </summary>
    void Placeholder();

    /// <summary>Where the page's back button and the Backspace key go; null for a top-level page.</summary>
    Route? Back => null;

    /// <summary>A part of the page by name, to scroll to when a figure elsewhere leads to it; null when there is none.</summary>
    FrameworkElement? Section(string name) => null;

    /// <summary>Puts the keyboard in the page's search box ("/" or Ctrl+F); false when it has none.</summary>
    bool FocusSearch() => false;
}
