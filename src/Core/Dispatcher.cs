using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Blazorify.Flux.Interfaces;
using Microsoft.Extensions.Logging;

namespace Blazorify.Flux.Core {
	public class Dispatcher : IDispatcher {
		private readonly IStore store;
		private readonly ILogger<Dispatcher> logger;

		private readonly Queue<QueuedAction> queuedActions = [];

		// How many actions of each page have effects that did not start yet. While there are any, the effects of
		// its next action wait behind them. Weak, so that a closed page is not kept.
		private readonly ConditionalWeakTable<SynchronizationContext, StrongBox<Int32>> waitingEffects = [];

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
		///
		/// Each action runs in the ExecutionContext it was dispatched from. The draining thread may belong to
		/// another visitor, whose identity an effect would otherwise act with.
		/// </remarks>
		private void DispatchQueuedActions() {
			do {
				QueuedAction? queued;

				lock (this.queuedActions) {
					if (!this.queuedActions.TryDequeue(out queued)) {
						this.draining = false;
						return;
					}
				}

				ExecutionContext.Run(queued.Context, _ => {
					try {
						this.store.Reduce(queued.Action);
						this.StartEffects(queued);
					} catch (Exception ex) {
						this.logger.LogError(ex, "Failed to process action {actionType}", queued.Action.GetType());
					}
				}, null);
			} while (true);
		}

		/// <summary>
		/// Starts the effects of an applied action on the page that dispatched it: at once when this is that
		/// page's thread, and posted to it otherwise.
		/// </summary>
		/// <remarks>
		/// The draining thread may be another visitor's page, which a slow effect would freeze. An action
		/// dispatched without a SynchronizationContext has no page to go to; its effects start on this thread.
		/// </remarks>
		private void StartEffects(QueuedAction queued) {
			if (queued.Page is null) {
				this.store.StartEffects(queued.Action);
				return;
			}

			var waiting = this.waitingEffects.GetOrCreateValue(queued.Page);

			if (queued.Page == SynchronizationContext.Current && Volatile.Read(ref waiting.Value) == 0) {
				this.store.StartEffects(queued.Action);
				return;
			}

			Interlocked.Increment(ref waiting.Value);

			try {
				queued.Page.Post(_ => {
					ExecutionContext.Run(queued.Context, _ => { this.store.StartEffects(queued.Action); }, null);
					Interlocked.Decrement(ref waiting.Value);
				}, null);
			} catch {
				Interlocked.Decrement(ref waiting.Value);
				throw;
			}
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
		/// the action being processed, not in the middle of it. Whichever thread applies it, its reducers and
		/// effects see the AsyncLocal values and culture of the code that dispatched it, and its effects start
		/// on the SynchronizationContext it was dispatched from.
		/// </remarks>
		public void Dispatch(IAction action) {
			ArgumentNullException.ThrowIfNull(action);

			var queued = new QueuedAction(action, CallerContext.Capture(), SynchronizationContext.Current);

			lock (this.queuedActions) {
				this.queuedActions.Enqueue(queued);

				if (this.draining) {
					return;
				}

				this.draining = true;
			}

			this.DispatchQueuedActions();
		}

		/// <summary>
		/// An action, and where it was dispatched: in which ExecutionContext, and on which page's
		/// SynchronizationContext, if any.
		/// </summary>
		private sealed record QueuedAction(IAction Action, ExecutionContext Context, SynchronizationContext? Page);
	}
}
