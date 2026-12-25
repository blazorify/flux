using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Blazorify.Flux.Tests.Consumer.Fixtures;

/// <summary>
/// A store an application writes for itself: one <see cref="Store"/> per workspace, behind one <see cref="IStore"/>
/// that hands every call to the workspace the calling code is in.
/// </summary>
public sealed class RoutingStore : IStore {
	private readonly AsyncLocal<String?> workspace = new();
	private readonly Dictionary<String, IStore> stores;

	public RoutingStore(IServiceProvider services) {
		this.stores = new Dictionary<String, IStore> {
			["north"] = ActivatorUtilities.CreateInstance<Store>(services),
			["south"] = ActivatorUtilities.CreateInstance<Store>(services),
		};
	}

	private IStore Current {
		get {
			return this.stores[this.workspace.Value ?? throw new InvalidOperationException("No workspace is current.")];
		}
	}

	public void Enter(String workspace) {
		this.workspace.Value = workspace;
	}

	public void Reduce(IAction action) {
		this.Current.Reduce(action);
	}

	public void StartEffects(IAction action) {
		this.Current.StartEffects(action);
	}

	public void Initialize() {
		this.Current.Initialize();
	}

	public void AddFeature<TState>(IFeature<TState> feature) where TState : class, new() {
		this.Current.AddFeature(feature);
	}

	public IFeature<TState>? GetFeature<TState>() where TState : class, new() {
		return this.Current.GetFeature<TState>();
	}

	public IDisposable Subscribe<TState>(Action<TState> callback) where TState : class, new() {
		return this.Current.Subscribe(callback);
	}

	public IDisposable Subscribe<TState, TResult>(ISelector<TState, TResult> selector, Action<TResult> callback) where TState : class, new() {
		return this.Current.Subscribe(selector, callback);
	}

	public IDisposable Subscribe<TState, TResult>(ISelector<TState, TResult> selector, Func<TResult, Task> callback) where TState : class, new() {
		return this.Current.Subscribe(selector, callback);
	}

	public IDisposable Subscribe<TResult>(IComposedSelector<TResult> selector, Action<TResult> callback) {
		return this.Current.Subscribe(selector, callback);
	}

	public IDisposable Subscribe<TResult>(IComposedSelector<TResult> selector, Func<TResult, Task> callback) {
		return this.Current.Subscribe(selector, callback);
	}

	public ISelector<TState, TResult> Select<TState, TResult>(Func<TState, TResult> projector) where TState : class, new() {
		return this.Current.Select(projector);
	}

	public ISelector<TState, TResult> Select<TState, TResult>(
		Func<TState, TResult> projector,
		IEqualityComparer<TState> inputComparer
	) where TState : class, new() {
		return this.Current.Select(projector, inputComparer);
	}

	public ISelector<TState, TResult> Select<TState, TResult>(
		Func<TState, TResult> projector,
		IEqualityComparer<TState> inputComparer,
		IEqualityComparer<TResult> outputComparer
	) where TState : class, new() {
		return this.Current.Select(projector, inputComparer, outputComparer);
	}

	public ISelector<TState, TResult> Select<TState, TArg, TResult>(Func<TState, TArg, TResult> projector, TArg arg) where TState : class, new() {
		return this.Current.Select(projector, arg);
	}

	[Obsolete("Only here because the interface still has it.")]
	public ISelector<TState, TResult> Select<TState, TArg, TResult>(
		Func<TState, TArg, TResult> projector,
		TArg arg,
		IEqualityComparer<TArg> argComparer
	) where TState : class, new() {
		return this.Current.Select(projector, arg, argComparer);
	}

	public IComposedSelector<TResult> Select<TState1, TState2, TInput1, TInput2, TResult>(
		ISelector<TState1, TInput1> selectorA,
		ISelector<TState2, TInput2> selectorB,
		Func<TInput1, TInput2, TResult> combiner
	) where TState1 : class, new()
	  where TState2 : class, new() {
		return this.Current.Select(selectorA, selectorB, combiner);
	}
}
