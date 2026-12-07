using System;
using System.Collections.Generic;
using Blazorify.Flux.Interfaces;
using Microsoft.Extensions.Logging;

namespace Blazorify.Flux.Core {
	public class Dispatcher : IDispatcher {
		private readonly IStore store;
		private readonly ILogger<Dispatcher> logger;

		private readonly Queue<IAction> queuedActions = [];

		private Boolean draining;

		public Dispatcher(
			IStore store,
			ILogger<Dispatcher> logger
		) {
			this.store = store;
			this.logger = logger;
		}

		/// <summary>
		/// Applies queued actions one at a time, in the order they were queued, until the queue is empty.
		/// </summary>
		/// <remarks>
		/// Only one thread drains at a time; the others queue their action and return. When every
		/// dispatching thread drained, two of them could apply one thread's consecutive actions in either
		/// order, and two subscribers dispatching on two threads could wait on each other forever.
		/// </remarks>
		private void DispatchQueuedActions() {
			do {
				IAction? action;

				lock (this.queuedActions) {
					if (!this.queuedActions.TryDequeue(out action)) {
						this.draining = false;
						return;
					}
				}

				try {
					this.store.ProcessAction(action);
				} catch (Exception ex) {
					this.logger.LogError(ex, "Failed to process action {actionType}", action.GetType());
				}
			} while (true);
		}

		public void Dispatch<TAction>() where TAction : IAction, new() {
			this.Dispatch(new TAction());
		}

		public void Dispatch<TAction>(TAction action) where TAction : IAction {
			this.Dispatch((IAction)action);
		}

		public void Dispatch<TAction>(Func<TAction> action) where TAction : IAction {
			this.Dispatch(action.Invoke());
		}

		public void Dispatch<TAction>(Func<TAction, TAction> action) where TAction : IAction, new() {
			this.Dispatch(action.Invoke(new TAction()));
		}

		/// <summary>
		/// Queues an action, and applies it with every action queued before it, in order.
		/// </summary>
		/// <remarks>
		/// When another thread is already applying queued actions, this call returns at once and that
		/// thread applies the action. An action dispatched by a subscriber or an effect is applied after
		/// the action being processed, not in the middle of it.
		/// </remarks>
		public void Dispatch(IAction action) {
			ArgumentNullException.ThrowIfNull(action);

			lock (this.queuedActions) {
				this.queuedActions.Enqueue(action);

				if (this.draining) {
					return;
				}

				this.draining = true;
			}

			this.DispatchQueuedActions();
		}
	}
}
