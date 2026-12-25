using Blazorify.Flux.Core;

namespace Blazorify.Flux.Tests.Consumer.Fixtures;

public sealed class WorkspaceFeature : Feature<WorkspaceState> {
	private Int32 effectRuns;

	public Int32 EffectRuns {
		get {
			return this.effectRuns;
		}
	}

	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder.On<WorkspaceActions.Rename>((state, action) => {
			return state with { Name = action.Name };
		});

		builder.On<WorkspaceActions.Loaded>((state, action) => {
			return state with { Orders = action.Orders };
		});
	}

	protected override void ConfigureEffects(EffectBuilder builder) {
		builder.On<WorkspaceActions.Load>(async (dispatcher, _) => {
			Interlocked.Increment(ref this.effectRuns);

			await Task.Yield();

			dispatcher.Dispatch(new WorkspaceActions.Loaded(7));
		});
	}
}
