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

using System.Collections.Specialized;
using DemaConsulting.AgentControl.LauncherUI;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests of the <see cref="RangeObservableCollection{T}"/> and of the way the main view model brings
///     its repo lists up to date with it (<see cref="MainWindowViewModel.SyncCollection{T}"/>), which
///     must cost a handful of change notifications however many repos an add brings.
/// </summary>
public class RangeObservableCollectionTests
{
    /// <summary>
    ///     Test that inserting a run of items raises one Add notification carrying all of them, at the
    ///     right position, and updates the count.
    /// </summary>
    [Fact]
    public void RangeObservableCollection_InsertRange_RaisesOneAddNotificationForTheWholeRun()
    {
        // Arrange
        var collection = new RangeObservableCollection<string> { "a", "d" };
        var changes = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => changes.Add(e);
        var properties = new List<string?>();
        ((System.ComponentModel.INotifyPropertyChanged)collection).PropertyChanged += (_, e) => properties.Add(e.PropertyName);

        // Act
        collection.InsertRange(1, ["b", "c"]);

        // Assert
        Assert.Equal(["a", "b", "c", "d"], collection);
        var change = Assert.Single(changes);
        Assert.Equal(NotifyCollectionChangedAction.Add, change.Action);
        Assert.Equal(1, change.NewStartingIndex);
        Assert.Equal(["b", "c"], change.NewItems!.Cast<string>());
        Assert.Contains("Count", properties);
    }

    /// <summary>
    ///     Test that removing a run of items raises one Remove notification carrying all of them.
    /// </summary>
    [Fact]
    public void RangeObservableCollection_RemoveRange_RaisesOneRemoveNotificationForTheWholeRun()
    {
        // Arrange
        var collection = new RangeObservableCollection<string> { "a", "b", "c", "d" };
        var changes = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => changes.Add(e);

        // Act
        collection.RemoveRange(1, 2);

        // Assert
        Assert.Equal(["a", "d"], collection);
        var change = Assert.Single(changes);
        Assert.Equal(NotifyCollectionChangedAction.Remove, change.Action);
        Assert.Equal(1, change.OldStartingIndex);
        Assert.Equal(["b", "c"], change.OldItems!.Cast<string>());
    }

    /// <summary>
    ///     Test that an empty run changes nothing and raises nothing, and that a run outside the
    ///     collection is refused.
    /// </summary>
    [Fact]
    public void RangeObservableCollection_EmptyRunsAndBadPositions_DoNothingOrThrow()
    {
        // Arrange
        var collection = new RangeObservableCollection<string> { "a" };
        var raised = false;
        collection.CollectionChanged += (_, _) => raised = true;

        // Act
        collection.InsertRange(1, []);
        collection.RemoveRange(0, 0);

        // Assert
        Assert.False(raised);
        Assert.Throws<ArgumentOutOfRangeException>(() => collection.InsertRange(2, ["x"]));
        Assert.Throws<ArgumentOutOfRangeException>(() => collection.RemoveRange(0, 2));
        Assert.Throws<ArgumentNullException>(() => collection.InsertRange(0, null!));
    }

    /// <summary>
    ///     Test that a large add - two hundred items appended to a list that already has items - is one
    ///     notification, not two hundred, and keeps the items that were there where they are.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SyncCollection_TwoHundredItemsAppended_RaisesOneNotification()
    {
        // Arrange
        var existing = Enumerable.Range(0, 5).Select(index => new Item("old" + index)).ToList();
        var collection = new RangeObservableCollection<Item>();
        foreach (var item in existing)
        {
            collection.Add(item);
        }

        var added = Enumerable.Range(0, 200).Select(index => new Item("new" + index)).ToList();
        List<Item> desired = [.. existing, .. added];
        var changes = new List<NotifyCollectionChangedEventArgs>();
        collection.CollectionChanged += (_, e) => changes.Add(e);

        // Act
        MainWindowViewModel.SyncCollection(collection, desired);

        // Assert
        Assert.Equal(desired, collection);
        var change = Assert.Single(changes);
        Assert.Equal(NotifyCollectionChangedAction.Add, change.Action);
        Assert.Equal(200, change.NewItems!.Count);
        Assert.Equal(5, change.NewStartingIndex);
    }

