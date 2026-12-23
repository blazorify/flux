using System.Collections.Immutable;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Tests.Unit.Fixtures;
using Xunit;

namespace Blazorify.Flux.Tests.Unit;

public class DispatcherTests {
	// === Helpers ===

	// xUnit's SyncContext would make Store post notifications to a deferred queue;
	// clear it so callbacks fire inline and synchronous asserts can see them.
	private static void ClearSyncContext() =>
		SynchronizationContext.SetSynchronizationContext(null);

	private static Store BuildStoreWithDispatcher(out Dispatcher dispatcher) {
		ClearSyncContext();
		TestServices.BuildWithStore(out var store, out dispatcher);
		store.AddFeature<TestState>(new TestFeature());
		return store;
	}

	// === Dispatch overloads ===

	[Fact]
	public void Dispatch_WhenTypedActionDispatched_ProcessesAction() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch<TestActions.Increment>();

		Assert.Equal(1, store.GetFeature<TestState>()!.State.Counter);
	}

	[Fact]
	public void Dispatch_WhenActionInstanceDispatched_ProcessesAction() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch(new TestActions.Increment());

		Assert.Equal(1, store.GetFeature<TestState>()!.State.Counter);
	}

	[Fact]
	public void Dispatch_WhenFactoryFunctionDispatched_ProcessesAction() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch(() => new TestActions.IncrementBy(5));

		Assert.Equal(5, store.GetFeature<TestState>()!.State.Counter);
	}

	[Fact]
	public void Dispatch_WhenTransformFunctionDispatched_ProcessesAction() {
		// The transform overload requires `where TAction : new()`, so only payload-less
		// actions qualify; identity `a => a` is the minimal way to exercise the path.
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch<TestActions.Increment>(a => a);

		Assert.Equal(1, store.GetFeature<TestState>()!.State.Counter);
	}

	[Fact]
	public void Dispatch_WhenIActionDispatched_ProcessesAction() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch((IAction)new TestActions.Increment());

		Assert.Equal(1, store.GetFeature<TestState>()!.State.Counter);
	}

	// === Guards ===

	[Fact]
	public void Dispatch_WhenNullAction_ThrowsArgumentNullException() {
		var _ = BuildStoreWithDispatcher(out var dispatcher);

		Assert.Throws<ArgumentNullException>(() => dispatcher.Dispatch((IAction)null!));
	}

	// === Queue ordering ===

	[Fact]
	public void Dispatch_WhenMultipleActions_ProcessesInOrder() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch(new TestActions.Increment());
		dispatcher.Dispatch(new TestActions.Increment());
		dispatcher.Dispatch(new TestActions.Increment());

		Assert.Equal(3, store.GetFeature<TestState>()!.State.Counter);
	}

	[Fact]
	public void Dispatch_WhenActionUnknown_DoesNothing() {
		// Unregistered has no matching reducer in TestFeature; state must be unchanged.
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch(new TestActions.Unregistered());

		Assert.Equal(0, store.GetFeature<TestState>()!.State.Counter);
		Assert.Equal(string.Empty, store.GetFeature<TestState>()!.State.Name);
	}

	// === Concurrency ===

	[Fact]
	public void Dispatch_WhenCalledConcurrently_ProcessesAllActions() {
		// 4950 = sum 0..99; addition is commutative, so parallel ordering doesn't change the total.
		var store = BuildStoreWithDispatcher(out var dispatcher);

		Parallel.For(0, 100, i => dispatcher.Dispatch(new TestActions.IncrementBy(i)));

		Assert.Equal(4950, store.GetFeature<TestState>()!.State.Counter);
	}

	[Fact]
	public void Dispatch_WhenConcurrentAndSequential_NoActionsLost() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		for (var i = 0; i < 50; i++) {
			dispatcher.Dispatch(new TestActions.Increment());
		}

		Parallel.For(0, 50, _ => dispatcher.Dispatch(new TestActions.Increment()));

		Assert.Equal(100, store.GetFeature<TestState>()!.State.Counter);
	}

	/// <summary>
	/// Four threads dispatch 500 numbered actions each at the same time; each thread's actions must be
	/// applied in the order that thread dispatched them. Every dispatching thread used to drain the shared
	/// queue, so two threads could take one thread's consecutive actions and apply them in either order:
	/// 113 of 200 probe runs did.
	/// </summary>
	[Fact]
	public void Dispatch_FromManyThreads_AppliesEachThreadsActionsInOrder() {
		for (var run = 0; run < 20; run++) {
			ClearSyncContext();
			TestServices.BuildWithStore(out var store, out var dispatcher);
			store.AddFeature<LogState>(new LogFeature());

			Parallel.For(0, 4, thread => {
				for (var index = 0; index < 500; index++) {
					dispatcher.Dispatch(new Record(thread, index));
				}
			});

			var log = store.GetFeature<LogState>()!.State.Entries;
			Assert.Equal(2000, log.Count);
			for (var thread = 0; thread < 4; thread++) {
				Assert.Equal(Enumerable.Range(0, 500), log.Where(entry => entry.Thread == thread).Select(entry => entry.Index));
			}
		}
	}

	/// <summary>
	/// Two subscribers, each notified on its own thread, dispatch while being notified. Both dispatches must
	/// finish. Each thread used to hold its subscriber's gate while delivering the other's dispatch to the
	/// other subscriber, so the two threads waited on each other forever.
	/// </summary>
	[Fact]
	public void Dispatch_WhenSubscribersOnTwoThreadsDispatch_BothFinish() {
		ClearSyncContext();
		TestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature<TestState>(new TestFeature());
		store.AddFeature<LogState>(new LogFeature());
		using var meeting = new Barrier(2);
		var counterDispatched = 0;
		var logDispatched = 0;

		using var counterSubscriber = store.Subscribe<TestState>(state => {
			if (state.Counter == 1 && Interlocked.Exchange(ref counterDispatched, 1) == 0) {
				meeting.SignalAndWait(TimeSpan.FromSeconds(1));
				dispatcher.Dispatch(new Record(0, 1));
			}
		});
		using var logSubscriber = store.Subscribe<LogState>(state => {
			if (state.Entries.Count == 1 && Interlocked.Exchange(ref logDispatched, 1) == 0) {
				meeting.SignalAndWait(TimeSpan.FromSeconds(1));
				dispatcher.Dispatch(new TestActions.Increment());
			}
		});

		var first = new Thread(() => dispatcher.Dispatch(new TestActions.Increment())) { IsBackground = true };
		var second = new Thread(() => dispatcher.Dispatch(new Record(1, 0))) { IsBackground = true };
		first.Start();
		second.Start();

		Assert.True(first.Join(TimeSpan.FromSeconds(10)), "The first dispatch never finished.");
		Assert.True(second.Join(TimeSpan.FromSeconds(10)), "The second dispatch never finished.");
		Assert.Equal(2, store.GetFeature<TestState>()!.State.Counter);
		Assert.Equal(2, store.GetFeature<LogState>()!.State.Entries.Count);
	}

	/// <summary>
	/// While one thread is applying actions, a dispatch from another thread queues its action and returns
	/// before it is applied; the applying thread applies it next. Code that reads state right after Dispatch
	/// can see the state before its own action when another circuit is dispatching at the same time.
	/// </summary>
	[Fact]
	public void Dispatch_WhileAnotherThreadIsApplying_ReturnsBeforeTheActionIsApplied() {
		var store = BuildStoreWithDispatcher(out var dispatcher);
		using var inside = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		using var sub = store.Subscribe<TestState>(state => {
			if (state.Counter == 1) {
				inside.Set();
				release.Wait(TimeSpan.FromSeconds(10));
			}
		});
		var applying = new Thread(() => dispatcher.Dispatch(new TestActions.Increment())) { IsBackground = true };
		applying.Start();
		Assert.True(inside.Wait(TimeSpan.FromSeconds(10)));

		dispatcher.Dispatch(new TestActions.IncrementBy(10));
		var afterDispatch = store.GetFeature<TestState>()!.State.Counter;
		release.Set();
		Assert.True(applying.Join(TimeSpan.FromSeconds(10)));

		Assert.Equal(1, afterDispatch);
		Assert.Equal(11, store.GetFeature<TestState>()!.State.Counter);
	}

	// === Error recovery ===

	/// <summary>
	/// An action is applied by another thread, and its effect waits for the page that dispatched it. A page's
	/// context need not carry the ambient values along, and the effect must still see those of its dispatcher.
	/// </summary>
	[Fact]
	public void Dispatch_WhenTheEffectIsPosted_RunsItInTheDispatchersContext() {
		SynchronizationContext.SetSynchronizationContext(null);
		var visitor = new AsyncLocal<String?>();
		var page = new QueueingSyncContext();
		var seen = new List<String?>();
		using var held = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();

		TestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature<SecondaryState>(new EffectFeature { Effect = () => { seen.Add(visitor.Value); } });
		store.AddFeature<TestState>(new TestFeature());
		using var holding = store.Subscribe<TestState>(state => {
			if (state.Counter == 1) {
				held.Set();
				release.Wait(TimeSpan.FromSeconds(10));
			}
		});

		var applying = Task.Run(() => {
			visitor.Value = "A";
			dispatcher.Dispatch(new TestActions.Increment());
		});
		Assert.True(held.Wait(TimeSpan.FromSeconds(10)));

		var dispatching = new Thread(() => {
			visitor.Value = "B";
			SynchronizationContext.SetSynchronizationContext(page);
			dispatcher.Dispatch(new TestActions.Unregistered());
		});
		dispatching.Start();
		dispatching.Join();
		release.Set();
		Assert.True(applying.Wait(TimeSpan.FromSeconds(10)));
		Assert.Empty(seen);

		visitor.Value = "somebody else";
		page.RunAll();

		Assert.Equal(["B"], seen);
	}

	private sealed class EffectFeature : Feature<SecondaryState> {
		public new Action Effect { get; init; } = () => { };

		protected override void ConfigureReducers(ReducerBuilder builder) {
		}

		protected override void ConfigureEffects(EffectBuilder builder) {
			builder.On<TestActions.Unregistered>((_, _) => { this.Effect(); });
		}
	}

	[Fact]
	public void Dispatch_WhenReducerThrows_ContinuesProcessingRemainingActions() {
		var store = BuildStoreWithDispatcher(out var dispatcher);

		dispatcher.Dispatch(new TestActions.Increment());
		dispatcher.Dispatch(new TestActions.Throw());
		dispatcher.Dispatch(new TestActions.Increment());

		Assert.Equal(2, store.GetFeature<TestState>()!.State.Counter);
	}

	// === Fixtures ===

	public record Record(int Thread, int Index) : IAction;

	public record LogState {
		public ImmutableList<(int Thread, int Index)> Entries { get; init; } = [];
	}

	public class LogFeature : Feature<LogState> {
		protected override void ConfigureReducers(ReducerBuilder builder) {
			builder.On<Record>((state, action) => state with {
				Entries = state.Entries.Add((action.Thread, action.Index)),
			});
		}

		protected override void ConfigureEffects(EffectBuilder builder) {
		}
	}
}
