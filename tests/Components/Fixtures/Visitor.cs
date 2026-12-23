using Blazorify.Flux.Components;
using Blazorify.Flux.Interfaces;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Blazorify.Flux.Tests.Components.Fixtures;

/// <summary>
/// One person with a page open: a renderer of their own, over the store everybody shares.
/// </summary>
public sealed class Visitor : BunitContext {
	private static readonly AsyncLocal<String?> current = new();

	private readonly String name;

	public Visitor(String name, IStore store, IDispatcher dispatcher) {
		this.name = name;
		this.Services.AddSingleton(store);
		this.Services.AddSingleton(dispatcher);
		this.Services.AddSingleton(NullLogger<FluxComponent>.Instance);
	}

	/// <summary>
	/// Who the running code acts for, as an app keeps its signed-in user.
	/// </summary>
	public static String Current {
		get {
			return current.Value ?? "nobody";
		}
	}

	/// <summary>
	/// Runs something on this visitor's renderer, as an event on their page does.
	/// </summary>
	public async Task OnPage(Action action) {
		current.Value = this.name;
		await this.Renderer.Dispatcher.InvokeAsync(action);
	}

	/// <summary>
	/// Runs something for this visitor on a thread without a SynchronizationContext, as a web request does.
	/// </summary>
	public async Task InRequest(Action action) {
		current.Value = this.name;
		await Task.Run(action);
	}
}