    /// <summary>
    ///     Test that a list that is already right is left alone: no notification at all.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SyncCollection_AlreadyUpToDate_RaisesNothing()
    {
        // Arrange
        List<Item> items = [new("a"), new("b"), new("c")];
        var collection = new RangeObservableCollection<Item>();
        foreach (var item in items)
        {
            collection.Add(item);
        }

        var raised = false;
        collection.CollectionChanged += (_, _) => raised = true;

        // Act
        MainWindowViewModel.SyncCollection(collection, items);

        // Assert
        Assert.False(raised);
    }

    /// <summary>
    ///     Test that runs of removed items, one move and runs of new items in the middle each cost one
    ///     notification per run, and that the result is exactly the wanted list.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SyncCollection_RunsRemovedMovedAndInserted_OneNotificationPerRun()
    {
        // Arrange: a b c d e f g; wanted: a [x y] e [z] d g (b c f removed, d moved after e)
        var (a, b, c, d, e, f, g) = (new Item("a"), new Item("b"), new Item("c"), new Item("d"), new Item("e"), new Item("f"), new Item("g"));
        var (x, y, z) = (new Item("x"), new Item("y"), new Item("z"));
        var collection = new RangeObservableCollection<Item>();
        foreach (var item in new[] { a, b, c, d, e, f, g })
        {
            collection.Add(item);
        }

        List<Item> desired = [a, x, y, e, z, d, g];
        var actions = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, args) => actions.Add(args.Action);

        // Act
        MainWindowViewModel.SyncCollection(collection, desired);

        // Assert: two removals (b c) (f), one move, two insertions (x y) (z)
        Assert.Equal(desired, collection);
        Assert.Equal(2, actions.Count(action => action == NotifyCollectionChangedAction.Remove));
        Assert.Equal(1, actions.Count(action => action == NotifyCollectionChangedAction.Move));
        Assert.Equal(2, actions.Count(action => action == NotifyCollectionChangedAction.Add));
        Assert.Equal(5, actions.Count);
    }

    /// <summary>
    ///     Test that whatever the starting list and the wanted list - items removed, added and shuffled -
    ///     the list ends up exactly as wanted (a randomized check with a fixed seed).
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SyncCollection_RandomListsAndOrders_EndsExactlyAsWanted()
    {
        // Arrange
        var random = new Random(20261229);
        var pool = Enumerable.Range(0, 60).Select(index => new Item("item" + index)).ToList();

        for (var round = 0; round < 300; round++)
        {
            var start = pool.Where(_ => random.Next(2) == 0).OrderBy(_ => random.Next()).ToList();
            var wanted = pool.Where(_ => random.Next(2) == 0).OrderBy(_ => random.Next()).ToList();
            var collection = new RangeObservableCollection<Item>();
            foreach (var item in start)
            {
                collection.Add(item);
            }

            // Act
            MainWindowViewModel.SyncCollection(collection, wanted);

            // Assert
            Assert.True(
                wanted.SequenceEqual(collection),
                $"Round {round}: expected [{string.Join(",", wanted.Select(item => item.Name))}] but got [{string.Join(",", collection.Select(item => item.Name))}]");
        }
    }

    /// <summary>
    ///     A reference-compared element for the list tests.
    /// </summary>
    private sealed class Item
    {
        /// <summary>
        ///     Initializes a new <see cref="Item"/>.
        /// </summary>
        /// <param name="name">The element's name, for messages.</param>
        public Item(string name) => Name = name;

        /// <summary>
        ///     Gets the element's name.
        /// </summary>
        public string Name { get; }
    }
}
