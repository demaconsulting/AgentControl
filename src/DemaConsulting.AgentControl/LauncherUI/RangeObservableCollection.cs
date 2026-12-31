// Copyright (c) DEMA Consulting
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     An <see cref="ObservableCollection{T}"/> that can insert or remove a run of items with a single
///     change notification, so a view bound to it does one update for a whole batch instead of one per
///     item.
/// </summary>
/// <remarks>
///     A supporting type of <c>LauncherUI</c>, not a unit: <see cref="MainWindowViewModel"/> keeps its
///     repo lists in it so that adding many repositories at once costs the list control a handful of
///     updates. The notifications are ordinary <see cref="NotifyCollectionChangedAction.Add"/> and
///     <see cref="NotifyCollectionChangedAction.Remove"/> ones with several items (not a reset), so a
///     bound list keeps its selection, focus and scroll position. Like the base class it is not
///     thread-safe and must be changed on the UI thread.
/// </remarks>
/// <typeparam name="T">The element type.</typeparam>
internal sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    /// <summary>
    ///     Inserts <paramref name="items"/> at <paramref name="index"/>, in order, and raises one
    ///     <see cref="NotifyCollectionChangedAction.Add"/> notification for the whole run.
    /// </summary>
    /// <param name="index">The position of the first inserted item; from 0 to <see cref="Collection{T}.Count"/>.</param>
    /// <param name="items">The items to insert; nothing happens when there are none.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="items"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index"/> is outside
    ///     the collection.</exception>
    public void InsertRange(int index, IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Count);
        if (items.Count == 0)
        {
            return;
        }

        CheckReentrancy();
        var added = new List<T>(items);
        // codeql[cs/cast-from-abstract-to-concrete-collection] Collection<T> built without a list wraps a new List<T> (documented), so Items is that list; the cast reaches its range methods
        ((List<T>)Items).InsertRange(index, added);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, index));
    }

    /// <summary>
    ///     Removes <paramref name="count"/> items starting at <paramref name="index"/> and raises one
    ///     <see cref="NotifyCollectionChangedAction.Remove"/> notification for the whole run.
    /// </summary>
    /// <param name="index">The position of the first removed item.</param>
    /// <param name="count">How many items to remove; nothing happens for 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the run is not inside the
    ///     collection.</exception>
    public void RemoveRange(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index + count, Count);
        if (count == 0)
        {
            return;
        }

        CheckReentrancy();
        // codeql[cs/cast-from-abstract-to-concrete-collection] Collection<T> built without a list wraps a new List<T> (documented), so Items is that list; the cast reaches its range methods
        var list = (List<T>)Items;
        var removed = list.GetRange(index, count);
        list.RemoveRange(index, count);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }
}
