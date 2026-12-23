using System.Collections.Immutable;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public sealed record WorkState {
	public ImmutableList<String> Done { get; init; } = [];
}

/// <summary>
/// An action whose reducer and effect do what the test hands them.
/// </summary>
public sealed record Work(String Name) : IAction {
	public Action Reduce { get; init; } = () => { };

	public Func<IDispatcher, Task> Effect { get; init; } = _ => { return Task.CompletedTask; };
}

public sealed class WorkFeature : Feature<WorkState> {
	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder.On<Work>((state, action) => {
			action.Reduce();

			return state with { Done = state.Done.Add(action.Name) };
		});
	}

	protected override void ConfigureEffects(EffectBuilder builder) {
		builder.On<Work>((dispatcher, action) => { return action.Effect(dispatcher); });
	}
}
