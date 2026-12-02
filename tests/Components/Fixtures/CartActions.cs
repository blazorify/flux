using Blazorify.Flux.Interfaces;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public static class CartActions {
	public record AddLine(int ProductID) : IAction;
	public record RemoveLine(int ProductID) : IAction;
}
