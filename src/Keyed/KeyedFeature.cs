using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Microsoft.Extensions.Logging;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// A collection of entries that are loaded by key when a component first uses them, shared by every component
/// that uses the same key, and dropped as <see cref="Keep"/> says.
/// </summary>
/// <remarks>
/// Derive one class per type of entry; the store finds it like any other feature. For a second collection of
/// the same data, such as a list, give the entry a type of its own.
///
/// Each key is loaded once, however many components ask for it. When an entry changes while it loads, the
/// change shows at once, the result of that load is dropped, and the entry is loaded once more when it ends.
/// A change made at any other time loads nothing; <see cref="Reload{TEntry}"/> does.
///
/// Save first, then dispatch the action that changes the entry. The load that follows a change reads what is
/// saved, and would otherwise put the old value back.
///
/// Every visitor shares the store. An entry that belongs to a user has that user in its key, and a loader that
/// filters by it. Flux does not check who asks.
/// </remarks>
/// <typeparam name="TEntry">The type of the entries.</typeparam>
/// <example>
/// <code>
/// public sealed class OrdersFeature : KeyedFeature&lt;Order&gt; {
/// 	private readonly OrdersService orders;
///
/// 	public OrdersFeature(OrdersService orders) {
/// 		this.orders = orders;
/// 	}
///
/// 	protected override Task&lt;Order?&gt; Load(Key&lt;Order&gt; key, CancellationToken cancellationToken) {
/// 		return this.orders.Find(key.User&lt;Guid&gt;(), key.ID&lt;Int32&gt;(), cancellationToken);
/// 	}
///
/// 	protected override void ConfigureReducers(ReducerBuilder builder) {
/// 		builder.On&lt;OrderPaid&gt;((orders, action, key) =&gt; {
/// 			return orders.Update(key.ByUser(action.UserID).ByID(action.OrderID), order =&gt; {
/// 				return order with { PaidAt = action.PaidAt };
/// 			});
/// 		});
/// 	}
/// }
/// </code>
/// </example>
public abstract class KeyedFeature<TEntry> : Feature<KeyedState<TEntry>>, IKeyedFeature where TEntry : class {
	private static readonly TimeSpan idleTime = TimeSpan.FromMinutes(1);

	private readonly Lock entriesLock = new();
	private readonly ConcurrentDictionary<Int64, CancellationTokenSource> loads = [];
	private readonly ConcurrentDictionary<Int64, ITimer> expiries = [];

	private KeyedState<TEntry> entries = new();
	private Runtime? runtime;

	/// <inheritdoc />
	public override KeyedState<TEntry> State {
		get {
			lock (this.entriesLock) {
				return this.entries;
			}
		}
	}

	/// <summary>
	/// How long an entry is kept. By default, while it is used.
	/// </summary>
	protected virtual Keep Keep {
		get {
			return Keep.WhileUsed;
		}
	}

	/// <summary>
	/// Loads the entry with this key, or returns null when there is none.
	/// </summary>
	/// <remarks>
	/// The result is shared, so it may depend on the key only. The loader runs outside any circuit or request:
	/// there is no current user, <c>HttpContext</c> or visitor's culture. The feature lives as long as the
	/// store, so take a factory for anything scoped, such as a <c>DbContext</c>.
	///
	/// An exception is logged and becomes the entry's <see cref="Entry{TEntry}.Failure"/>. The entry is then
	/// loaded again when a component starts using it, or by <see cref="Reload{TEntry}"/>.
	/// </remarks>
	/// <param name="key">The key a component asked for.</param>
	/// <param name="cancellationToken">Cancelled when the entry is dropped before it has loaded.</param>
	protected abstract Task<TEntry?> Load(Key<TEntry> key, CancellationToken cancellationToken);

	/// <summary>
	/// Declares how actions change the entries. By default nothing does.
	/// </summary>
	protected virtual void ConfigureReducers(ReducerBuilder builder) {
	}

	/// <inheritdoc />
	protected sealed override void ConfigureReducers(Feature<KeyedState<TEntry>>.ReducerBuilder builder) {
		builder
			.On<KeyedActions<TEntry>.Enter>((entries, action) => {
				return entries.Enter(action.Key);
			})
			.On<KeyedActions<TEntry>.Leave>((entries, action) => {
				return entries.Leave(action.Key);
			})
			.On<KeyedActions<TEntry>.Loaded>((entries, action) => {
				return entries.Loaded(action.Key, action.LoadID, action.Value, action.Failure);
			})
			.On<KeyedActions<TEntry>.Expire>((entries, action) => {
				return entries.Expire(action.Key, action.IdleID);
			})
			.On<Reload<TEntry>>((entries, action) => {
				return entries.Reload(action.Key);
			});

		this.ConfigureReducers(new ReducerBuilder(this.AddReducer));
	}

	/// <inheritdoc />
	protected override void ConfigureEffects(EffectBuilder builder) {
	}

	void IKeyedFeature.Attach(Func<IDispatcher> dispatcher, TimeProvider time, ILogger logger) {
		this.runtime = new Runtime(dispatcher, time, logger);
	}

