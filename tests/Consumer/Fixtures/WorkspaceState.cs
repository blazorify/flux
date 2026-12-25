namespace Blazorify.Flux.Tests.Consumer.Fixtures;

public sealed record WorkspaceState {
	public String Name { get; init; } = String.Empty;

	public Int32 Orders { get; init; }
}
