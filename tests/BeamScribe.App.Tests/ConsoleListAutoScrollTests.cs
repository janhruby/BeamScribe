using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BeamScribe.App.Services;
using BeamScribe.Core.Grbl;

namespace BeamScribe.App.Tests;

[Collection(WpfStaTestCollection.Name)]
public class ConsoleListAutoScrollTests
{
    [Fact]
    public void ListBoxAutoScroller_SubscribedBeforeItemsSourceBinding_HandlesBatchUpdatesWithoutGeneratorInconsistency()
    {
        RunOnStaThread(() =>
        {
            var collection = new BatchObservableCollection<string>();
            var listBox = new ListBox();

            // Subscribe before ItemsSource is bound (matching MainWindow where ConsoleList lives in an unselected TabItem)
            using var scroller = new ListBoxAutoScroller(listBox, collection);

            listBox.ItemsSource = collection;
            listBox.Measure(new Size(300, 200));
            listBox.Arrange(new Rect(0, 0, 300, 200));

            // Populate 67 initial lines, matching the crash report's pre-batch count
            collection.AppendBatch(Enumerable.Range(0, 67).Select(i => $"line-{i}").ToList(), maxCount: 500);
            listBox.UpdateLayout();
            PumpDispatcher(listBox.Dispatcher);
            Assert.Equal(67, listBox.Items.Count);

            // Append a 2-line batch (67 -> 69), which previously threw InvalidOperationException in ItemContainerGenerator.Verify()
            collection.AppendBatch(new[] { "line-67", "line-68" }, maxCount: 500);
            listBox.UpdateLayout();
            PumpDispatcher(listBox.Dispatcher);
            Assert.Equal(69, listBox.Items.Count);
            Assert.Equal("line-68", listBox.Items[^1]);

            // Single-item Add below cap
            collection.AppendBatch(new[] { "line-69" }, maxCount: 500);
            PumpDispatcher(listBox.Dispatcher);
            Assert.Equal(70, listBox.Items.Count);
            Assert.Equal("line-69", listBox.Items[^1]);

            // Overflow past maxCount
            collection.AppendBatch(Enumerable.Range(70, 500).Select(i => $"line-{i}").ToList(), maxCount: 500);
            PumpDispatcher(listBox.Dispatcher);
            Assert.Equal(500, listBox.Items.Count);
            Assert.Equal("line-70", listBox.Items[0]);
            Assert.Equal("line-569", listBox.Items[^1]);

            // Batch larger than maxCount
            collection.AppendBatch(Enumerable.Range(1000, 600).Select(i => $"line-{i}").ToList(), maxCount: 500);
            PumpDispatcher(listBox.Dispatcher);
            Assert.Equal(500, listBox.Items.Count);
            Assert.Equal("line-1100", listBox.Items[0]);
            Assert.Equal("line-1599", listBox.Items[^1]);
        });
    }

    [Fact]
    public void ListBoxAutoScroller_CoalescesRapidBatchesIntoSingleScrollPass()
    {
        RunOnStaThread(() =>
        {
            var collection = new BatchObservableCollection<string>();
            var listBox = new ListBox { ItemsSource = collection };

            using var scroller = new ListBoxAutoScroller(listBox, collection);

            for (int batch = 0; batch < 10; batch++)
            {
                collection.AppendBatch(new[] { $"b{batch}-a", $"b{batch}-b" }, maxCount: 500);
            }

            // No synchronous scroll should have occurred inside CollectionChanged
            Assert.Equal(0, scroller.ScrollPassCount);

            PumpDispatcher(listBox.Dispatcher);
            Assert.Equal(1, scroller.ScrollPassCount);
            Assert.Equal(20, listBox.Items.Count);
            Assert.Equal("b9-b", listBox.Items[^1]);
        });
    }

    [Fact]
    public void ListBoxAutoScroller_DisposeUnsubscribesAndIgnoresSubsequentBatches()
    {
        RunOnStaThread(() =>
        {
            var collection = new BatchObservableCollection<string>();
            var listBox = new ListBox { ItemsSource = collection };

            var scroller = new ListBoxAutoScroller(listBox, collection);
            collection.AppendBatch(new[] { "a", "b" }, maxCount: 500);
            scroller.Dispose();

            // Pending scroll scheduled before Dispose and new batches after Dispose must be ignored
            collection.AppendBatch(new[] { "c", "d" }, maxCount: 500);
            PumpDispatcher(listBox.Dispatcher);

            Assert.Equal(0, scroller.ScrollPassCount);
            Assert.Equal(4, listBox.Items.Count);
        });
    }

    private static void PumpDispatcher(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(
            DispatcherPriority.ContextIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
        {
            throw new AggregateException(failure);
        }
    }
}
