using System;
using System.Collections.Immutable;
using Blazorify.Flux.Entities;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// The entries of a <see cref="KeyedFeature{TEntry}"/>, as its reducers change them.
/// </summary>
/// <remarks>
/// Every change returns a new state for the reducer to return.
///
/// Save first, then dispatch. A change made while its entry loads shows at once, and the entry is then loaded
/// again, so that anything else the save changed is picked up. An action dispatched before its save can
/// therefore be undone on screen by a load that still reads the old data.
/// </remarks>
/// <typeparam name="TEntry">The type of the entries.</typeparam>
public sealed class KeyedState<TEntry> where TEntry : class {
	private EntityState<Slot, Key<TEntry>> slots = new([], slot => {
		return slot.Key;
	});

	private Int64 lastID;

	// Remembered to warn once, when two callers seem to mean one entry but build two keys.
	private ImmutableDictionary<String, Type> partTypes = ImmutableDictionary.Create<String, Type>(StringComparer.OrdinalIgnoreCase);
	private ImmutableHashSet<String> warnedParts = ImmutableHashSet.Create<String>(StringComparer.OrdinalIgnoreCase);
	private Boolean usedWithUser;
	private Boolean usedWithoutUser;

	/// <summary>
	/// What the reducers asked for since the state was last settled.
	/// </summary>
	internal ImmutableList<KeyedWork<TEntry>> Work { get; private set; } = [];

	/// <summary>
	/// Whether an entry a component can see was replaced since the state was last settled.
	/// </summary>
	internal Boolean Changed { get; private set; }

	internal Int32 Count {
		get {
			return this.slots.Count;
		}
	}

	/// <summary>
	/// Sets the value of an entry, whether or not the store holds it yet.
	/// </summary>
	public KeyedState<TEntry> Set(Key<TEntry> key, TEntry value) {
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(value);

		var next = this.Note(key);

		if (next.slots.TryGet(key, out var slot)) {
			next.Overtake(slot, value, null);
		} else {
			next.Release(new Slot(key, new Entry<TEntry>(value, false, null)));
		}

		return next;
	}

	/// <summary>
	/// Changes the value of an entry. An entry without a value is not changed; if it is loading, it is loaded
	/// again afterwards.
	/// </summary>
	/// <param name="key">The key of the entry.</param>
	/// <param name="update">Returns the changed value.</param>
	public KeyedState<TEntry> Update(Key<TEntry> key, Func<TEntry, TEntry> update) {
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(update);

		var next = this.Note(key);

		if (next.slots.TryGet(key, out var slot)) {
			next.Overtake(slot, slot.Entry.Value is null ? null : update(slot.Entry.Value), slot.Entry.Failure);
		}

		return next;
	}

	/// <summary>
	/// Removes an entry. A component using it is left without a value, until the entry is set or loaded again.
	/// </summary>
	public KeyedState<TEntry> Remove(Key<TEntry> key) {
		ArgumentNullException.ThrowIfNull(key);

		var next = this.Note(key);

		if (!next.slots.TryGet(key, out var slot)) {
			return next;
		}

		if (slot.Users > 0) {
			next.Overtake(slot, null, null);
		} else {
			next.Drop(slot);
		}

		return next;
	}

	/// <summary>
	/// Returns what a component is shown for a key. One not held yet is about to be loaded.
	/// </summary>
	internal Entry<TEntry> Read(Key<TEntry> key) {
		return this.slots.Get(key)?.Entry ?? Entry<TEntry>.Pending;
	}

	internal KeyedState<TEntry> Enter(Key<TEntry> key) {
		var next = this.Note(key);

		if (!next.slots.TryGet(key, out var slot)) {
			next.Load(new Slot(key, Entry<TEntry>.Pending) { Users = 1 });

			return next;
		}

		if (slot.IdleID != 0) {
			next.Work = next.Work.Add(new KeyedWork<TEntry>.CancelExpiry(slot.IdleID));
		}

		slot = slot with { Users = slot.Users + 1, IdleID = 0 };

		if (slot.LoadID == 0 && slot.Entry.Failure is not null) {
			next.Load(slot);
		} else {
			next.Store(slot);
		}

		return next;
	}

	internal KeyedState<TEntry> Leave(Key<TEntry> key) {
		if (!this.slots.TryGet(key, out var slot) || slot.Users == 0) {
			return this;
		}

		var next = this.Copy();

		slot = slot with { Users = slot.Users - 1 };

		if (slot.Users == 0) {
			next.Release(slot);
		} else {
			next.Store(slot);
		}

		return next;
	}

