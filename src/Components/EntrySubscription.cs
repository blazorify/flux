using System;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;

namespace Blazorify.Flux.Components;

/// <summary>
/// One component's use of an entry, which moves to another entry when the component's key does.
/// </summary>
internal sealed class EntrySubscription<TEntry> : IEntrySubscription where TEntry : class {
	private readonly IStore store;
	private readonly IDispatcher dispatcher;
	private readonly Func<Key<TEntry>, Key<TEntry>?> select;
	private readonly Action<Entry<TEntry>> deliver;

	private Key<TEntry>? key;
	private IDisposable? subscription;
	private Boolean disposed;

	public EntrySubscription(
		IStore store,
		IDispatcher dispatcher,
		Func<Key<TEntry>, Key<TEntry>?> select,
		Action<Entry<TEntry>> deliver
	) {
		this.store = store;
		this.dispatcher = dispatcher;
		this.select = select;
		this.deliver = deliver;
	}

	/// <inheritdoc />
	public void Refresh() {
		if (this.disposed) {
			return;
		}

		var next = this.select(Key.For<TEntry>());

		if (Equals(this.key, next)) {
			return;
		}

		this.Release();

		if (next is null) {
			// The entry on screen is no longer the component's to show.
			this.deliver(Entry<TEntry>.Pending);
			return;
		}

		this.key = next;

		// Entered before subscribing, so that an entry which failed earlier arrives as loading again.
		this.dispatcher.Dispatch(new KeyedActions<TEntry>.Enter(next));
		this.subscription = this.store.Subscribe(this.store.Select<KeyedState<TEntry>, Entry<TEntry>>(entries => {
			return entries.Read(next);
		}), this.deliver);
	}

	public void Dispose() {
		this.disposed = true;
		this.Release();
	}

	private void Release() {
		if (this.key is null) {
			return;
		}

		this.subscription?.Dispose();
		this.subscription = null;
		this.dispatcher.Dispatch(new KeyedActions<TEntry>.Leave(this.key));
		this.key = null;
	}
}
