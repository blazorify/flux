using System.Collections.Concurrent;
using Blazorify.Flux.Components;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;
using Blazorify.Flux.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Blazorify.Flux.Tests.Unit.Fixtures;

public sealed record Order(Int32 OrderID, String Status);

public sealed record SetOrder(Int32 OrderID, String Status) : IAction;

public sealed record ChangeOrder(Int32 OrderID, String Status) : IAction;

public sealed record RemoveOrder(Int32 OrderID) : IAction;

public sealed record BreakOrder(Int32 OrderID) : IAction;

/// <summary>
/// Says when every action dispatched before it has been applied.
/// </summary>
public sealed record Checkpoint(ManualResetEventSlim Reached) : IAction;

public sealed record MarkOrderOfUser(Guid UserID, Int32 OrderID) : IAction;

/// <summary>
/// One call of the loader, which the test ends when it wants to.
/// </summary>
public sealed record OrderLoad(Key<Order> Key, CancellationToken CancellationToken) {
	private readonly TaskCompletionSource<Order?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

	public Task<Order?> Task => this.completion.Task;

	public void Return(String status) => this.completion.SetResult(new Order(this.Key.ID<Int32>(), status));

	public void ReturnNothing() => this.completion.SetResult(null);

	public void Fail(Exception exception) => this.completion.SetException(exception);
}

public class OrdersFeature : KeyedFeature<Order> {
	private readonly ConcurrentQueue<OrderLoad> loads = new();

	/// <summary>
	/// Every call of the loader so far, in order.
	/// </summary>
	public IReadOnlyList<OrderLoad> Loads => [.. this.loads];

	/// <summary>
	/// Replaces the loader the test ends by hand.
	/// </summary>
	public Func<Key<Order>, Task<Order?>>? Loader { get; init; }

	protected override Task<Order?> Load(Key<Order> key, CancellationToken cancellationToken) {
		var load = new OrderLoad(key, cancellationToken);
		this.loads.Enqueue(load);

		return this.Loader is null ? load.Task : this.Loader(key);
	}

	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder
			.On<SetOrder>((orders, action, key) => orders.Set(key.ByID(action.OrderID), new Order(action.OrderID, action.Status)))
			.On<ChangeOrder>((orders, action, key) => orders.Update(key.ByID(action.OrderID), order => order with { Status = action.Status }))
			.On<RemoveOrder>((orders, action, key) => orders.Remove(key.ByID(action.OrderID)))
			.On<BreakOrder>((orders, action, key) => orders.Update(key.ByID(action.OrderID), _ => throw new InvalidOperationException("Broken reducer")))
			.On<MarkOrderOfUser>((orders, action, key) => orders.Update(key.ByUser(action.UserID).ByID(action.OrderID), order => order))
			.On<Checkpoint>((orders, action, _) => {
				action.Reached.Set();

				return orders;
			});
	}
}

public sealed class KeptOrdersFeature : OrdersFeature {
	protected override Keep Keep => Keep.Always;
}

/// <summary>
/// A store with one orders collection and a clock that only moves when told to.
/// </summary>
public sealed class KeyedOrders {
	public KeyedOrders(OrdersFeature? feature = null) {
		// xUnit's own context defers notifications past the assertions; without one they arrive in place.
		SynchronizationContext.SetSynchronizationContext(null);

		var services = new ServiceCollection();

		services.AddSingleton<TimeProvider>(this.Clock);
		services.AddSingleton<IStore>(sp => new Store(
			Microsoft.Extensions.Options.Options.Create(new BlazorifyFluxOptions()),
			sp,
			this.Logger
		));
		services.AddSingleton<IDispatcher>(sp => new Dispatcher(
			sp.GetRequiredService<IStore>(),
			NullLogger<Dispatcher>.Instance
		));

		var provider = services.BuildServiceProvider();

		this.Feature = feature ?? new OrdersFeature();
		this.Store = provider.GetRequiredService<IStore>();
		this.Dispatcher = provider.GetRequiredService<IDispatcher>();
		this.Store.AddFeature(this.Feature);
	}

	public FakeTimeProvider Clock { get; } = new();

	public RecordingLogger<Store> Logger { get; } = new();

	public OrdersFeature Feature { get; }

	public IStore Store { get; }

	public IDispatcher Dispatcher { get; }

	/// <summary>
	/// Dispatches an action and waits until it has been applied: while another thread is applying actions,
	/// the dispatcher only queues it.
	/// </summary>
	public void Dispatch(IAction action) {
		this.Dispatcher.Dispatch(action);
		Wait.ForDispatcher(this.Dispatcher);
	}

	/// <summary>
	/// Moves the clock, and waits until what that set off has been applied.
	/// </summary>
	public void Advance(TimeSpan time) {
		this.Clock.Advance(time);
		Wait.ForDispatcher(this.Dispatcher);
	}

	/// <summary>
	/// Uses an entry as a component does.
	/// </summary>
	public OrderView Use(Int32 orderID) => this.Use(key => key.ByID(orderID));

	public OrderView Use(Func<Key<Order>, Key<Order>?> key) => new(this.Store, this.Dispatcher, key);

	/// <summary>
	/// Waits for the loader to have been called this many times, and returns the last call.
	/// </summary>
	public OrderLoad WaitForLoad(Int32 count) {
		Wait.Until(() => this.Feature.Loads.Count >= count, $"load {count} to start");

		return this.Feature.Loads[count - 1];
	}
}

/// <summary>
/// Stands for one component on screen: what it was given for its entry, in order.
/// </summary>
public sealed class OrderView : IDisposable {
	private readonly ConcurrentQueue<Entry<Order>> shown = new();
	private readonly EntrySubscription<Order> subscription;
	private readonly IDispatcher dispatcher;

	internal OrderView(IStore store, IDispatcher dispatcher, Func<Key<Order>, Key<Order>?> key) {
		this.dispatcher = dispatcher;
		this.subscription = new EntrySubscription<Order>(store, dispatcher, key, this.shown.Enqueue);
		this.Refresh();
	}

	public IReadOnlyList<Entry<Order>> Shown => [.. this.shown];

	public Entry<Order> Last => this.shown.Last();

	public String? Status => this.Last.Value?.Status;

	/// <summary>
	/// The statuses the visitor saw, without repeats.
	/// </summary>
	public IEnumerable<String> Statuses => this.shown.Where(entry => entry.Value is not null).Select(entry => entry.Value!.Status).Distinct();

	public void WaitUntilLoaded() => Wait.Until(() => !this.Last.Loading, "the entry to stop loading");

	public void Refresh() {
		this.subscription.Refresh();
		Wait.ForDispatcher(this.dispatcher);
	}

	public void Dispose() {
		this.subscription.Dispose();
		Wait.ForDispatcher(this.dispatcher);
	}
}

public static class Wait {
	/// <summary>
	/// Waits until every action dispatched so far has been applied, on whichever thread that happens.
	/// </summary>
	public static void ForDispatcher(IDispatcher dispatcher) {
		var reached = new ManualResetEventSlim();
		dispatcher.Dispatch(new Checkpoint(reached));
		Until(() => reached.IsSet, "the dispatcher to catch up");
	}

	/// <summary>
	/// Waits for work on another thread. The timeout only bounds a failure.
	/// </summary>
	public static void Until(Func<Boolean> condition, String what) {
		if (!SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10))) {
			throw new TimeoutException($"Waited 10 seconds for {what}.");
		}
	}
}
