using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace Blazorify.Flux.Components {
	public partial class FluxComponent : ComponentBase, IAsyncDisposable {
		private readonly List<IDisposable> disposables = [];
		private readonly List<IEntrySubscription> entrySubscriptions = [];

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

		/// <summary>
		/// Subscribes the component to one entry of a <see cref="KeyedFeature{TEntry}"/>, which is loaded when
		/// no other component has done so yet, and re-renders it each time that entry changes.
		/// </summary>
		/// <remarks>
		/// The key is asked for again whenever the component's parameters are set, so a page that Blazor reuses
		/// for another address moves to the other entry.
		///
		/// Every visitor shares the store. Take a user's ID from the signed-in user, never from a parameter.
		/// </remarks>
		/// <typeparam name="TEntry">The type of the entry.</typeparam>
		/// <param name="key">Adds the parts to a started key; returns null while there is nothing to show.</param>
		/// <param name="callback">Receives the entry now, loading at first, and again each time it changes.</param>
		/// <example>
		/// <code>
		/// this.Subscribe&lt;Order&gt;(key =&gt; {
		/// 	return key.ByUser(this.userID).ByID(this.OrderID);
		/// }, entry =&gt; { this.order = entry; });
		/// </code>
		/// </example>
		protected void Subscribe<TEntry>(Func<Key<TEntry>, Key<TEntry>?> key, Action<Entry<TEntry>> callback) where TEntry : class {
			ArgumentNullException.ThrowIfNull(key);
			ArgumentNullException.ThrowIfNull(callback);

			// A component may get here after it awaited something and was disposed meanwhile; nothing would ever
			// release the entry again.
			if (this.disposed) {
				return;
			}

			async void Deliver(Entry<TEntry> entry) {
				if (this.disposed) {
					return;
				}

				// Caught for the same reason as the state overloads: this method is async void, so a throw would
				// be rethrown on the renderer's context and end the circuit.
				try {
					callback.Invoke(entry);
				} catch (Exception ex) {
					this.logger.LogError(ex, "[{entryType}] User callback threw", typeof(TEntry));
				}

				await this.InvokeAsync(this.StateHasChanged);
			}

			if (this.store.GetFeature<KeyedState<TEntry>>() is null) {
				var failure = new InvalidOperationException($"No KeyedFeature<{typeof(TEntry)}> is registered. Check that the store was initialized first, and that the feature's assembly is among the scanned ones.");

				this.logger.LogError(failure, "[{entryType}] Subscribing to an entry failed", typeof(TEntry));
				Deliver(new Entry<TEntry>(null, false, failure));
				return;
			}

			var subscription = new EntrySubscription<TEntry>(this.store, this.dispatcher, key, Deliver);

			this.disposables.Add(subscription);
			this.entrySubscriptions.Add(subscription);
			subscription.Refresh();
		}

		/// <inheritdoc />
		public override Task SetParametersAsync(ParameterView parameters) {
			var task = base.SetParametersAsync(parameters);

			// Before the first await, while the render is still queued: the page then never shows the previous
			// entry under its new address.
			this.RefreshEntries();

			return task.IsCompletedSuccessfully ? task : this.RefreshEntriesAfter(task);
		}

		private async Task RefreshEntriesAfter(Task task) {
			await task;

			this.RefreshEntries();
		}

		private void RefreshEntries() {
			foreach (var subscription in this.entrySubscriptions.ToArray()) {
				subscription.Refresh();
			}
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
			this.entrySubscriptions.Clear();

			this.logger.LogDebug("Disposables list has been cleared");

			GC.SuppressFinalize(this);

			return ValueTask.CompletedTask;
		}
	}
}
