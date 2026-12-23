using Blazorify.Flux.Tests.Integration.Fixtures;
using Xunit;

namespace Blazorify.Flux.Tests.Integration;

public class SyncContextTests {

	// xUnit v2's AsyncTestSyncContext leaves Current non-null on the test thread; tests that assert inline-invocation must null Current before constructing Store.
	private static void ClearSyncContext() =>
		SynchronizationContext.SetSynchronizationContext(null);

	[Fact]
	public void Notify_WhenSyncContextSet_PostsCallbackToContext() {
		IntegrationTestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature<IntegrationTestState>(new IntegrationTestFeature());

		var recording = new RecordingSyncContext();
		SynchronizationContext.SetSynchronizationContext(recording);
		try {
			using var sub = store.Subscribe<IntegrationTestState>(_ => { });
			var beforeDispatch = recording.Posts.Count;

			dispatcher.Dispatch(new IntegrationTestActions.Increment());

			Assert.True(
				recording.Posts.Count > beforeDispatch,
				"Dispatch should add at least one Post beyond the subscribe-time replay"
			);
		} finally {
			SynchronizationContext.SetSynchronizationContext(null);
		}
	}

	[Fact]
	public void Notify_WhenSyncContextNull_InvokesCallbackInline() {
		ClearSyncContext();
		IntegrationTestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature<IntegrationTestState>(new IntegrationTestFeature());

		var observed = new List<int>();
		using var sub = store.Subscribe<IntegrationTestState>(s => observed.Add(s.Counter));

		dispatcher.Dispatch(new IntegrationTestActions.Increment());

		Assert.Contains(1, observed);
	}

	/// <summary>
	/// A subscriber is notified on the context it subscribed from, whichever context dispatched. In Blazor
	/// Server each circuit has its own renderer context, and notifications used to be posted to the
	/// dispatching circuit's, so another circuit's thread ran this component's callback.
	/// </summary>
	[Fact]
	public void Notify_WhenDispatchedFromAnotherContext_PostsToTheSubscribersOwnContext() {
		ClearSyncContext();
		IntegrationTestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature<IntegrationTestState>(new IntegrationTestFeature());
		var own = new RecordingSyncContext();
		var other = new RecordingSyncContext();
		var observed = new List<int>();

		SynchronizationContext.SetSynchronizationContext(own);
		IDisposable sub;
		try {
			sub = store.Subscribe<IntegrationTestState>(s => observed.Add(s.Counter));
		} finally {
			SynchronizationContext.SetSynchronizationContext(null);
		}

		using (sub) {
			var dispatching = new Thread(() => {
				SynchronizationContext.SetSynchronizationContext(other);
				dispatcher.Dispatch(new IntegrationTestActions.Increment());
			});
			dispatching.Start();
			dispatching.Join();
		}

		Assert.Single(own.Posts);
		Assert.Empty(other.Posts);
		Assert.Equal(new[] { 0, 1 }, observed);
	}

	/// <summary>
	/// A subscriber with no context, such as a hosted service, is called inline even when the dispatching
	/// thread has one: posting it to a circuit's renderer would make that circuit run someone else's code.
	/// </summary>
	[Fact]
	public void Notify_WhenSubscribedWithoutContext_InvokesInlineFromAContext() {
		ClearSyncContext();
		IntegrationTestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature<IntegrationTestState>(new IntegrationTestFeature());
		var observed = new List<int>();
		using var sub = store.Subscribe<IntegrationTestState>(s => observed.Add(s.Counter));
		var dispatching = new RecordingSyncContext();

		SynchronizationContext.SetSynchronizationContext(dispatching);
		try {
			dispatcher.Dispatch(new IntegrationTestActions.Increment());
		} finally {
			SynchronizationContext.SetSynchronizationContext(null);
		}

		Assert.Empty(dispatching.Posts);
		Assert.Equal(new[] { 0, 1 }, observed);
	}
}
