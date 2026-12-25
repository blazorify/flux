using Blazorify.Flux.Interfaces;

namespace Blazorify.Flux.Tests.Consumer.Fixtures;

public static class WorkspaceActions {
	public sealed record Rename(String Name) : IAction;

	public sealed record Load : IAction;

	public sealed record Loaded(Int32 Orders) : IAction;
}
