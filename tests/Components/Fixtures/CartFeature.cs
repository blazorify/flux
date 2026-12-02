using Blazorify.Flux.Core;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public class CartFeature : Feature<CartState> {
	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder.On<CartActions.AddLine>((state, action) => state with {
			Lines = state.Lines.UpsertOne(action.ProductID, id => new CartLine(id, 0), line => line with { Quantity = line.Quantity + 1 }),
		});

		builder.On<CartActions.RemoveLine>((state, action) => state with {
			Lines = state.Lines.RemoveOne(action.ProductID),
		});
	}

	protected override void ConfigureEffects(EffectBuilder builder) {
	}
}
