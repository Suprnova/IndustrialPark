using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

public class CollectionEditorSearchFilteringTests(ITestOutputHelper output)
{
    private sealed class CountingItem(string name)
    {
        public string Name { get; set; } = name;
        public int ToStringCallCount { get; private set; }

        public override string ToString()
        {
            ToStringCallCount++;
            return Name;
        }
    }

    private sealed class NullToStringItem
    {
        public int ToStringCallCount { get; private set; }

        public override string ToString()
        {
            ToStringCallCount++;
            return null;
        }
    }

    private sealed class ManualDebounceTimer : ISearchDebounceTimer
    {
        public event EventHandler Tick;
        public bool Enabled { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }

        public void Start()
        {
            Enabled = true;
            StartCount++;
        }

        public void Stop()
        {
            Enabled = false;
            StopCount++;
        }

        public void FireTick()
        {
            Tick?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            Enabled = false;
            DisposeCount++;
        }
    }

    private static void SetInstanceField<TTarget>(TTarget target, string fieldName, object value)
    {
        FieldInfo field = typeof(TTarget).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static readonly Action<Control, int> SetControlStateFlagDelegate = CreateSetControlStateFlagDelegate();

    private static Action<Control, int> CreateSetControlStateFlagDelegate()
    {
        FieldInfo stateField = typeof(Control).GetField(
            "_state",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Unable to locate Control._state field.");

        var dm = new System.Reflection.Emit.DynamicMethod(
            "CollectionEditor_SetControlStateFlag",
            typeof(void),
            [typeof(Control), typeof(int)],
            typeof(Control),
            skipVisibility: true);
        var il = dm.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Ldfld, stateField);
        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_1);
        il.Emit(System.Reflection.Emit.OpCodes.Or);
        il.Emit(System.Reflection.Emit.OpCodes.Stfld, stateField);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);
        return (Action<Control, int>)dm.CreateDelegate(typeof(Action<Control, int>));
    }

    private static void SetControlStateFlag(Control control, int flagMask) =>
        SetControlStateFlagDelegate(control, flagMask);

    #region Search Filtering Parity

    [Fact]
    public void FilterItems_EmptyAndWhitespaceQueries_ShortCircuitWithoutCallingToString()
    {
        var a = new CountingItem("Alpha");
        var b = new CountingItem("Beta");
        var nullToString = new NullToStringItem();
        var items = new List<object> { a, null, b, nullToString };
        var cache = new CollectionEditorDisplayTextCache();

        foreach (string query in new[] { null, "", "   ", "\t\r\n" })
        {
            List<object> uncached = CollectionEditorListOperations.FilterItems(items, query);
            List<object> cached = CollectionEditorListOperations.FilterItems(items, query, cache);

            Assert.Equal(items, uncached);
            Assert.Equal(items, cached);
        }

        Assert.Equal(0, a.ToStringCallCount);
        Assert.Equal(0, b.ToStringCallCount);
        Assert.Equal(0, nullToString.ToStringCallCount);
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void FilterItems_CaseInsensitivityTrimmingNullsNoMatchAndAllMatch_MatchesUncachedParity()
    {
        var a = new CountingItem("Pipe_Alpha_01");
        var b = new CountingItem("PIPE_BETA_02");
        var c = new CountingItem("pipe_gamma_03");
        var nullToString = new NullToStringItem();
        var items = new List<object> { a, null, b, nullToString, c };
        var cache = new CollectionEditorDisplayTextCache();

        // All-match (non-null non-empty display strings)
        Assert.Equal([a, b, c], CollectionEditorListOperations.FilterItems(items, "pipe"));
        Assert.Equal([a, b, c], CollectionEditorListOperations.FilterItems(items, "pipe", cache));

        // Case-insensitive + leading/trailing whitespace trimming
        Assert.Equal([b], CollectionEditorListOperations.FilterItems(items, "  bEtA  "));
        Assert.Equal([b], CollectionEditorListOperations.FilterItems(items, "  bEtA  ", cache));

        // No-match
        Assert.Empty(CollectionEditorListOperations.FilterItems(items, "nonexistent"));
        Assert.Empty(CollectionEditorListOperations.FilterItems(items, "nonexistent", cache));

        // Empty list
        Assert.Empty(CollectionEditorListOperations.FilterItems(Array.Empty<object>(), "pipe"));
        Assert.Empty(CollectionEditorListOperations.FilterItems(Array.Empty<object>(), "pipe", cache));

        // MatchesFilter parity
        Assert.True(CollectionEditorListOperations.MatchesFilter(a, "  ALPHA ", cache));
        Assert.False(CollectionEditorListOperations.MatchesFilter(null, "alpha", cache));
        Assert.True(CollectionEditorListOperations.MatchesFilter(null, "   ", cache));
        Assert.False(CollectionEditorListOperations.MatchesFilter(nullToString, "alpha", cache));
        Assert.True(CollectionEditorListOperations.MatchesFilter(nullToString, "", cache));

        // Null items list throws
        Assert.Throws<ArgumentNullException>((Action)(() =>
            CollectionEditorListOperations.FilterItems(null, "pipe", cache)));
    }

    #endregion

    #region Display-Text Cache & Invalidation

    [Fact]
    public void DisplayTextCache_RepeatedFilterPasses_CallsToStringOncePerItem()
    {
        var items = new List<object>
        {
            new CountingItem("Pipe_001"),
            new CountingItem("Pipe_002"),
            new CountingItem("Pipe_012"),
            new CountingItem("Model_003")
        };
        var cache = new CollectionEditorDisplayTextCache();

        // Simulate typing "p" -> "pi" -> "pip" -> "pipe" -> "pipe_0" -> "pipe_01"
        string[] queries = ["p", "pi", "pip", "pipe", "pipe_0", "pipe_01"];
        foreach (string q in queries)
        {
            List<object> cachedResult = CollectionEditorListOperations.FilterItems(items, q, cache);
            List<object> uncachedResult = CollectionEditorListOperations.FilterItems(items, q);
            Assert.Equal(uncachedResult, cachedResult);
        }

        // First cached pass calls ToString once per item; 6 uncached parity calls above each call ToString once = 1 + 6 = 7.
        foreach (CountingItem item in items)
            Assert.Equal(1 + queries.Length, item.ToStringCallCount);

        // Now run 10 more cached passes and verify ZERO additional ToString calls.
        int expectedCalls = 1 + queries.Length;
        for (int i = 0; i < 10; i++)
        {
            List<object> result = CollectionEditorListOperations.FilterItems(items, "pipe_0", cache);
            Assert.Equal(3, result.Count);
        }

        foreach (CountingItem item in items)
            Assert.Equal(expectedCalls, item.ToStringCallCount);
    }

    [Fact]
    public void DisplayTextCache_InvalidationOnMutationAddRemoveReorderAndClear_ReflectsUpdatedState()
    {
        var a = new CountingItem("Alpha");
        var b = new CountingItem("Beta");
        var c = new CountingItem("Gamma");
        var all = new List<object> { a, b, c };
        var cache = new CollectionEditorDisplayTextCache();

        // Initial cached filter populates all 3 items.
        Assert.Equal([a], CollectionEditorListOperations.FilterItems(all, "Alpha", cache));
        Assert.Equal(1, a.ToStringCallCount);
        Assert.Equal(1, b.ToStringCallCount);
        Assert.Equal(1, c.ToStringCallCount);
        Assert.Equal(3, cache.Count);

        // 1. Property edit / mutation: mutate b and invalidate only b.
        b.Name = "Alpha_Renamed";
        Assert.True(cache.Invalidate(b));
        Assert.False(cache.Invalidate(null));

        List<object> afterEdit = CollectionEditorListOperations.FilterItems(all, "Alpha", cache);
        Assert.Equal([a, b], afterEdit);
        Assert.Equal(1, a.ToStringCallCount); // unchanged item stays cached
        Assert.Equal(2, b.ToStringCallCount); // edited item recomputed once
        Assert.Equal(1, c.ToStringCallCount); // unchanged item stays cached

        // 2. Add item via AddItemsWithFilter with cache.
        var d = new CountingItem("Alpha_Added");
        List<int> addedIndices = CollectionEditorListOperations.AddItemsWithFilter(all, afterEdit, [d], "Alpha", cache);
        Assert.Equal([2], addedIndices);
        Assert.Equal(1, d.ToStringCallCount);
        Assert.Equal([a, b, d], CollectionEditorListOperations.FilterItems(all, "Alpha", cache));
        Assert.Equal(1, d.ToStringCallCount); // cached during add

        // 3. Reorder & Swap: cache remains valid without extra ToString calls and returns new order.
        var reorderResult = CollectionEditorListOperations.ReorderItems(all, afterEdit, [2], moveUp: true);
        Assert.True(reorderResult.Changed);
        Assert.Equal([a, d, b], CollectionEditorListOperations.FilterItems(all, "Alpha", cache));
        Assert.True(CollectionEditorListOperations.TrySwapItems(all, afterEdit, 0, 1));
        Assert.Equal([d, a, b], CollectionEditorListOperations.FilterItems(all, "Alpha", cache));
        Assert.Equal(1, a.ToStringCallCount);
        Assert.Equal(2, b.ToStringCallCount);
        Assert.Equal(1, c.ToStringCallCount);
        Assert.Equal(1, d.ToStringCallCount);

        // 4. Remove item and invalidate removed range.
        var removed = new List<object> { afterEdit[0] }; // d
        var removeResult = CollectionEditorListOperations.RemoveItems(all, afterEdit, [0]);
        Assert.True(removeResult.Changed);
        cache.InvalidateRange(removed);
        Assert.Equal(3, cache.Count);
        Assert.Equal([a, b], CollectionEditorListOperations.FilterItems(all, "Alpha", cache));
        Assert.Equal(1, a.ToStringCallCount);
        Assert.Equal(2, b.ToStringCallCount);

        // 5. Clear/reload resets cache completely.
        a.Name = "Reloaded_A";
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.Equal([a], CollectionEditorListOperations.FilterItems(all, "Reloaded", cache));
        Assert.Equal(2, a.ToStringCallCount);
    }

    [Fact]
    public void DisplayTextCache_DuplicateReferences_RemovingOneOccurrenceStillFiltersRemainingReference()
    {
        var dup = new CountingItem("Match_Dup");
        var other = new CountingItem("Other");
        var all = new List<object> { dup, other, dup };
        var cache = new CollectionEditorDisplayTextCache();

        List<object> visible = CollectionEditorListOperations.FilterItems(all, "Match", cache);
        Assert.Equal([dup, dup], visible);
        Assert.Equal(1, dup.ToStringCallCount); // shared cache entry for duplicate reference

        // Remove first duplicate and invalidate it from cache.
        var removeResult = CollectionEditorListOperations.RemoveItems(all, visible, [0]);
        Assert.True(removeResult.Changed);
        cache.Invalidate(dup);

        // Next filter recomputes dup once for the remaining occurrence.
        Assert.Equal([dup], CollectionEditorListOperations.FilterItems(all, "Match", cache));
        Assert.Equal(2, dup.ToStringCallCount);
    }

    #endregion

    #region Search Debouncer & Lifecycle Guards

    [Fact]
    public void SearchDebouncer_RapidTyping_CoalescesIntoSingleApplyOnTimerTick()
    {
        var timer = new ManualDebounceTimer();
        int applyCount = 0;
        using var debouncer = new CollectionEditorSearchDebouncer(timer, () => applyCount++);

        debouncer.NotifySearchTextChanged("p");
        debouncer.NotifySearchTextChanged("pi");
        debouncer.NotifySearchTextChanged("pip");
        debouncer.NotifySearchTextChanged("pipe");

        Assert.True(debouncer.HasPendingSearch);
        Assert.True(timer.Enabled);
        Assert.Equal(4, timer.StartCount);
        Assert.Equal(0, applyCount);

        timer.FireTick();

        Assert.False(debouncer.HasPendingSearch);
        Assert.False(timer.Enabled);
        Assert.Equal(1, applyCount);

        // A stray/late second tick must not re-invoke applySearch.
        timer.FireTick();
        Assert.Equal(1, applyCount);
    }

    [Fact]
    public void SearchDebouncer_ClearingSearch_CancelsPendingTimerAndAppliesImmediately()
    {
        var timer = new ManualDebounceTimer();
        int applyCount = 0;
        using var debouncer = new CollectionEditorSearchDebouncer(timer, () => applyCount++);

        debouncer.NotifySearchTextChanged("pipe");
        Assert.True(debouncer.HasPendingSearch);
        Assert.True(timer.Enabled);
        Assert.Equal(0, applyCount);

        // Clearing search with empty or whitespace text applies immediately and stops timer.
        debouncer.NotifySearchTextChanged("   ");

        Assert.False(debouncer.HasPendingSearch);
        Assert.False(timer.Enabled);
        Assert.Equal(1, applyCount);

        // Late tick must be ignored.
        timer.FireTick();
        Assert.Equal(1, applyCount);
    }

    [Fact]
    public void SearchDebouncer_FlushAndCancel_HandlePendingAndIdleStatesSafely()
    {
        var timer = new ManualDebounceTimer();
        int applyCount = 0;
        using var debouncer = new CollectionEditorSearchDebouncer(timer, () => applyCount++);

        // Flushing when idle is a no-op.
        debouncer.FlushPending();
        Assert.Equal(0, applyCount);

        // Schedule then flush immediately (e.g. Enter key or list mutation).
        debouncer.NotifySearchTextChanged("pipe");
        debouncer.FlushPending();
        Assert.False(debouncer.HasPendingSearch);
        Assert.False(timer.Enabled);
        Assert.Equal(1, applyCount);

        // Late tick after flush is ignored.
        timer.FireTick();
        Assert.Equal(1, applyCount);

        // Schedule then cancel (e.g. closing dialog).
        debouncer.NotifySearchTextChanged("model");
        Assert.True(debouncer.HasPendingSearch);
        debouncer.CancelPending();
        Assert.False(debouncer.HasPendingSearch);
        Assert.False(timer.Enabled);
        timer.FireTick();
        Assert.Equal(1, applyCount);
    }

    [Fact]
    public void SearchDebouncer_DisposeAndCanApplyGuard_SuppressPendingAndSubsequentCallbacks()
    {
        var timer = new ManualDebounceTimer();
        int applyCount = 0;
        bool canApply = true;
        var debouncer = new CollectionEditorSearchDebouncer(timer, () => applyCount++, () => canApply);

        // When canApply becomes false before tick, tick is suppressed.
        debouncer.NotifySearchTextChanged("pipe");
        canApply = false;
        timer.FireTick();
        Assert.Equal(0, applyCount);
        Assert.False(debouncer.HasPendingSearch);
        Assert.False(timer.Enabled);

        // Scheduling or clearing while canApply is false does not start timer or apply.
        debouncer.NotifySearchTextChanged("pipe");
        debouncer.NotifySearchTextChanged("");
        Assert.Equal(0, applyCount);
        Assert.False(timer.Enabled);

        // Re-enable, schedule, then dispose (idempotent).
        canApply = true;
        debouncer.NotifySearchTextChanged("pipe");
        Assert.True(debouncer.HasPendingSearch);

        debouncer.Dispose();
        debouncer.Dispose();
        Assert.True(debouncer.IsDisposed);
        Assert.False(debouncer.HasPendingSearch);
        Assert.Equal(1, timer.DisposeCount);

        // All post-dispose calls and ticks are safe no-ops.
        debouncer.NotifySearchTextChanged("after_dispose");
        debouncer.NotifySearchTextChanged("");
        debouncer.FlushPending();
        debouncer.CancelPending();
        timer.FireTick();
        debouncer.HandleTimerTick(null, EventArgs.Empty);
        Assert.Equal(0, applyCount);
    }

    [Fact]
    public void CollectionEditor_UninitializedClosingAndDisposedGuards_DoNotThrow()
    {
        // Control.States.Disposed = 0x00000800, Control.States.Disposing = 0x00001000
        const int ControlStateDisposed = 0x00000800;
        const int ControlStateDisposing = 0x00001000;

        // 1. Uninitialized instance
        var uninitialized = (CollectionEditor)RuntimeHelpers.GetUninitializedObject(typeof(CollectionEditor));
        Assert.False(uninitialized.CanApplySearchFilter());
        Assert.Null(Record.Exception((Action)(() =>
        {
            uninitialized.StopSearchDebounceTimer();
            uninitialized.FlushPendingSearch();
            uninitialized.textBoxSearch_TextChanged(null, EventArgs.Empty);
            uninitialized.ApplySearchFilter();
            uninitialized.DisposeSearchResources();
            uninitialized.DisposeSearchResources();
        })));

        // 2. Closing / Disposed / Disposing states with wired timer & debouncer
        foreach (int? stateFlag in new int?[] { null, ControlStateDisposed, ControlStateDisposing })
        {
            var editor = (CollectionEditor)RuntimeHelpers.GetUninitializedObject(typeof(CollectionEditor));
            var manualTimer = new ManualDebounceTimer();
            int applyCalls = 0;
            var debouncer = new CollectionEditorSearchDebouncer(manualTimer, () => applyCalls++, editor.CanApplySearchFilter);

            var allItems = new List<object>();
            var cache = new CollectionEditorDisplayTextCache();
            var textBox = (TextBox)RuntimeHelpers.GetUninitializedObject(typeof(TextBox));
            var listBox = (ListBox)RuntimeHelpers.GetUninitializedObject(typeof(ListBox));
            var propertyGrid = (PropertyGrid)RuntimeHelpers.GetUninitializedObject(typeof(PropertyGrid));

            SetInstanceField(editor, "allItems", allItems);
            SetInstanceField(editor, "displayTextCache", cache);
            SetInstanceField(editor, "searchDebouncer", debouncer);
            SetInstanceField(editor, "textBoxSearch", textBox);
            SetInstanceField(editor, "listBoxItems", listBox);
            SetInstanceField(editor, "propertyGridItem", propertyGrid);

            Assert.True(editor.CanApplySearchFilter());

            if (stateFlag.HasValue)
                SetControlStateFlag(editor, stateFlag.Value);
            else
                SetInstanceField(editor, "isClosing", true);

            Assert.False(editor.CanApplySearchFilter());

            Exception ex = Record.Exception((Action)(() =>
            {
                editor.textBoxSearch_TextChanged(null, EventArgs.Empty);
                manualTimer.FireTick();
                editor.FlushPendingSearch();
                editor.ApplySearchFilter();
                editor.StopSearchDebounceTimer();
                editor.DisposeSearchResources();
                editor.DisposeSearchResources();
            }));

            Assert.Null(ex);
            Assert.Equal(0, applyCalls);
            Assert.False(manualTimer.Enabled);
            Assert.True(debouncer.IsDisposed);
        }
    }

    [Fact]
    public void CollectionEditor_OnFormClosing_ResetsIsClosingWhenCanceledAndKeepsClosedWhenNotCanceled()
    {
        MethodInfo onFormClosing = typeof(CollectionEditor).GetMethod(
            "OnFormClosing",
            BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo isClosingField = typeof(CollectionEditor).GetField(
            "isClosing",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(onFormClosing);
        Assert.NotNull(isClosingField);

        var editor = (CollectionEditor)RuntimeHelpers.GetUninitializedObject(typeof(CollectionEditor));
        var manualTimer = new ManualDebounceTimer();
        int applyCalls = 0;
        var debouncer = new CollectionEditorSearchDebouncer(manualTimer, () => applyCalls++, editor.CanApplySearchFilter);

        SetInstanceField(editor, "allItems", new List<object>());
        SetInstanceField(editor, "displayTextCache", new CollectionEditorDisplayTextCache());
        SetInstanceField(editor, "searchDebouncer", debouncer);
        SetInstanceField(editor, "textBoxSearch", (TextBox)RuntimeHelpers.GetUninitializedObject(typeof(TextBox)));
        SetInstanceField(editor, "listBoxItems", (ListBox)RuntimeHelpers.GetUninitializedObject(typeof(ListBox)));
        SetInstanceField(editor, "propertyGridItem", (PropertyGrid)RuntimeHelpers.GetUninitializedObject(typeof(PropertyGrid)));

        Assert.True(editor.CanApplySearchFilter());
        Assert.False((bool)isClosingField.GetValue(editor));

        // 1. Canceled close (e.Cancel = true via FormClosing handler): stops pending debounce and restores search eligibility.
        bool shouldCancel = true;
        editor.FormClosing += (_, args) =>
        {
            if (shouldCancel)
                args.Cancel = true;
        };

        debouncer.NotifySearchTextChanged("pending");
        Assert.True(manualTimer.Enabled);

        var canceledArgs = new FormClosingEventArgs(CloseReason.UserClosing, cancel: false);
        onFormClosing.Invoke(editor, [canceledArgs]);

        Assert.True(canceledArgs.Cancel);
        Assert.False(manualTimer.Enabled);
        Assert.False((bool)isClosingField.GetValue(editor));
        Assert.True(editor.CanApplySearchFilter());

        // Search debounce continues to work after a canceled close.
        debouncer.NotifySearchTextChanged("after_cancel");
        Assert.True(manualTimer.Enabled);
        manualTimer.FireTick();
        Assert.Equal(1, applyCalls);

        // 2. Non-canceled close (e.Cancel = false): stops pending debounce and keeps isClosing = true.
        shouldCancel = false;
        debouncer.NotifySearchTextChanged("closing");
        Assert.True(manualTimer.Enabled);

        var closingArgs = new FormClosingEventArgs(CloseReason.UserClosing, cancel: false);
        onFormClosing.Invoke(editor, [closingArgs]);

        Assert.False(closingArgs.Cancel);
        Assert.False(manualTimer.Enabled);
        Assert.True((bool)isClosingField.GetValue(editor));
        Assert.False(editor.CanApplySearchFilter());
    }

    #endregion

    #region Allocation & Performance Regression

    [Fact]
    [Trait("Category", "Benchmark")]
    public void FilterItems_CachedPipeInfo5000_TenPassesDramaticallyReduceAllocations()
    {
        const int count = 5000;
        var items = CreatePipeInfoItems(count);
        var cache = new CollectionEditorDisplayTextCache();

        // Populate cache once (simulates first search pass) and warm up JIT.
        List<object> warmup = CollectionEditorListOperations.FilterItems(items, "000010", cache);
        Assert.NotEmpty(warmup);

        // Verify parity against uncached result.
        List<object> uncachedParity = CollectionEditorListOperations.FilterItems(items, "000010");
        Assert.Equal(uncachedParity, warmup);

        // Measure 10 uncached vs 10 warm cached filter passes over 5,000 PipeInfo entries.
        string[] queries = ["0", "00", "000", "0000", "00001", "000010", "0000100", "00001000", "00001001", "00001002"];
        CollectionEditorListOperations.FilterItems(items, queries[^1], cache);
        CollectionEditorListOperations.FilterItems(items, queries[^1]);

        long beforeUncached = GC.GetAllocatedBytesForCurrentThread();
        long uncachedStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < queries.Length; i++)
            _ = CollectionEditorListOperations.FilterItems(items, queries[i]);
        long uncachedEnd = Stopwatch.GetTimestamp();
        long uncachedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeUncached;

        long beforeCached = GC.GetAllocatedBytesForCurrentThread();
        long cachedStart = Stopwatch.GetTimestamp();
        int totalMatches = 0;
        for (int i = 0; i < queries.Length; i++)
        {
            List<object> result = CollectionEditorListOperations.FilterItems(items, queries[i], cache);
            totalMatches += result.Count;
        }
        long cachedEnd = Stopwatch.GetTimestamp();
        long cachedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeCached;

        Assert.True(totalMatches > 0);
        Assert.True(cachedBytes < uncachedBytes / 10,
            $"Expected cached 10-pass allocations ({cachedBytes:N0} B) to be < 10% of uncached ({uncachedBytes:N0} B).");

        // Single narrow cached pass (debounced 10 keystrokes -> 1 cached pass) allocates only a tiny List<object>.
        long beforeSingle = GC.GetAllocatedBytesForCurrentThread();
        long singleStart = Stopwatch.GetTimestamp();
        List<object> narrowResult = CollectionEditorListOperations.FilterItems(items, "00001387", cache);
        long singleEnd = Stopwatch.GetTimestamp();
        long singlePassBytes = GC.GetAllocatedBytesForCurrentThread() - beforeSingle;

        Assert.Single(narrowResult);
        Assert.True(singlePassBytes < 1024,
            $"Single cached narrow FilterItems pass allocated {singlePassBytes:N0} bytes (limit: 1,024).");

        double uncachedMs = (uncachedEnd - uncachedStart) * 1000.0 / Stopwatch.Frequency;
        double cachedMs = (cachedEnd - cachedStart) * 1000.0 / Stopwatch.Frequency;
        double singleMs = (singleEnd - singleStart) * 1000.0 / Stopwatch.Frequency;
        output.WriteLine($"PipeInfo N={count} | Uncached 10x: {uncachedMs:F3} ms, {uncachedBytes:N0} B | Cached 10x: {cachedMs:F3} ms, {cachedBytes:N0} B | Debounced 1x narrow: {singleMs:F3} ms, {singlePassBytes:N0} B");
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Microbenchmark_FilterItems_PipeInfo5000_UncachedVsCached()
    {
        const int count = 5000;
        const int keystrokes = 10;
        var items = CreatePipeInfoItems(count);
        string[] queries = ["00001387", "00001387", "00001387", "00001387", "00001387", "00001387", "00001387", "00001387", "00001387", "00001387"];

        var cache = new CollectionEditorDisplayTextCache();
        CollectionEditorListOperations.FilterItems(items, queries[0], cache);

        // Warmup
        for (int w = 0; w < 10; w++)
        {
            CollectionEditorListOperations.FilterItems(items, queries[0]);
            CollectionEditorListOperations.FilterItems(items, queries[0], cache);
        }

        // Uncached 10 keystrokes
        long uncachedBytesBefore = GC.GetAllocatedBytesForCurrentThread();
        long uncachedStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < keystrokes; i++)
            _ = CollectionEditorListOperations.FilterItems(items, queries[i]);
        long uncachedEnd = Stopwatch.GetTimestamp();
        long uncachedBytes = GC.GetAllocatedBytesForCurrentThread() - uncachedBytesBefore;

        // Cached 10 keystrokes
        long cached10BytesBefore = GC.GetAllocatedBytesForCurrentThread();
        long cached10Start = Stopwatch.GetTimestamp();
        for (int i = 0; i < keystrokes; i++)
            _ = CollectionEditorListOperations.FilterItems(items, queries[i], cache);
        long cached10End = Stopwatch.GetTimestamp();
        long cached10Bytes = GC.GetAllocatedBytesForCurrentThread() - cached10BytesBefore;

        // Debounced (1 cached pass)
        long debouncedBytesBefore = GC.GetAllocatedBytesForCurrentThread();
        long debouncedStart = Stopwatch.GetTimestamp();
        _ = CollectionEditorListOperations.FilterItems(items, queries[^1], cache);
        long debouncedEnd = Stopwatch.GetTimestamp();
        long debouncedBytes = GC.GetAllocatedBytesForCurrentThread() - debouncedBytesBefore;

        double uncachedMs = (uncachedEnd - uncachedStart) * 1000.0 / Stopwatch.Frequency;
        double cached10Ms = (cached10End - cached10Start) * 1000.0 / Stopwatch.Frequency;
        double debouncedMs = (debouncedEnd - debouncedStart) * 1000.0 / Stopwatch.Frequency;

        output.WriteLine($"Uncached 10x (N={count}): {uncachedMs:F3} ms, {uncachedBytes:N0} B");
        output.WriteLine($"Cached 10x   (N={count}): {cached10Ms:F3} ms, {cached10Bytes:N0} B");
        output.WriteLine($"Debounced 1x (N={count}): {debouncedMs:F3} ms, {debouncedBytes:N0} B");
    }

    private static List<object> CreatePipeInfoItems(int count)
    {
        var items = new List<object>(count);
        for (int i = 0; i < count; i++)
        {
            var pipe = new PipeInfoBFBB(GameVersion.BFBB)
            {
                Model = (uint)i
            };
            items.Add(pipe);
        }
        return items;
    }

    #endregion
}
