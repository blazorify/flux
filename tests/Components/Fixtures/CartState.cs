using Blazorify.Flux.Entities;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public record CartState {
	public EntityState<CartLine, int> Lines { get; init; } = new([], line => line.ProductID);
}
