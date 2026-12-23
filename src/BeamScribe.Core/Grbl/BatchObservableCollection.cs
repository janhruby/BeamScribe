using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace BeamScribe.Core.Grbl;

/// <summary>
/// ObservableCollection that supports appending a batch of items and trimming to a maximum
/// capacity with a single collection change notification.
/// </summary>
public sealed class BatchObservableCollection<T> : ObservableCollection<T>
{
    public void AppendBatch(IReadOnlyList<T> items, int maxCount)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

        if (items.Count == 0)
        {
            return;
        }

        if (items.Count == 1 && Items.Count < maxCount)
        {
            Add(items[0]);
            return;
        }

        CheckReentrancy();

        if (items.Count >= maxCount)
        {
            Items.Clear();
            int start = items.Count - maxCount;
            for (int i = start; i < items.Count; i++)
            {
                Items.Add(items[i]);
            }
        }
        else
        {
            int overflow = Items.Count + items.Count - maxCount;
            if (overflow > 0)
            {
                if (Items is List<T> backingList)
                {
                    backingList.RemoveRange(0, overflow);
                }
                else
                {
                    for (int i = 0; i < overflow; i++)
                    {
                        Items.RemoveAt(0);
                    }
                }
            }

            if (Items is List<T> list)
            {
                list.AddRange(items);
            }
            else
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Items.Add(items[i]);
                }
            }
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
