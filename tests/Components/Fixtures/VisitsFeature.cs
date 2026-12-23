using System.Collections.Concurrent;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public sealed record VisitsState {
	public Int32 Count { get; init; }
}

public sealed record Visit : IAction;

/// <summary>
/// Keeps the thread that applies it busy until the test lets go.
/// </summary>
public sealed record HoldDispatcher(ManualResetEventSlim Held, ManualResetEventSlim Release) : IAction;

/// <summary>
/// Notes for whom its reducer and its effect run.
/// </summary>
public sealed class VisitsFeature : Feature<VisitsState> {
	public ConcurrentQueue<String> ReducedFor { get; } = new();

	public ConcurrentQueue<String> EffectRanFor { get; } = new();

	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder
			.On<Visit>((state, _) => {
				this.ReducedFor.Enqueue(Visitor.Current);

				return state with { Count = state.Count + 1 };
			})
			.On<HoldDispatcher>((state, action) => {
				action.Held.Set();
				action.Release.Wait(TimeSpan.FromSeconds(10));

				return state;
			});
	}

	protected override void ConfigureEffects(EffectBuilder builder) {
		builder.On<Visit>(async (_, _) => {
			this.EffectRanFor.Enqueue(Visitor.Current);
			await Task.Delay(1);
			this.EffectRanFor.Enqueue(Visitor.Current);
		});
	}
}
