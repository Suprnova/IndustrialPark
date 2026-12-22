using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public class UiMarshalingAndEditorLifecycleTests
{
    #region UiThreadMarshaler matrices

    [Theory]
    [InlineData(false, false, false, false, false, false, UiMarshalAction.RunDirect)]
    [InlineData(false, false, false, false, false, true, UiMarshalAction.Skip)]
    [InlineData(false, false, false, true, false, false, UiMarshalAction.Skip)]
    [InlineData(false, false, false, true, false, true, UiMarshalAction.Skip)]
    [InlineData(false, false, true, false, false, false, UiMarshalAction.RunDirect)]
    [InlineData(false, false, true, false, false, true, UiMarshalAction.RunDirect)]
    [InlineData(false, false, true, true, false, false, UiMarshalAction.InvokeOnUiThread)]
    [InlineData(false, false, true, true, false, true, UiMarshalAction.InvokeOnUiThread)]
    [InlineData(false, false, true, false, true, false, UiMarshalAction.Skip)]
    [InlineData(false, false, true, true, true, false, UiMarshalAction.Skip)]
    [InlineData(false, true, false, false, false, false, UiMarshalAction.Skip)]
    [InlineData(false, true, true, false, false, false, UiMarshalAction.Skip)]
    [InlineData(false, true, true, true, false, false, UiMarshalAction.Skip)]
    [InlineData(true, false, false, false, false, false, UiMarshalAction.Skip)]
    [InlineData(true, false, true, false, false, false, UiMarshalAction.Skip)]
    [InlineData(true, false, true, true, false, false, UiMarshalAction.Skip)]
    [InlineData(true, true, true, true, true, true, UiMarshalAction.Skip)]
    public void UiThreadMarshaler_Evaluate_MatchesHandleDisposalThreadingAndCancellationMatrix(
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool invokeRequired,
        bool isCanceled,
        bool requireHandleForDirect,
        UiMarshalAction expected)
    {
        var actual = UiThreadMarshaler.Evaluate(
            isDisposed,
            disposing,
            isHandleCreated,
            invokeRequired,
            isCanceled,
            requireHandleForDirect);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(false, false, true, false, UiMarshalAction.InvokeOnUiThread)]
    [InlineData(false, false, false, false, UiMarshalAction.Skip)]
    [InlineData(false, false, true, true, UiMarshalAction.Skip)]
    [InlineData(false, false, false, true, UiMarshalAction.Skip)]
    [InlineData(false, true, true, false, UiMarshalAction.Skip)]
    [InlineData(false, true, false, false, UiMarshalAction.Skip)]
    [InlineData(true, false, true, false, UiMarshalAction.Skip)]
    [InlineData(true, false, false, false, UiMarshalAction.Skip)]
    [InlineData(true, true, true, true, UiMarshalAction.Skip)]
    public void UiThreadMarshaler_EvaluateDeferred_RequiresLiveUncanceledControlWithHandle(
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool isCanceled,
        UiMarshalAction expected)
    {
        var actual = UiThreadMarshaler.EvaluateDeferred(
            isDisposed,
            disposing,
            isHandleCreated,
            isCanceled);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void UiThreadMarshaler_NullAndCanceledInputs_ReturnFalseOrDefaultWithoutInvoking()
    {
        var ct = TestContext.Current.CancellationToken;
        bool invoked = false;

        Assert.False(UiThreadMarshaler.Post(null, () => invoked = true, ct));
        Assert.False(UiThreadMarshaler.PostDeferred(null, () => invoked = true, ct));
        Assert.False(UiThreadMarshaler.Invoke(null, () => invoked = true, ct));
        Assert.Equal(7, UiThreadMarshaler.InvokeOrDefault(null, () => 99, ct, defaultValue: 7));
        Assert.False(invoked);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.False(UiThreadMarshaler.Post(null, () => invoked = true, cts.Token));
        Assert.False(UiThreadMarshaler.PostDeferred(null, () => invoked = true, cts.Token));
        Assert.False(UiThreadMarshaler.Invoke(null, () => invoked = true, cts.Token));
        Assert.Equal(-1, UiThreadMarshaler.InvokeOrDefault(null, () => 123, cts.Token, defaultValue: -1));
        Assert.False(invoked);
    }

    #endregion

    #region IAssetReferenceNotifier & AssetReferenceRefreshCoordinator

    private sealed class FakeAssetReferenceNotifier : IAssetReferenceNotifier
    {
        private event Action Handlers;

        public int SubscriberCount => Handlers?.GetInvocationList().Length ?? 0;

        public event Action AssetReferencesChanged
        {
            add => Handlers += value;
            remove => Handlers -= value;
        }

        public void RaiseChanged() => Handlers?.Invoke();
    }

    [Fact]
    public void AssetReferenceRefreshCoordinator_NullNotifierAndSwitching_HandlesSubscriptionsSafely()
    {
        var firstNotifier = new FakeAssetReferenceNotifier();
        var secondNotifier = new FakeAssetReferenceNotifier();
        int refreshCount = 0;

        using var coordinator = new AssetReferenceRefreshCoordinator(
            canSchedule: () => true,
            canRefresh: () => true,
            invalidateReferences: () => { },
            postToUiThread: action =>
            {
                action();
                return true;
            },
            refresh: () => refreshCount++);

        // Null notifier is a safe no-op.
        coordinator.Subscribe(null);
        Assert.Null(coordinator.SubscribedNotifier);
        coordinator.Unsubscribe();

        // Subscribing attaches to firstNotifier.
        coordinator.Subscribe(firstNotifier);
        Assert.Same(firstNotifier, coordinator.SubscribedNotifier);
        Assert.Equal(1, firstNotifier.SubscriberCount);

        firstNotifier.RaiseChanged();
        Assert.Equal(1, refreshCount);

        // Switching detaches firstNotifier and attaches secondNotifier.
        coordinator.Subscribe(secondNotifier);
        Assert.Same(secondNotifier, coordinator.SubscribedNotifier);
        Assert.Equal(0, firstNotifier.SubscriberCount);
        Assert.Equal(1, secondNotifier.SubscriberCount);

        firstNotifier.RaiseChanged();
        Assert.Equal(1, refreshCount);

        secondNotifier.RaiseChanged();
        Assert.Equal(2, refreshCount);

        // Unsubscribing detaches secondNotifier.
        coordinator.Unsubscribe();
        Assert.Null(coordinator.SubscribedNotifier);
        Assert.Equal(0, secondNotifier.SubscriberCount);

        secondNotifier.RaiseChanged();
        Assert.Equal(2, refreshCount);
    }

    [Fact]
    public void AssetReferenceRefreshCoordinator_CoalescesPendingRefreshes_AndRecoversWhenPostFailsOrThrows()
    {
        var notifier = new FakeAssetReferenceNotifier();
        var queued = new Queue<Action>();
        var callOrder = new List<string>();
        bool canSchedule = true;
        bool canRefresh = true;
        bool allowPost = true;
        bool throwOnPost = false;
        bool raiseDuringRefresh = false;
        int invalidateCount = 0;
        int refreshCount = 0;

        using var coordinator = new AssetReferenceRefreshCoordinator(
            canSchedule: () => canSchedule,
            canRefresh: () => canRefresh,
            invalidateReferences: () =>
            {
                invalidateCount++;
                callOrder.Add("invalidate");
            },
            postToUiThread: action =>
            {
                if (throwOnPost)
                    throw new InvalidOperationException("Simulated marshaling error.");
                if (!allowPost)
                    return false;
                queued.Enqueue(action);
                return true;
            },
            refresh: () =>
            {
                refreshCount++;
                callOrder.Add("refresh");
                if (raiseDuringRefresh)
                {
                    raiseDuringRefresh = false;
                    notifier.RaiseChanged();
                }
            });

        coordinator.Subscribe(notifier);

        // Multiple notifications while a deferred post is pending coalesce into one refresh,
        // and invalidateReferences is deferred until the queued UI callback executes.
        notifier.RaiseChanged();
        notifier.RaiseChanged();
        notifier.RaiseChanged();

        Assert.True(coordinator.IsRefreshPending);
        Assert.Equal(0, invalidateCount);
        Assert.Single(queued);
        Assert.Equal(0, refreshCount);

        // Flushing resets refreshPending and runs invalidateReferences immediately before Refresh.
        queued.Dequeue()();
        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(1, invalidateCount);
        Assert.Equal(1, refreshCount);
        Assert.Equal(["invalidate", "refresh"], callOrder);

        // When postToUiThread returns false, refreshPending resets and invalidateReferences does not run.
        allowPost = false;
        notifier.RaiseChanged();
        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(1, invalidateCount);
        Assert.Empty(queued);

        // Re-enabling post allows subsequent notifications to schedule and refresh normally.
        allowPost = true;
        notifier.RaiseChanged();
        Assert.True(coordinator.IsRefreshPending);
        Assert.Equal(1, invalidateCount);
        Assert.Single(queued);
        queued.Dequeue()();
        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(2, invalidateCount);
        Assert.Equal(2, refreshCount);

        // When postToUiThread throws, refreshPending still resets without invalidating references.
        throwOnPost = true;
        Assert.Throws<InvalidOperationException>((Action)(() => notifier.RaiseChanged()));
        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(2, invalidateCount);

        // When canSchedule is false, nothing is invalidated or posted.
        throwOnPost = false;
        canSchedule = false;
        notifier.RaiseChanged();
        Assert.Equal(2, invalidateCount);
        Assert.False(coordinator.IsRefreshPending);
        Assert.Empty(queued);

        // When canRefresh turns false before callback runs, refreshPending clears without invalidating or refreshing.
        canSchedule = true;
        notifier.RaiseChanged();
        Assert.True(coordinator.IsRefreshPending);
        Assert.Equal(2, invalidateCount);
        canRefresh = false;
        queued.Dequeue()();
        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(2, invalidateCount);
        Assert.Equal(2, refreshCount);

        // A notification raised during Refresh schedules one follow-up refresh because refreshPending was cleared first.
        canRefresh = true;
        raiseDuringRefresh = true;
        notifier.RaiseChanged();
        Assert.Single(queued);
        queued.Dequeue()();
        Assert.True(coordinator.IsRefreshPending);
        Assert.Single(queued);
        Assert.Equal(3, invalidateCount);
        Assert.Equal(3, refreshCount);

        queued.Dequeue()();
        Assert.False(coordinator.IsRefreshPending);
        Assert.Empty(queued);
        Assert.Equal(4, invalidateCount);
        Assert.Equal(4, refreshCount);
    }

    [Fact]
    public void AssetReferenceRefreshCoordinator_ConcurrentMultiThreadBurst_PostsOncePerCycleAndInvalidatesOnlyInUiCallback()
    {
        var notifier = new FakeAssetReferenceNotifier();
        var queued = new ConcurrentQueue<Action>();
        int uiThreadId = Environment.CurrentManagedThreadId;
        int postCount = 0;
        int invalidateCount = 0;
        int refreshCount = 0;
        int workerInvalidateCount = 0;

        using var coordinator = new AssetReferenceRefreshCoordinator(
            canSchedule: () => true,
            canRefresh: () => true,
            invalidateReferences: () =>
            {
                if (Environment.CurrentManagedThreadId != uiThreadId)
                    Interlocked.Increment(ref workerInvalidateCount);
                Interlocked.Increment(ref invalidateCount);
            },
            postToUiThread: action =>
            {
                Interlocked.Increment(ref postCount);
                queued.Enqueue(action);
                return true;
            },
            refresh: () => Interlocked.Increment(ref refreshCount));

        coordinator.Subscribe(notifier);

        const int threadCount = 8;
        const int cycles = 10;
        const int notificationsPerThreadPerCycle = 25;

        for (int cycle = 0; cycle < cycles; cycle++)
        {
            using var startBarrier = new Barrier(threadCount);
            var threads = new Thread[threadCount];
            Exception workerFailure = null;

            for (int t = 0; t < threadCount; t++)
            {
                threads[t] = new Thread(() =>
                {
                    try
                    {
                        startBarrier.SignalAndWait();
                        for (int i = 0; i < notificationsPerThreadPerCycle; i++)
                            notifier.RaiseChanged();
                    }
                    catch (Exception ex)
                    {
                        Interlocked.CompareExchange(ref workerFailure, ex, null);
                    }
                })
                {
                    IsBackground = true,
                };
                threads[t].Start();
            }

            foreach (var thread in threads)
                Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "Worker thread did not finish burst in time.");

            if (workerFailure != null)
                ExceptionDispatchInfo.Capture(workerFailure).Throw();

            Assert.True(coordinator.IsRefreshPending);
            Assert.Equal(cycle + 1, Volatile.Read(ref postCount));
            Assert.Equal(cycle, Volatile.Read(ref invalidateCount));
            Assert.Equal(cycle, Volatile.Read(ref refreshCount));
            Assert.Equal(0, Volatile.Read(ref workerInvalidateCount));
            Assert.Single(queued);

            Assert.True(queued.TryDequeue(out Action uiCallback));
            uiCallback();

            Assert.False(coordinator.IsRefreshPending);
            Assert.Equal(cycle + 1, Volatile.Read(ref invalidateCount));
            Assert.Equal(cycle + 1, Volatile.Read(ref refreshCount));
            Assert.Equal(0, Volatile.Read(ref workerInvalidateCount));
            Assert.Empty(queued);
        }
    }

    private sealed class CountingAssetReferencePropertyGrid : AssetReferencePropertyGrid
    {
        public int RefreshCallCount { get; private set; }

        public override void Refresh()
        {
            RefreshCallCount++;
            base.Refresh();
        }
    }

    [Fact]
    public void AssetReferencePropertyGrid_CoalescesRepeatedUiThreadNotificationsViaDeferredPost()
    {
        RunOnSta(() =>
        {
            var notifier = new FakeAssetReferenceNotifier();
            using var form = new Form { ShowInTaskbar = false };
            using var grid = new CountingAssetReferencePropertyGrid
            {
                AssetReferenceNotifier = notifier,
            };
            form.Controls.Add(grid);
            _ = grid.Handle;

            Assert.True(grid.IsHandleCreated);
            Assert.Equal(1, notifier.SubscriberCount);

            int refreshesBefore = grid.RefreshCallCount;

            // Repeated UI-thread notifications must defer via PostDeferred and coalesce into a single Refresh.
            notifier.RaiseChanged();
            notifier.RaiseChanged();
            notifier.RaiseChanged();

            Assert.Equal(refreshesBefore, grid.RefreshCallCount);

            Application.DoEvents();

            Assert.Equal(refreshesBefore + 1, grid.RefreshCallCount);

            // A second burst after flushing coalesces into one additional Refresh.
            notifier.RaiseChanged();
            notifier.RaiseChanged();

            Assert.Equal(refreshesBefore + 1, grid.RefreshCallCount);

            Application.DoEvents();

            Assert.Equal(refreshesBefore + 2, grid.RefreshCallCount);
        });
    }

    #endregion

    #region AssetReferenceGridWindowLifecycleCoordinator & AssetReferencePropertyGrid handle lifecycle

    [Fact]
    public void AssetReferenceGridWindowLifecycleCoordinator_AttachDetachAndReattach_TracksHandleAndPreventsDuplicateAssign()
    {
        bool ownerAlive = true;
        bool viewAlive = true;
        IntPtr currentHandle = IntPtr.Zero;
        var assignedHandles = new List<IntPtr>();
        var callLog = new List<string>();
        int releaseCount = 0;
        int unsubscribeCount = 0;
        int disposeResourcesCount = 0;

        using var coordinator = new AssetReferenceGridWindowLifecycleCoordinator(
            isOwnerAlive: () => ownerAlive,
            isViewAlive: () => viewAlive,
            getViewHandle: () => currentHandle,
            assignHandle: handle =>
            {
                assignedHandles.Add(handle);
                callLog.Add($"assign:{handle}");
            },
            releaseHandle: () =>
            {
                releaseCount++;
                callLog.Add("release");
            },
            unsubscribeEvents: () => unsubscribeCount++,
            disposeResources: () => disposeResourcesCount++);

        // Initial state before any handle is created.
        Assert.False(coordinator.IsDisposed);
        Assert.False(coordinator.IsAttached);
        Assert.Equal(IntPtr.Zero, coordinator.AttachedHandle);
        Assert.False(coordinator.CanInteract);

        // Zero handle, dead owner, or dead view must not attach.
        Assert.False(coordinator.OnViewHandleCreated());
        currentHandle = new IntPtr(0x1001);
        ownerAlive = false;
        Assert.False(coordinator.OnViewHandleCreated());
        ownerAlive = true;
        viewAlive = false;
        Assert.False(coordinator.OnViewHandleCreated());
        Assert.Empty(assignedHandles);
        Assert.False(coordinator.IsAttached);

        // Valid handle attaches once.
        viewAlive = true;
        Assert.True(coordinator.OnViewHandleCreated());
        Assert.True(coordinator.IsAttached);
        Assert.Equal(new IntPtr(0x1001), coordinator.AttachedHandle);
        Assert.True(coordinator.CanInteract);
        Assert.Equal([new IntPtr(0x1001)], assignedHandles);

        // Duplicate notification for the same handle is a no-op.
        Assert.False(coordinator.OnViewHandleCreated());
        Assert.Single(assignedHandles);
        Assert.Equal(0, releaseCount);

        // Handle destruction detaches once.
        Assert.True(coordinator.OnViewHandleDestroyed());
        Assert.False(coordinator.IsAttached);
        Assert.Equal(IntPtr.Zero, coordinator.AttachedHandle);
        Assert.False(coordinator.CanInteract);
        Assert.Equal(1, releaseCount);

        // Duplicate destruction is a no-op.
        Assert.False(coordinator.OnViewHandleDestroyed());
        Assert.Equal(1, releaseCount);

        // Child handle recreation re-attaches cleanly.
        currentHandle = new IntPtr(0x2002);
        Assert.True(coordinator.OnViewHandleCreated());
        Assert.True(coordinator.IsAttached);
        Assert.Equal(new IntPtr(0x2002), coordinator.AttachedHandle);
        Assert.True(coordinator.CanInteract);
        Assert.Equal([new IntPtr(0x1001), new IntPtr(0x2002)], assignedHandles);

        // Changing to a new handle while still attached detaches old handle before assigning new handle.
        callLog.Clear();
        currentHandle = new IntPtr(0x3003);
        Assert.True(coordinator.OnViewHandleCreated());
        Assert.Equal(["release", $"assign:{new IntPtr(0x3003)}"], callLog);
        Assert.Equal(new IntPtr(0x3003), coordinator.AttachedHandle);
        Assert.Equal(2, releaseCount);
        Assert.Equal(0, unsubscribeCount);
        Assert.Equal(0, disposeResourcesCount);
    }

    [Fact]
    public void AssetReferenceGridWindowLifecycleCoordinator_Dispose_IsIdempotentAndPreventsReattach()
    {
        IntPtr currentHandle = new IntPtr(0x4004);
        int assignCount = 0;
        int releaseCount = 0;
        int unsubscribeCount = 0;
        int disposeResourcesCount = 0;

        var attachedCoordinator = new AssetReferenceGridWindowLifecycleCoordinator(
            isOwnerAlive: () => true,
            isViewAlive: () => true,
            getViewHandle: () => currentHandle,
            assignHandle: _ => assignCount++,
            releaseHandle: () => releaseCount++,
            unsubscribeEvents: () => unsubscribeCount++,
            disposeResources: () => disposeResourcesCount++);

        Assert.True(attachedCoordinator.OnViewHandleCreated());
        Assert.Equal(1, assignCount);

        // First Dispose unsubscribes, disposes resources, and releases handle once.
        attachedCoordinator.Dispose();
        Assert.True(attachedCoordinator.IsDisposed);
        Assert.False(attachedCoordinator.IsAttached);
        Assert.Equal(IntPtr.Zero, attachedCoordinator.AttachedHandle);
        Assert.False(attachedCoordinator.CanInteract);
        Assert.Equal(1, unsubscribeCount);
        Assert.Equal(1, disposeResourcesCount);
        Assert.Equal(1, releaseCount);

        // Repeated Dispose and subsequent handle events are no-ops.
        attachedCoordinator.Dispose();
        attachedCoordinator.Dispose();
        Assert.False(attachedCoordinator.OnViewHandleCreated());
        Assert.False(attachedCoordinator.OnViewHandleDestroyed());
        Assert.Equal(1, assignCount);
        Assert.Equal(1, unsubscribeCount);
        Assert.Equal(1, disposeResourcesCount);
        Assert.Equal(1, releaseCount);

        // If already detached by HandleDestroyed, Dispose must not call releaseHandle again.
        int detachedReleaseCount = 0;
        int detachedUnsubscribeCount = 0;
        int detachedDisposeResourcesCount = 0;

        var detachedCoordinator = new AssetReferenceGridWindowLifecycleCoordinator(
            isOwnerAlive: () => true,
            isViewAlive: () => true,
            getViewHandle: () => new IntPtr(0x5005),
            assignHandle: _ => { },
            releaseHandle: () => detachedReleaseCount++,
            unsubscribeEvents: () => detachedUnsubscribeCount++,
            disposeResources: () => detachedDisposeResourcesCount++);

        Assert.True(detachedCoordinator.OnViewHandleCreated());
        Assert.True(detachedCoordinator.OnViewHandleDestroyed());
        Assert.Equal(1, detachedReleaseCount);

        detachedCoordinator.Dispose();
        detachedCoordinator.Dispose();
        Assert.Equal(1, detachedUnsubscribeCount);
        Assert.Equal(1, detachedDisposeResourcesCount);
        Assert.Equal(1, detachedReleaseCount);
    }

    [Fact]
    public void AssetReferenceGridWindowLifecycleCoordinator_CanInteract_GuardsReentrantWndProcDisposalAndPostDisposeMouseEvents()
    {
        bool ownerAlive = true;
        bool viewAlive = true;
        int postBasePaintCount = 0;
        int toolTipUpdateCount = 0;

        var coordinator = new AssetReferenceGridWindowLifecycleCoordinator(
            isOwnerAlive: () => ownerAlive,
            isViewAlive: () => viewAlive,
            getViewHandle: () => new IntPtr(0x6006),
            assignHandle: _ => { },
            releaseHandle: () => { },
            unsubscribeEvents: () => { },
            disposeResources: () => { });

        Assert.True(coordinator.OnViewHandleCreated());
        Assert.True(coordinator.CanInteract);

        // Simulate WndProc where base.WndProc re-entrantly disposes the window.
        void SimulateWndProc(Action baseWndProc)
        {
            if (!coordinator.CanInteract)
                return;
            baseWndProc();
            if (!coordinator.CanInteract)
                return;
            postBasePaintCount++;
        }

        void SimulateMouseOrToolTip()
        {
            if (!coordinator.CanInteract)
                return;
            toolTipUpdateCount++;
        }

        // Normal live WndProc and mouse events run.
        SimulateWndProc(() => { });
        SimulateMouseOrToolTip();
        Assert.Equal(1, postBasePaintCount);
        Assert.Equal(1, toolTipUpdateCount);

        // Dead owner or dead view blocks interaction even before Dispose.
        ownerAlive = false;
        SimulateMouseOrToolTip();
        Assert.Equal(1, toolTipUpdateCount);
        ownerAlive = true;
        viewAlive = false;
        SimulateMouseOrToolTip();
        Assert.Equal(1, toolTipUpdateCount);
        viewAlive = true;

        // Re-entrant HandleDestroyed during base.WndProc skips post-base paint.
        SimulateWndProc(() => coordinator.OnViewHandleDestroyed());
        Assert.Equal(1, postBasePaintCount);

        // Post-detach mouse events are skipped.
        SimulateMouseOrToolTip();
        Assert.Equal(1, toolTipUpdateCount);

        // Re-attach, then simulate re-entrant Dispose during base.WndProc.
        Assert.True(coordinator.OnViewHandleCreated());
        SimulateWndProc(() => coordinator.Dispose());
        Assert.Equal(1, postBasePaintCount);

        // Post-dispose WndProc and mouse events are skipped.
        SimulateWndProc(() => { });
        SimulateMouseOrToolTip();
        Assert.Equal(1, postBasePaintCount);
        Assert.Equal(1, toolTipUpdateCount);
    }

    private sealed class LifecycleTestAssetReferencePropertyGrid : AssetReferencePropertyGrid
    {
        public void InvokeOnHandleCreated() => OnHandleCreated(EventArgs.Empty);

        public void RemoveTableChildren()
        {
            Control[] tables = Controls.Cast<Control>()
                .Where(control => control.AccessibilityObject.Role == AccessibleRole.Table)
                .ToArray();
            foreach (Control table in tables)
                Controls.Remove(table);
        }
    }

    private static ReferenceGridWindow GetGridWindow(AssetReferencePropertyGrid grid) =>
        (ReferenceGridWindow)typeof(AssetReferencePropertyGrid)
            .GetField("gridWindow", BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(grid);

    [Fact]
    public void AssetReferencePropertyGrid_RepeatedOnHandleCreated_DisposesPreviousGridWindow()
    {
        RunOnSta(() =>
        {
            var notifier = new FakeAssetReferenceNotifier();
            using var form = new Form { ShowInTaskbar = false };
            using var grid = new LifecycleTestAssetReferencePropertyGrid
            {
                AssetReferenceNotifier = notifier,
            };
            form.Controls.Add(grid);
            _ = grid.Handle;

            ReferenceGridWindow firstWindow = GetGridWindow(grid);
            Assert.NotNull(firstWindow);
            Assert.False(firstWindow.IsDisposed);
            Assert.NotEqual(IntPtr.Zero, firstWindow.Handle);
            Assert.Equal(1, notifier.SubscriberCount);

            grid.InvokeOnHandleCreated();

            ReferenceGridWindow secondWindow = GetGridWindow(grid);
            Assert.NotNull(secondWindow);
            Assert.NotSame(firstWindow, secondWindow);
            Assert.True(firstWindow.IsDisposed);
            Assert.Equal(IntPtr.Zero, firstWindow.Handle);
            Assert.False(secondWindow.IsDisposed);
            Assert.NotEqual(IntPtr.Zero, secondWindow.Handle);
            Assert.Equal(1, notifier.SubscriberCount);
        });
    }

    [Fact]
    public void AssetReferencePropertyGrid_OnHandleCreated_WithoutTableChild_SkipsHookWithoutThrowing()
    {
        RunOnSta(() =>
        {
            var notifier = new FakeAssetReferenceNotifier();
            using var grid = new LifecycleTestAssetReferencePropertyGrid
            {
                AssetReferenceNotifier = notifier,
            };

            grid.RemoveTableChildren();
            grid.InvokeOnHandleCreated();

            Assert.Null(GetGridWindow(grid));
            Assert.Equal(0, notifier.SubscriberCount);
        });
    }

    [Fact]
    public void AssetReferencePropertyGrid_DisposeWithoutHandleDestruction_UnsubscribesAndGuardsNotifierSetter()
    {
        RunOnSta(() =>
        {
            // Case 1: Dispose without ever creating a handle.
            var notifier1 = new FakeAssetReferenceNotifier();
            var notifier2 = new FakeAssetReferenceNotifier();
            var uncreatedGrid = new AssetReferencePropertyGrid
            {
                AssetReferenceNotifier = notifier1,
            };

            Assert.False(uncreatedGrid.IsHandleCreated);
            uncreatedGrid.Dispose();
            Assert.Equal(0, notifier1.SubscriberCount);
            Assert.Null(GetGridWindow(uncreatedGrid));

            // Setting AssetReferenceNotifier after disposal must not subscribe.
            uncreatedGrid.AssetReferenceNotifier = notifier2;
            Assert.Equal(0, notifier2.SubscriberCount);

            // Case 2: Dispose after handle creation unsubscribes and disposes gridWindow.
            using var form = new Form { ShowInTaskbar = false };
            var createdGrid = new AssetReferencePropertyGrid
            {
                AssetReferenceNotifier = notifier1,
            };
            form.Controls.Add(createdGrid);
            _ = createdGrid.Handle;

            ReferenceGridWindow window = GetGridWindow(createdGrid);
            Assert.NotNull(window);
            Assert.Equal(1, notifier1.SubscriberCount);

            createdGrid.Dispose();
            Assert.Equal(0, notifier1.SubscriberCount);
            Assert.Null(GetGridWindow(createdGrid));
            Assert.True(window.IsDisposed);
            Assert.Equal(IntPtr.Zero, window.Handle);

            createdGrid.AssetReferenceNotifier = notifier2;
            Assert.Equal(0, notifier2.SubscriberCount);
        });
    }

    [Fact]
    public void ReferenceGridWindow_MultipleDisposeAndPostDisposeEvents_DoNotThrow()
    {
        RunOnSta(() =>
        {
            using var form = new Form { ShowInTaskbar = false };
            using var grid = new AssetReferencePropertyGrid();
            form.Controls.Add(grid);
            _ = grid.Handle;

            ReferenceGridWindow window = GetGridWindow(grid);
            Assert.NotNull(window);
            Assert.False(window.IsDisposed);
            Assert.NotEqual(IntPtr.Zero, window.Handle);

            // Repeated Dispose must be idempotent.
            window.Dispose();
            window.Dispose();
            window.Dispose();
            Assert.True(window.IsDisposed);
            Assert.Equal(IntPtr.Zero, window.Handle);

            // Post-dispose mouse and tooltip handlers must exit cleanly without throwing.
            MethodInfo onMouseMove = typeof(ReferenceGridWindow).GetMethod("ViewMouseMove", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo onMouseLeave = typeof(ReferenceGridWindow).GetMethod("ViewMouseLeave", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo updateToolTip = typeof(ReferenceGridWindow).GetMethod("UpdateToolTip", BindingFlags.Instance | BindingFlags.NonPublic);

            onMouseMove.Invoke(window, [grid, new MouseEventArgs(MouseButtons.None, 0, 10, 10, 0)]);
            onMouseLeave.Invoke(window, [grid, EventArgs.Empty]);
            updateToolTip.Invoke(window, null);
        });
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "WinForms STA test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void ArchiveEditorManager_ImplementsIAssetReferenceNotifier()
    {
        var manager = new ArchiveEditorManager();
        IAssetReferenceNotifier notifier = manager;
        int calls = 0;

        notifier.AssetReferencesChanged += () => calls++;
        manager.NotifyAssetReferencesChanged();

        Assert.Equal(1, calls);
    }

    #endregion

    #region AssetEditorLifecycleHelper pruning and rollback

    private sealed class FakeTrackedEditor
    {
        public string Name { get; }
        public bool IsDisposed { get; set; }
        public bool Disposing { get; set; }
        public int DisposeCount { get; private set; }
        public bool IsAlive => !IsDisposed && !Disposing;

        public FakeTrackedEditor(string name) => Name = name;

        public void Dispose()
        {
            DisposeCount++;
            IsDisposed = true;
        }
    }

    [Fact]
    public void AssetEditorLifecycleHelper_PrunesDisposedAndDisposingEditorsAcrossLookupAndIteration()
    {
        var disposedMatch = new FakeTrackedEditor("target") { IsDisposed = true };
        var disposingOther = new FakeTrackedEditor("other") { Disposing = true };
        var liveMatch = new FakeTrackedEditor("target");
        var liveOther = new FakeTrackedEditor("other");

        var editors = new List<FakeTrackedEditor> { disposedMatch, null, disposingOther, liveMatch, liveOther };

        // FindLive must skip disposedMatch, prune dead entries, and return liveMatch.
        var found = AssetEditorLifecycleHelper.FindLive(editors, e => e != null && e.IsAlive, e => e.Name == "target");
        Assert.Same(liveMatch, found);
        Assert.Equal(2, editors.Count);
        Assert.Contains(liveMatch, editors);
        Assert.Contains(liveOther, editors);

        // Mark liveMatch disposed and verify GetLive prunes it and returns only liveOther.
        liveMatch.IsDisposed = true;
        var live = AssetEditorLifecycleHelper.GetLive(editors, e => e != null && e.IsAlive);
        Assert.Single(live);
        Assert.Same(liveOther, live[0]);
        Assert.Single(editors);
        Assert.Same(liveOther, editors[0]);
    }

    [Fact]
    public void AssetEditorLifecycleHelper_OpenWithRollback_RegistersOnSuccess_AndDisposesAndCleansUpOnFailure()
    {
        var registered = new List<FakeTrackedEditor>();
        int cleanupCalls = 0;

        // Success path
        var okEditor = new FakeTrackedEditor("ok");
        AssetEditorLifecycleHelper.OpenWithRollback(
            okEditor,
            dockAndShow: _ => { },
            register: registered.Add,
            cleanupOnFailure: _ => cleanupCalls++,
            isDisposed: e => e.IsDisposed,
            disposeEditor: e => e.Dispose());

        Assert.Single(registered);
        Assert.Same(okEditor, registered[0]);
        Assert.Equal(0, cleanupCalls);
        Assert.Equal(0, okEditor.DisposeCount);

        // Dock/Show throws -> cleans up, disposes editor once, does not register, rethrows
        var failedEditor = new FakeTrackedEditor("failed");
        Assert.Throws<InvalidOperationException>((Action)(() =>
            AssetEditorLifecycleHelper.OpenWithRollback(
                failedEditor,
                dockAndShow: _ => throw new InvalidOperationException("Simulated dock failure."),
                register: registered.Add,
                cleanupOnFailure: _ => cleanupCalls++,
                isDisposed: e => e.IsDisposed,
                disposeEditor: e => e.Dispose())));

        Assert.Single(registered);
        Assert.DoesNotContain(failedEditor, registered);
        Assert.Equal(1, cleanupCalls);
        Assert.Equal(1, failedEditor.DisposeCount);
        Assert.True(failedEditor.IsDisposed);

        // Already disposed when failure occurs -> still runs cleanup but does not double-dispose
        var alreadyDisposedEditor = new FakeTrackedEditor("already-disposed") { IsDisposed = true };
        Assert.Throws<InvalidOperationException>((Action)(() =>
            AssetEditorLifecycleHelper.OpenWithRollback(
                alreadyDisposedEditor,
                dockAndShow: _ => throw new InvalidOperationException("Simulated Show failure."),
                register: registered.Add,
                cleanupOnFailure: _ => cleanupCalls++,
                isDisposed: e => e.IsDisposed,
                disposeEditor: e => e.Dispose())));

        Assert.Equal(2, cleanupCalls);
        Assert.Equal(0, alreadyDisposedEditor.DisposeCount);
    }

    #endregion

    #region InternalFlyEditor legacy AssetFLY playback rebuild

    [Fact]
    public void InternalFlyEditor_SyncFramesToHost_RebuildsPlaybackControllerForLegacyAssetFlyEdits()
    {
        var legacyFly = (AssetFLY)RuntimeHelpers.GetUninitializedObject(typeof(AssetFLY));
        legacyFly.assetID = 0x91000001u;
        legacyFly.assetName = "LEGACY_FLY_EDIT";
        legacyFly.assetType = EvilHop.Common.AssetType.Fly;

        var frame0 = new FlyFrame { FrameNumber = 0, CameraPosition = new WireVector(1f, 2f, 3f) };
        var frame1 = new FlyFrame { FrameNumber = 1, CameraPosition = new WireVector(4f, 5f, 6f) };
        legacyFly.Frames = [frame0, frame1];

        var legacyHost = AssetHost.FromLegacy(legacyFly, Platform.GameCube);
        var playbackController = new FlyPlaybackController();
        playbackController.Rebuild(legacyFly.Frames);

        Assert.Equal(1, playbackController.MaxFrame);
        Assert.True(playbackController.TryGetFrame(1, out _));
        Assert.False(playbackController.TryGetFrame(5, out _));

        // Simulate propertyGridSpecific_PropertyValueChanged / buttonGetView_Click editing a frame.
        frame1.FrameNumber = 5;
        frame1.CameraPosition = new WireVector(10f, 20f, 30f);

        int propertyChangedCount = 0;
        legacyFly.PropertyChanged += _ => propertyChangedCount++;

        InternalFlyEditor.SyncFramesToHost([frame0, frame1], legacyHost, (LegacyAsset)legacyFly, playbackController);

        Assert.Equal(1, propertyChangedCount);
        Assert.Equal(5, playbackController.MaxFrame);
        Assert.False(playbackController.TryGetFrame(1, out _));
        Assert.True(playbackController.TryGetFrame(5, out FlyFrame updated));
        Assert.Same(frame1, updated);
        Assert.Equal(10f, (float)updated.CameraPosition.X);
        Assert.Equal(20f, (float)updated.CameraPosition.Y);
        Assert.Equal(30f, (float)updated.CameraPosition.Z);
    }

    [Fact]
    public void InternalFlyEditor_SyncFramesToHost_RebuildsPlaybackControllerForEvilHopFlyAssetEdits()
    {
        var evilFly = new FlyAsset { Id = new AssetId(0x91000002u), Name = "EVILHOP_FLY_EDIT" };
        var evilHost = AssetHost.FromEvilHop(evilFly, GameVersion.BFBB, Platform.GameCube);
        var playbackController = new FlyPlaybackController();

        var frame0 = new FlyFrame { FrameNumber = 0, CameraPosition = new WireVector(1f, 2f, 3f) };
        var frame4 = new FlyFrame { FrameNumber = 4, CameraPosition = new WireVector(7f, 8f, 9f) };

        int hostChangedCount = 0;
        evilHost.PropertyChanged += (_, _) => hostChangedCount++;

        InternalFlyEditor.SyncFramesToHost([frame0, frame4], evilHost, null, playbackController);

        Assert.Equal(1, hostChangedCount);
        Assert.Equal(2, evilFly.Keys.Count);
        Assert.Equal(4, evilFly.Keys[1].Frame);
        Assert.Equal(4, playbackController.MaxFrame);
        Assert.True(playbackController.TryGetFrame(4, out FlyFrame updated));
        Assert.Equal(7f, (float)updated.CameraPosition.X);
    }

    #endregion
}
