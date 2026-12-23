using System.Collections.Concurrent;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public sealed record Order(Int32 OrderID, String Status);

public sealed record OrderPaid(Guid UserID, Int32 OrderID) : IAction;

/// <summary>
/// Orders that load when the test says so.
/// </summary>
public sealed class OrdersFeature : KeyedFeature<Order> {
	private readonly ConcurrentQueue<(Guid UserID, Int32 OrderID)> loads = new();
	private readonly ConcurrentDictionary<Int32, TaskCompletionSource<Order?>> results = new();

	public IReadOnlyList<(Guid UserID, Int32 OrderID)> Loads => [.. this.loads];

	public void Return(Int32 orderID, String status) => this.Result(orderID).SetResult(new Order(orderID, status));

	public void Fail(Int32 orderID) => this.Result(orderID).SetException(new InvalidOperationException("The database is down"));

	private TaskCompletionSource<Order?> Result(Int32 orderID) =>
		this.results.GetOrAdd(orderID, _ => new TaskCompletionSource<Order?>(TaskCreationOptions.RunContinuationsAsynchronously));

	protected override Task<Order?> Load(Key<Order> key, CancellationToken cancellationToken) {
		this.loads.Enqueue((key.User<Guid>(), key.ID<Int32>()));

		return this.Result(key.ID<Int32>()).Task;
	}

	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder.On<OrderPaid>((orders, action, key) => {
			return orders.Update(key.ByUser(action.UserID).ByID(action.OrderID), order => {
				return order with { Status = "paid" };
			});
		});
	}
}
