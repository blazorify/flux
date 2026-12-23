using System.Runtime.CompilerServices;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Tests.Unit.Fixtures;
using Xunit;

namespace Blazorify.Flux.Tests.Unit;

public class ParameterizedSelectorTests {
	// === Helpers ===

	// xUnit may set a SyncContext on the test thread; Store captures it on
	// construction and would Post notifications to a deferred queue, breaking
	// synchronous asserts. Clear it first so callbacks fire inline.
	private static void ClearSyncContext() =>
		SynchronizationContext.SetSynchronizationContext(null);

	private static readonly Func<TestState, int, int> SharedProjector =
		(state, offset) => state.Counter + offset;

	// === Memory ===

	/// <summary>
	/// A component selects with a lambda that captures a local, then drops the selector. Nothing in the
	/// store may keep it alive. The store cached one selector per such call and never dropped any: 1000
	/// for 1000 calls in the probe.
	/// </summary>
	[Fact]
	public void Select_WithCapturingProjector_SelectorIsDroppedWithItsLastReference() {
		ClearSyncContext();
		TestServices.BuildWithStore(out var store, out _);

		var dropped = SelectAndDrop(store);
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		Assert.False(dropped.TryGetTarget(out _));
		GC.KeepAlive(store);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference<ISelector<TestState, int>> SelectAndDrop(Store store) {
		var local = 5;

		return new WeakReference<ISelector<TestState, int>>(
			store.Select<TestState, int, int>((state, offset) => state.Counter + offset + local, 1)
		);
	}

	// === Projection ===

	[Fact]
	public void Select_PerArgProjectorRunsOncePerArg() {
		ClearSyncContext();
		TestServices.BuildWithStore(out var store, out _);
		var invocations = 0;
		Func<TestState, int, int> projector = (state, offset) => {
			invocations++;
			return state.Counter + offset;
		};

		var selector = store.Select<TestState, int, int>(projector, 5);
		var state = new TestState { Counter = 10 };
		selector.Select(state);
		selector.Select(state);

		Assert.Equal(1, invocations);
	}

	// === Null validation ===

	[Fact]
	public void Select_NullProjector_ThrowsArgumentNullException() {
		ClearSyncContext();
		TestServices.BuildWithStore(out var store, out _);

		Assert.Throws<ArgumentNullException>(() =>
			store.Select<TestState, int, int>(null!, 5)
		);
#pragma warning disable CS0618
		Assert.Throws<ArgumentNullException>(() =>
			store.Select<TestState, int, int>(null!, 5, EqualityComparer<int>.Default)
		);
#pragma warning restore CS0618
	}

	[Fact]
	public void Select_NullArgComparer_ThrowsArgumentNullException() {
		ClearSyncContext();
		TestServices.BuildWithStore(out var store, out _);

#pragma warning disable CS0618
		Assert.Throws<ArgumentNullException>(() =>
			store.Select<TestState, int, int>(SharedProjector, 5, null!)
		);
#pragma warning restore CS0618
	}
}