	private protected override Boolean Transform(Func<KeyedState<TEntry>, KeyedState<TEntry>> reducer, out KeyedState<TEntry> newState) {
		ImmutableList<KeyedWork<TEntry>> work;
		Boolean changed;

		lock (this.entriesLock) {
			var reduced = reducer(this.entries);

			work = reduced.Work;
			changed = reduced.Changed;
			newState = this.entries = reduced.Settle();
		}

		// A feature the store has not been given only reduces, as in a developer's test of the reducers.
		if (this.runtime is { } runtime) {
			foreach (var item in work) {
				this.Do(item, runtime);
			}
		}

		return changed;
	}

	private void Do(KeyedWork<TEntry> work, Runtime runtime) {
		switch (work) {
			case KeyedWork<TEntry>.StartLoad start:
				var cancellation = new CancellationTokenSource();
				this.loads[start.LoadID] = cancellation;

				OutsideContext(() => {
					_ = Task.Run(() => {
						return this.RunLoad(start, runtime, cancellation.Token);
					});
				});
				break;
			case KeyedWork<TEntry>.CancelLoad cancel:
				if (this.loads.TryRemove(cancel.LoadID, out var running)) {
					// Not Cancel, which would run the loader's own callbacks on the dispatching thread.
					_ = running.CancelAsync();
				}

				break;
			case KeyedWork<TEntry>.StartExpiry start when this.Keep == Keep.WhileUsed:
				OutsideContext(() => {
					this.expiries[start.IdleID] = runtime.Time.CreateTimer(_ => {
						this.StopExpiry(start.IdleID);
						runtime.Dispatcher().Dispatch(new KeyedActions<TEntry>.Expire(start.Key, start.IdleID));
					}, null, idleTime, Timeout.InfiniteTimeSpan);
				});
				break;
			case KeyedWork<TEntry>.CancelExpiry cancel:
				this.StopExpiry(cancel.IdleID);
				break;
			case KeyedWork<TEntry>.WarnAboutUser:
				runtime.Logger.LogWarning("{EntryType} is used by keys with a user and by keys without one. These are separate entries: a change to one does not reach the other.", typeof(TEntry));
				break;
			case KeyedWork<TEntry>.WarnAboutType warning:
				runtime.Logger.LogWarning("The part '{Part}' of a key for {EntryType} was a {Before} and is now a {Now}. Keys that differ in type are separate entries: a change to one does not reach the other.", warning.Part, typeof(TEntry), warning.Before, warning.Now);
				break;
		}
	}

	private async Task RunLoad(KeyedWork<TEntry>.StartLoad start, Runtime runtime, CancellationToken cancellationToken) {
		var value = default(TEntry);
		var failure = default(Exception);

		try {
			value = await this.Load(start.Key, cancellationToken).ConfigureAwait(false);
		} catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
			return;
		} catch (Exception ex) {
			failure = ex;
			runtime.Logger.LogError(ex, "Loading the entry {Key} failed.", start.Key);
		}

		this.loads.TryRemove(start.LoadID, out _);
		runtime.Dispatcher().Dispatch(new KeyedActions<TEntry>.Loaded(start.Key, start.LoadID, value, failure));
	}

	private void StopExpiry(Int64 idleID) {
		if (this.expiries.TryRemove(idleID, out var timer)) {
			timer.Dispose();
		}
	}

	/// <summary>
	/// Starts something without the ambient context of whoever is dispatching. A shared load would otherwise see
	/// the <c>HttpContext</c> and culture of the visitor who happened to ask first, and a timer keep them alive.
	/// </summary>
	private static void OutsideContext(Action start) {
		if (ExecutionContext.IsFlowSuppressed()) {
			start();
			return;
		}

		using (ExecutionContext.SuppressFlow()) {
			start();
		}
	}

	private sealed record Runtime(Func<IDispatcher> Dispatcher, TimeProvider Time, ILogger Logger);

	/// <summary>
	/// Declares the reducers of a keyed feature.
	/// </summary>
	protected new sealed class ReducerBuilder {
		private readonly Action<Type, IReducer<KeyedState<TEntry>>> register;

		internal ReducerBuilder(Action<Type, IReducer<KeyedState<TEntry>>> register) {
			this.register = register;
		}

		/// <summary>
		/// Changes the entries when this action is dispatched.
		/// </summary>
		/// <param name="reduce">
		/// Given the entries, the action and a started key, returns the changed entries. Add the parts to the key
		/// that name the entry: <c>orders.Update(key.ByID(action.OrderID), ...)</c>.
		/// </param>
		public ReducerBuilder On<TAction>(Func<KeyedState<TEntry>, TAction, Key<TEntry>, KeyedState<TEntry>> reduce) where TAction : IAction {
			ArgumentNullException.ThrowIfNull(reduce);

			this.register.Invoke(typeof(TAction), new Reducer<KeyedState<TEntry>>((entries, action) => {
				return reduce(entries, (TAction)action, Key.For<TEntry>());
			}));

			return this;
		}
	}
}
