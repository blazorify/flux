using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Blazorify.Flux.Interfaces;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace Blazorify.Flux.Components {
	public partial class FluxComponent : ComponentBase, IAsyncDisposable {
		private readonly List<IDisposable> disposables = [];

		private Boolean disposed;

		[Inject]
		private IStore store { get; set; } = default!;

		[Inject]
		private IDispatcher dispatcher { get; set; } = default!;

		[Inject]
		private ILogger<FluxComponent> logger { get; set; } = default!;

		protected void Subscribe<TState>(Action<TState> callback) where TState : class, new() {
			this.logger.LogDebug("[{stateType}] Subscribing to state changes", typeof(TState));

			var disposable = this.store.Subscribe<TState>(async state => {
				if (this.disposed) {
					return;
				}

				this.logger.LogDebug("[{stateType}] State change received", typeof(TState));

				// Caught for the same reason as the async overload: this lambda is async void, so a throw
				// would be rethrown on the renderer's context and end the circuit.
				try {
					callback.Invoke(state);
				} catch (Exception ex) {
					this.logger.LogError(ex, "[{stateType}] User callback threw", typeof(TState));
				}
				this.logger.LogDebug("[{stateType}] Callback for state change called", typeof(TState));

				await this.InvokeAsync(this.StateHasChanged);
				this.logger.LogDebug("[{stateType}] Component notified that state has been changed", typeof(TState));
			});

			this.logger.LogDebug("[{stateType}] Subscribed to state changes", typeof(TState));

			this.disposables.Add(disposable);

			this.logger.LogDebug("[{stateType}] IDisposable registered for subscription", typeof(TState));
		}

		protected void Subscribe<TState>(Func<TState, Task> callback) where TState : class, new() {
			ArgumentNullException.ThrowIfNull(callback);
			this.logger.LogDebug("[{stateType}] Subscribing to state changes (async)", typeof(TState));

			var disposable = this.store.Subscribe<TState>(async state => {
				if (this.disposed) {
					return;
				}

				this.logger.LogDebug("[{stateType}] State change received (async)", typeof(TState));

				// Caught here so a thrown user Task does not become an unobserved-task exception
				// on the renderer's SynchronizationContext (the inner lambda is async void at the
				// Action<TState> boundary).
				try {
					await callback(state);
				} catch (Exception ex) {
					this.logger.LogError(ex, "[{stateType}] User callback threw", typeof(TState));
				}
				this.logger.LogDebug("[{stateType}] Async callback for state change awaited", typeof(TState));

				// A callback that awaited may resume after the component was disposed; rendering then would throw.
				if (this.disposed) {
					return;
				}

				// Intentionally OUTSIDE the catch — a renderer-marshalling failure is a real
				// component-lifecycle problem and must propagate.
				await this.InvokeAsync(this.StateHasChanged);
				this.logger.LogDebug("[{stateType}] Component notified that state has been changed", typeof(TState));
			});

			this.logger.LogDebug("[{stateType}] Subscribed to state changes (async)", typeof(TState));
			this.disposables.Add(disposable);
			this.logger.LogDebug("[{stateType}] IDisposable registered for subscription (async)", typeof(TState));
		}

		/// <summary>
		/// Subscribes the component to one value selected from a state, and re-renders it only when that
		/// value changes.
		/// </summary>
		/// <param name="projector">Selects the value from the state; a number or other value type is compared by value, anything else by reference.</param>
		/// <param name="callback">Receives the value now, and again each time it changes.</param>
		protected void Subscribe<TState, TResult>(Func<TState, TResult> projector, Action<TResult> callback) where TState : class, new() {
			ArgumentNullException.ThrowIfNull(projector);
			ArgumentNullException.ThrowIfNull(callback);

			var selector = this.store.Select(projector);
			var disposable = this.store.Subscribe(selector, async value => {
				if (this.disposed) {
					return;
				}

				// Caught for the same reason as the state overloads: this lambda is async void, so a throw
				// would be rethrown on the renderer's context and end the circuit.
				try {
					callback.Invoke(value);
				} catch (Exception ex) {
					this.logger.LogError(ex, "[{stateType}] User callback threw", typeof(TState));
				}

				await this.InvokeAsync(this.StateHasChanged);
			});

			this.disposables.Add(disposable);
		}

		protected void Dispatch<TAction>() where TAction : IAction, new() {
			this.Dispatch(new TAction());
		}

		protected void Dispatch<TAction>(TAction action) where TAction : IAction {
			this.Dispatch((IAction)action);
		}

		protected void Dispatch<TAction>(Func<TAction> action) where TAction : IAction {
			this.Dispatch(action.Invoke());
		}

		protected void Dispatch<TAction>(Func<TAction, TAction> action) where TAction : IAction, new() {
			this.Dispatch(action.Invoke(new TAction()));
		}

		protected void Dispatch(IAction action) {
			ArgumentNullException.ThrowIfNull(action);

			this.logger.LogDebug("[{actionType}] Dispatching action", action.GetType());

			this.dispatcher.Dispatch(action);

			this.logger.LogDebug("[{actionType}] Action has been dispatched", action.GetType());
		}

		/// <summary>
		/// Releases the component's store subscriptions.
		/// </summary>
		/// <remarks>
		/// Virtual so a derived component can release its own resources: the renderer disposes a component
		/// through <see cref="IAsyncDisposable"/> only, and never calls an <see cref="IDisposable.Dispose"/>
		/// the derived type adds. Overrides must call <c>base.DisposeAsync()</c>.
		/// </remarks>
		public virtual ValueTask DisposeAsync() {
			if (this.disposed) {
				return ValueTask.CompletedTask;
			}

			this.disposed = true;

			this.logger.LogDebug("Disposing {count} subscriptions", this.disposables.Count);

			foreach (var disposable in this.disposables) {
				disposable.Dispose();
			}

			this.logger.LogDebug("Disposed {count} subscriptions", this.disposables.Count);

			this.disposables.Clear();

			this.logger.LogDebug("Disposables list has been cleared");

			GC.SuppressFinalize(this);

			return ValueTask.CompletedTask;
		}
	}
}
