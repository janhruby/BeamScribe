using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace BeamScribe.App.Services;

/// <summary>
/// Defers and coalesces <see cref="ListBox.ScrollIntoView(object)"/> calls to the WPF dispatcher
/// so scrolling never runs re-entrantly inside <see cref="INotifyCollectionChanged.CollectionChanged"/>
/// before <see cref="ItemContainerGenerator"/> has processed the collection update.
/// </summary>
internal sealed class ListBoxAutoScroller : IDisposable
{
    private readonly ListBox _listBox;
    private readonly INotifyCollectionChanged _source;
    private bool _scrollPending;
    private bool _disposed;

    internal int ScrollPassCount { get; private set; }

    public ListBoxAutoScroller(ListBox listBox, INotifyCollectionChanged source)
    {
        ArgumentNullException.ThrowIfNull(listBox);
        ArgumentNullException.ThrowIfNull(source);

        _listBox = listBox;
        _source = source;
        _source.CollectionChanged += OnSourceCollectionChanged;
        _listBox.Loaded += OnListBoxLoaded;
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add || e.Action == NotifyCollectionChangedAction.Reset)
        {
            RequestScrollToEnd();
        }
    }

    private void OnListBoxLoaded(object sender, RoutedEventArgs e)
    {
        RequestScrollToEnd();
    }

    private void RequestScrollToEnd()
    {
        if (_disposed || _scrollPending || _listBox.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _scrollPending = true;
        _listBox.Dispatcher.BeginInvoke(ScrollToEnd, DispatcherPriority.Background);
    }

    private void ScrollToEnd()
    {
        _scrollPending = false;
        if (_disposed || _listBox.Items.Count == 0)
        {
            return;
        }

        ScrollPassCount++;
        _listBox.ScrollIntoView(_listBox.Items[^1]);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.CollectionChanged -= OnSourceCollectionChanged;
        _listBox.Loaded -= OnListBoxLoaded;
    }
}
