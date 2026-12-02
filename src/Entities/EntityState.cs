using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Blazorify.Flux.Entities {
	/// <summary>
	/// An immutable collection of entities, found by key and looped over in the order they were added.
	/// </summary>
	/// <remarks>
	/// Every change returns a new collection, or this same instance when nothing changed, so a reducer can
	/// assign the result to its state and subscribers are notified only of a real change.
	///
	/// It is not built to be serialized: the key selector is a function and there is no parameterless
	/// constructor. To save or send the entities, serialize them and build a new collection from them.
	/// </remarks>
	/// <typeparam name="TEntity">The type of the entities.</typeparam>
	/// <typeparam name="TKey">The type of the key that identifies an entity.</typeparam>
	public class EntityState<TEntity, TKey> : IReadOnlyCollection<TEntity> where TEntity : class where TKey : notnull {
		private readonly Func<TEntity, TKey> keySelector;
		private readonly ImmutableDictionary<TKey, Int64> positions;
		private readonly ImmutableSortedDictionary<Int64, TEntity> entities;
		private readonly Int64 nextPosition;

		/// <summary>
		/// Creates a collection. Where two entities share a key, the last one is kept.
		/// </summary>
		/// <param name="initialEntities">The entities the collection starts with.</param>
		/// <param name="keySelector">Returns the key of an entity; it must always return the same key for the same entity.</param>
		public EntityState(
			IEnumerable<TEntity> initialEntities,
			Func<TEntity, TKey> keySelector
		) {
			ArgumentNullException.ThrowIfNull(initialEntities);
			ArgumentNullException.ThrowIfNull(keySelector);

			var initial = new EntityState<TEntity, TKey>(
				keySelector,
				ImmutableDictionary<TKey, Int64>.Empty,
				ImmutableSortedDictionary<Int64, TEntity>.Empty,
				0
			).SetMany(initialEntities);

			this.keySelector = keySelector;
			this.positions = initial.positions;
			this.entities = initial.entities;
			this.nextPosition = initial.nextPosition;
		}

		private EntityState(
			Func<TEntity, TKey> keySelector,
			ImmutableDictionary<TKey, Int64> positions,
			ImmutableSortedDictionary<Int64, TEntity> entities,
			Int64 nextPosition
		) {
			this.keySelector = keySelector;
			this.positions = positions;
			this.entities = entities;
			this.nextPosition = nextPosition;
		}

		/// <summary>
		/// The number of entities.
		/// </summary>
		public Int32 Count {
			get {
				return this.entities.Count;
			}
		}

		/// <summary>
		/// Returns the entity with this key, or null when there is none.
		/// </summary>
		public TEntity? Get(TKey key) {
			return this.positions.TryGetValue(key, out var position) ? this.entities[position] : null;
		}

		/// <summary>
		/// Finds the entity with this key, and says whether there is one.
		/// </summary>
		public Boolean TryGet(TKey key, [NotNullWhen(true)] out TEntity? entity) {
			entity = this.Get(key);

			return entity is not null;
		}

		/// <summary>
		/// Whether there is an entity with this key.
		/// </summary>
		public Boolean Contains(TKey key) {
			return this.positions.ContainsKey(key);
		}

		/// <summary>
		/// Loops over the entities in the order they were added. A replaced entity keeps its place.
		/// </summary>
		public IEnumerator<TEntity> GetEnumerator() {
			return this.entities.Values.GetEnumerator();
		}

		/// <inheritdoc />
		IEnumerator IEnumerable.GetEnumerator() {
			return this.GetEnumerator();
		}

		/// <summary>
		/// Adds the entity, or replaces the one with the same key.
		/// </summary>
		public EntityState<TEntity, TKey> SetOne(TEntity entity) {
			ArgumentNullException.ThrowIfNull(entity);

			var key = this.keySelector(entity);

			if (!this.positions.TryGetValue(key, out var position)) {
				return new EntityState<TEntity, TKey>(
					this.keySelector,
					this.positions.Add(key, this.nextPosition),
					this.entities.Add(this.nextPosition, entity),
					this.nextPosition + 1
				);
			}

			if (EqualityComparer<TEntity>.Default.Equals(this.entities[position], entity)) {
				return this;
			}

			return new EntityState<TEntity, TKey>(
				this.keySelector,
				this.positions,
				this.entities.SetItem(position, entity),
				this.nextPosition
			);
		}

		/// <summary>
		/// Adds the entities, replacing those with the same keys.
		/// </summary>
		public EntityState<TEntity, TKey> SetMany(IEnumerable<TEntity> entities) {
			ArgumentNullException.ThrowIfNull(entities);

			return entities.Aggregate(this, (state, entity) => {
				return state.SetOne(entity);
			});
		}

		/// <summary>
		/// Replaces the whole collection with these entities.
		/// </summary>
		public EntityState<TEntity, TKey> SetAll(IEnumerable<TEntity> entities) {
			ArgumentNullException.ThrowIfNull(entities);

			var replaced = this.RemoveAll().SetMany(entities);

			return replaced.SequenceEqual(this) ? this : replaced;
		}

		/// <summary>
		/// Adds the entity, unless there is already one with the same key.
		/// </summary>
		public EntityState<TEntity, TKey> AddOne(TEntity entity) {
			ArgumentNullException.ThrowIfNull(entity);

			return this.Contains(this.keySelector(entity)) ? this : this.SetOne(entity);
		}

		/// <summary>
		/// Adds the entities whose keys are not there yet.
		/// </summary>
		public EntityState<TEntity, TKey> AddMany(IEnumerable<TEntity> entities) {
			ArgumentNullException.ThrowIfNull(entities);

			return entities.Aggregate(this, (state, entity) => {
				return state.AddOne(entity);
			});
		}

		/// <summary>
		/// Replaces the entity with the same key, if there is one.
		/// </summary>
		public EntityState<TEntity, TKey> UpdateOne(TEntity entity) {
			ArgumentNullException.ThrowIfNull(entity);

			return this.Contains(this.keySelector(entity)) ? this.SetOne(entity) : this;
		}

		/// <summary>
		/// Changes the entity with this key, if there is one.
		/// </summary>
		/// <param name="key">The key of the entity.</param>
		/// <param name="update">Returns the changed entity; its key must stay the same.</param>
		/// <exception cref="InvalidOperationException">The changed entity has another key.</exception>
		public EntityState<TEntity, TKey> UpdateOne(TKey key, Func<TEntity, TEntity> update) {
			ArgumentNullException.ThrowIfNull(update);

			return this.TryGet(key, out var entity) ? this.SetChanged(key, update(entity)) : this;
		}

		/// <summary>
		/// Replaces the entities whose keys are already there.
		/// </summary>
		public EntityState<TEntity, TKey> UpdateMany(IEnumerable<TEntity> entities) {
			ArgumentNullException.ThrowIfNull(entities);

			return entities.Aggregate(this, (state, entity) => {
				return state.UpdateOne(entity);
			});
		}

		/// <summary>
		/// Adds the entity, or replaces the one with the same key.
		/// </summary>
		public EntityState<TEntity, TKey> UpsertOne(TEntity entity) {
			return this.SetOne(entity);
		}

		/// <summary>
		/// Changes the entity with this key, creating it first when there is none.
		/// </summary>
		/// <param name="key">The key of the entity.</param>
		/// <param name="create">Returns the entity to start from when there is none.</param>
		/// <param name="update">Returns the changed entity, whether it was there or just created; its key must stay the same.</param>
		/// <exception cref="InvalidOperationException">The changed entity has another key.</exception>
		public EntityState<TEntity, TKey> UpsertOne(TKey key, Func<TKey, TEntity> create, Func<TEntity, TEntity> update) {
			ArgumentNullException.ThrowIfNull(create);
			ArgumentNullException.ThrowIfNull(update);

			return this.SetChanged(key, update(this.Get(key) ?? create(key)));
		}

		/// <summary>
		/// Adds the entities, replacing those with the same keys.
		/// </summary>
		public EntityState<TEntity, TKey> UpsertMany(IEnumerable<TEntity> entities) {
			return this.SetMany(entities);
		}

		/// <summary>
		/// Removes the entity with the same key as this one, if there is one.
		/// </summary>
		public EntityState<TEntity, TKey> RemoveOne(TEntity entity) {
			ArgumentNullException.ThrowIfNull(entity);

			return this.RemoveOne(this.keySelector(entity));
		}

		/// <summary>
		/// Removes the entity with this key, if there is one.
		/// </summary>
		public EntityState<TEntity, TKey> RemoveOne(TKey key) {
			if (!this.positions.TryGetValue(key, out var position)) {
				return this;
			}

			return new EntityState<TEntity, TKey>(
				this.keySelector,
				this.positions.Remove(key),
				this.entities.Remove(position),
				this.nextPosition
			);
		}

		/// <summary>
		/// Removes the entities with the same keys as these.
		/// </summary>
		public EntityState<TEntity, TKey> RemoveMany(IEnumerable<TEntity> entities) {
			ArgumentNullException.ThrowIfNull(entities);

			return this.RemoveMany(entities.Select(this.keySelector));
		}

		/// <summary>
		/// Removes the entities with these keys.
		/// </summary>
		public EntityState<TEntity, TKey> RemoveMany(IEnumerable<TKey> keys) {
			ArgumentNullException.ThrowIfNull(keys);

			return keys.Aggregate(this, (state, key) => {
				return state.RemoveOne(key);
			});
		}

		/// <summary>
		/// Removes every entity.
		/// </summary>
		public EntityState<TEntity, TKey> RemoveAll() {
			if (this.Count == 0) {
				return this;
			}

			return new EntityState<TEntity, TKey>(
				this.keySelector,
				this.positions.Clear(),
				this.entities.Clear(),
				0
			);
		}

		private EntityState<TEntity, TKey> SetChanged(TKey key, TEntity entity) {
			var changed = this.SetOne(entity);

			// Stored under another key, the entity would be found by one key and removed by another.
			if (!this.positions.KeyComparer.Equals(this.keySelector(entity), key)) {
				throw new InvalidOperationException($"The entity with key '{key}' was changed to one with key '{this.keySelector(entity)}'.");
			}

			return changed;
		}
	}
}