	internal KeyedState<TEntry> Reload(Key<TEntry> key) {
		ArgumentNullException.ThrowIfNull(key);

		var next = this.Note(key);

		if (!next.slots.TryGet(key, out var slot)) {
			return next;
		}

		if (slot.LoadID == 0) {
			next.Load(slot);
		} else {
			next.Store(slot with { Overtaken = true });
		}

		return next;
	}

	internal KeyedState<TEntry> Loaded(Key<TEntry> key, Int64 loadID, TEntry? value, Exception? failure) {
		if (!this.slots.TryGet(key, out var slot) || slot.LoadID != loadID) {
			return this;
		}

		var next = this.Copy();

		if (slot.Overtaken) {
			next.Load(slot);
		} else {
			next.Store(slot with {
				Entry = new Entry<TEntry>(failure is null ? value : slot.Entry.Value, false, failure),
				LoadID = 0,
			});
		}

		return next;
	}

	internal KeyedState<TEntry> Expire(Key<TEntry> key, Int64 idleID) {
		if (!this.slots.TryGet(key, out var slot) || slot.IdleID != idleID) {
			return this;
		}

		var next = this.Copy();

		next.Drop(slot);

		return next;
	}

	/// <summary>
	/// Returns the state without the work it asked for, once that has been taken from it.
	/// </summary>
	internal KeyedState<TEntry> Settle() {
		var next = this.Copy();

		next.Work = [];
		next.Changed = false;

		return next;
	}

	private KeyedState<TEntry> Copy() {
		return (KeyedState<TEntry>)this.MemberwiseClone();
	}

	// The methods below change this instance. They are only called on a copy no one else has seen yet.

	private void Store(Slot slot) {
		this.Changed |= !ReferenceEquals(this.Read(slot.Key), slot.Entry);
		this.slots = this.slots.SetOne(slot);
	}

	private void Load(Slot slot) {
		var entry = slot.Entry;

		this.lastID++;
		this.Work = this.Work.Add(new KeyedWork<TEntry>.StartLoad(slot.Key, this.lastID));
		this.Store(slot with {
			Entry = entry is { Loading: true, Failure: null } ? entry : new Entry<TEntry>(entry.Value, true, null),
			LoadID = this.lastID,
			Overtaken = false,
		});
	}

	private void Overtake(Slot slot, TEntry? value, Exception? failure) {
		var loading = slot.LoadID != 0;
		var unchanged = ReferenceEquals(slot.Entry.Value, value) && ReferenceEquals(slot.Entry.Failure, failure);

		this.Store(slot with {
			Entry = unchanged ? slot.Entry : new Entry<TEntry>(value, loading, failure),
			Overtaken = loading,
		});
	}

	private void Release(Slot slot) {
		this.lastID++;
		this.Work = this.Work.Add(new KeyedWork<TEntry>.StartExpiry(slot.Key, this.lastID));
		this.Store(slot with { IdleID = this.lastID });
	}

	private void Drop(Slot slot) {
		if (slot.LoadID != 0) {
			this.Work = this.Work.Add(new KeyedWork<TEntry>.CancelLoad(slot.LoadID));
		}

		if (slot.IdleID != 0) {
			this.Work = this.Work.Add(new KeyedWork<TEntry>.CancelExpiry(slot.IdleID));
		}

		this.slots = this.slots.RemoveOne(slot.Key);
	}

	private KeyedState<TEntry> Note(Key<TEntry> key) {
		var next = this.Copy();

		next.usedWithUser |= key.HasUser;
		next.usedWithoutUser |= !key.HasUser;

		if (next.usedWithUser && next.usedWithoutUser && !(this.usedWithUser && this.usedWithoutUser)) {
			next.Work = next.Work.Add(new KeyedWork<TEntry>.WarnAboutUser());
		}

		foreach (var (name, value) in key.Parts) {
			var type = value.GetType();

			if (!next.partTypes.TryGetValue(name, out var before)) {
				next.partTypes = next.partTypes.Add(name, type);
			} else if (before != type && !next.warnedParts.Contains(name)) {
				next.warnedParts = next.warnedParts.Add(name);
				next.Work = next.Work.Add(new KeyedWork<TEntry>.WarnAboutType(name, before, type));
			}
		}

		return next;
	}

	/// <summary>
	/// An entry with its bookkeeping: how many components use it, the load that is running and whether a change
	/// overtook it, and the wait after the last component left. An ID of zero means there is none.
	/// </summary>
	private sealed record Slot(Key<TEntry> Key, Entry<TEntry> Entry) {
		public Int32 Users { get; init; }

		public Int64 LoadID { get; init; }

		public Boolean Overtaken { get; init; }

		public Int64 IdleID { get; init; }
	}
}
