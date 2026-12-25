using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Blazorify.Flux.Interfaces {
	/// <summary>
	/// Defines the contract for the central store managing application state.
	/// </summary>
	public interface IStore {
		public void Initialize();

		public void AddFeature<TState>(IFeature<TState> feature) where TState : class, new();

		public IFeature<TState>? GetFeature<TState>() where TState : class, new();

		public IDisposable Subscribe<TState>(Action<TState> callback) where TState : class, new();

		public ISelector<TState, TResult> Select<TState, TResult>(
			Func<TState, TResult> projector
		) where TState : class, new();

		public ISelector<TState, TResult> Select<TState, TResult>(
			Func<TState, TResult> projector,
			IEqualityComparer<TState> inputComparer
		) where TState : class, new();

		public ISelector<TState, TResult> Select<TState, TResult>(
			Func<TState, TResult> projector,
			IEqualityComparer<TState> inputComparer,
			IEqualityComparer<TResult> outputComparer
		) where TState : class, new();

		public ISelector<TState, TResult> Select<TState, TArg, TResult>(
			Func<TState, TArg, TResult> projector,
			TArg arg
		) where TState : class, new();

		/// <summary>
		/// Creates a selector that projects a state with an argument.
		/// </summary>
		/// <remarks>
		/// The comparer is not used: it chose which cached selector to reuse, and selectors are no longer
		/// cached by the store.
		/// </remarks>
		[Obsolete("The argument comparer is no longer used. Call Select(projector, arg); this overload is removed in 2.0.")]
		public ISelector<TState, TResult> Select<TState, TArg, TResult>(
			Func<TState, TArg, TResult> projector,
			TArg arg,
			IEqualityComparer<TArg> argComparer
		) where TState : class, new();

		public IComposedSelector<TResult> Select<TState1, TState2, TInput1, TInput2, TResult>(
			ISelector<TState1, TInput1> selectorA,
			ISelector<TState2, TInput2> selectorB,
			Func<TInput1, TInput2, TResult> combiner
		) where TState1 : class, new()
		  where TState2 : class, new();

		public IDisposable Subscribe<TState, TResult>(
			ISelector<TState, TResult> selector,
			Action<TResult> callback
		) where TState : class, new();

		public IDisposable Subscribe<TState, TResult>(
			ISelector<TState, TResult> selector,
			Func<TResult, Task> callback
		) where TState : class, new();

		public IDisposable Subscribe<TResult>(
			IComposedSelector<TResult> selector,
			Action<TResult> callback
		);

		public IDisposable Subscribe<TResult>(
			IComposedSelector<TResult> selector,
			Func<TResult, Task> callback
		);

		/// <summary>
		/// Applies an action to the state of every feature that has a reducer for it, and notifies the subscribers of
		/// what changed.
		/// </summary>
		/// <remarks>
		/// For a type that implements the store; an application dispatches through <see cref="IDispatcher"/> instead.
		/// The dispatcher calls this once per action, one action at a time and in the order they were dispatched, with
		/// the AsyncLocal values of the code that dispatched it but possibly on another thread. The new state must be
		/// in place on return. An exception is logged, and the action's effects do not start.
		/// </remarks>
		public void Reduce(IAction action);

		/// <summary>
		/// Starts the effects every feature has for an action, without waiting for them to finish.
		/// </summary>
		/// <remarks>
		/// For a type that implements the store; an application dispatches through <see cref="IDispatcher"/> instead.
		/// The dispatcher calls this once per action, after <see cref="Reduce"/> returned, with the AsyncLocal values
		/// of the code that dispatched it and on its SynchronizationContext, if it had one. It may run while another
		/// thread is in this method or already reducing a later action. Log an effect's failure here instead of
		/// throwing it: a call posted to a SynchronizationContext has no caller to catch it.
		/// </remarks>
		public void StartEffects(IAction action);
	}
}
