using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Tests.Consumer.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Blazorify.Flux.Tests.Consumer;

/// <summary>
/// An application replaces the store with one of its own.
/// </summary>
/// <remarks>
/// This assembly is not a friend of the package, so it compiles only against what any application can reach. Real
/// example: one server process shows several workspaces, and the open list of one must not appear in another.
/// </remarks>
public sealed class CustomStoreTests : IDisposable {
	private readonly ServiceProvider services;
	private readonly RoutingStore store;
	private readonly IDispatcher dispatcher;

	public CustomStoreTests() {
		var services = new ServiceCollection();

		services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
		services.AddBlazorifyFlux(options => {
			options.Assemblies = [typeof(WorkspaceFeature).Assembly];
		});
		services.AddSingleton<RoutingStore>();
		services.AddSingleton<IStore>(provider => {
			return provider.GetRequiredService<RoutingStore>();
		});

		this.services = services.BuildServiceProvider();
		this.store = this.services.GetRequiredService<RoutingStore>();
		this.dispatcher = this.services.GetRequiredService<IDispatcher>();
	}

	/// <summary>
	/// Renames one workspace while the other has a subscriber: only the current one's state changes, and the other's
	/// subscriber hears nothing after its first value.
	/// </summary>
	[Fact]
	public void Dispatch_WithRoutingStore_ReducesOnlyCurrentWorkspace() {
		SynchronizationContext.SetSynchronizationContext(null);
		var north = this.Open("north");
		var northNames = new List<String>();
		using var northSubscription = this.store.Subscribe<WorkspaceState>(state => {
			northNames.Add(state.Name);
		});
		var south = this.Open("south");
		var southNames = new List<String>();
		using var southSubscription = this.store.Subscribe<WorkspaceState>(state => {
			southNames.Add(state.Name);
		});

		this.dispatcher.Dispatch(new WorkspaceActions.Rename("South office"));

		Assert.Equal("South office", south.State.Name);
		Assert.Equal(["", "South office"], southNames);
		Assert.Equal(String.Empty, north.State.Name);
		Assert.Equal([""], northNames);

		this.store.Enter("north");
		this.dispatcher.Dispatch(new WorkspaceActions.Rename("North office"));

		Assert.Equal(["", "North office"], northNames);
		Assert.Equal(["", "South office"], southNames);
	}

	/// <summary>
	/// Loads one workspace: only its effect runs, and what the effect dispatches after an await still lands in the
	/// workspace that asked, although the caller has moved on to the other one by then.
	/// </summary>
	[Fact]
	public async Task Dispatch_WithRoutingStore_StartsEffectsOnlyInCurrentWorkspace() {
		SynchronizationContext.SetSynchronizationContext(null);
		var south = this.Open("south");
		var north = this.Open("north");
		var loaded = new TaskCompletionSource();
		using var subscription = this.store.Subscribe<WorkspaceState>(state => {
			if (state.Orders == 7) {
				loaded.TrySetResult();
			}
		});

		this.dispatcher.Dispatch(new WorkspaceActions.Load());
		this.store.Enter("south");
		await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));

		Assert.Equal(1, north.EffectRuns);
		Assert.Equal(7, north.State.Orders);
		Assert.Equal(0, south.EffectRuns);
		Assert.Equal(0, south.State.Orders);
	}

	public void Dispose() {
		this.services.Dispose();
	}

	private WorkspaceFeature Open(String workspace) {
		this.store.Enter(workspace);
		this.store.Initialize();

		return (WorkspaceFeature)this.store.GetFeature<WorkspaceState>()!;
	}
}
