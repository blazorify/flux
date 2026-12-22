using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// Identifies one entry of a keyed collection by named parts, such as the user it belongs to and its ID.
/// </summary>
/// <remarks>
/// Two keys are equal when they have the same parts, whatever order these were added in. Names ignore case.
/// Values must match in type too: <c>ByID(1)</c> and <c>ByID(1L)</c> are two keys.
///
/// A key is immutable; each method that adds a part returns a new one.
/// </remarks>
/// <typeparam name="TEntry">The type of the entry.</typeparam>
public sealed class Key<TEntry> : IEquatable<Key<TEntry>> where TEntry : class {
	private const String userPart = "User";
	private const String idPart = "ID";

	internal static readonly Key<TEntry> Empty = new(ImmutableDictionary.Create<String, Object>(StringComparer.OrdinalIgnoreCase));

	private readonly ImmutableDictionary<String, Object> parts;

	private Key(ImmutableDictionary<String, Object> parts) {
		this.parts = parts;
	}

	internal IEnumerable<KeyValuePair<String, Object>> Parts {
		get {
			return this.parts;
		}
	}

	internal Boolean HasUser {
		get {
			return this.parts.ContainsKey(userPart);
		}
	}

	/// <summary>
	/// Adds the user the entry belongs to.
	/// </summary>
	/// <remarks>
	/// Take the ID from the signed-in user, never from the address, and filter by it in the loader. Every
	/// visitor shares the store, and whoever builds a user's key gets that user's entry.
	/// </remarks>
	public Key<TEntry> ByUser<TValue>(TValue userID) where TValue : notnull {
		return this.By(userPart, userID);
	}

	/// <summary>
	/// Adds the entry's own ID.
	/// </summary>
	public Key<TEntry> ByID<TValue>(TValue id) where TValue : notnull {
		return this.By(idPart, id);
	}

	/// <summary>
	/// Adds a part under a name of your own.
	/// </summary>
	/// <param name="name">Says what the value is, such as <c>Year</c>.</param>
	/// <param name="value">A number, text, date, enum, record or anything else that compares by value.</param>
	/// <exception cref="ArgumentNullException">The value is null.</exception>
	/// <exception cref="ArgumentException">The key already has a part with this name, or the value compares by reference.</exception>
	public Key<TEntry> By<TValue>(String name, TValue value) where TValue : notnull {
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		ArgumentNullException.ThrowIfNull(value);

		if (this.parts.ContainsKey(name)) {
			throw new ArgumentException($"The key already has a part named '{name}'.", nameof(name));
		}

		// Such a value never equals another one like it, so every new key would load its entry again.
		if (value is not (ValueType or String) && value.GetType().GetMethod(nameof(this.Equals), [typeof(Object)])?.DeclaringType == typeof(Object)) {
			throw new ArgumentException($"A {value.GetType()} compares by reference and cannot be part of a key.", nameof(value));
		}

		return new Key<TEntry>(this.parts.Add(name, value));
	}

	/// <summary>
	/// Reads back the user added with <see cref="ByUser{TValue}"/>.
	/// </summary>
	/// <exception cref="InvalidOperationException">The key has no user, or its type is another one.</exception>
	public TValue User<TValue>() where TValue : notnull {
		return this.Get<TValue>(userPart);
	}

	/// <summary>
	/// Reads back the ID added with <see cref="ByID{TValue}"/>.
	/// </summary>
	/// <exception cref="InvalidOperationException">The key has no ID, or its type is another one.</exception>
	public TValue ID<TValue>() where TValue : notnull {
		return this.Get<TValue>(idPart);
	}

	/// <summary>
	/// Reads back a part added with <see cref="By{TValue}"/>.
	/// </summary>
	/// <exception cref="InvalidOperationException">The key has no such part, or its type is another one.</exception>
	public TValue Get<TValue>(String name) where TValue : notnull {
		ArgumentException.ThrowIfNullOrWhiteSpace(name);

		if (!this.parts.TryGetValue(name, out var value)) {
			throw new InvalidOperationException($"The key {this} has no part named '{name}'.");
		}

		if (value is not TValue typed) {
			throw new InvalidOperationException($"The part '{name}' of the key {this} is a {value.GetType()}, not a {typeof(TValue)}.");
		}

		return typed;
	}

	/// <inheritdoc />
	public Boolean Equals(Key<TEntry>? other) {
		return other is not null
			&& this.parts.Count == other.parts.Count
			&& this.parts.All(part => other.parts.TryGetValue(part.Key, out var value) && value.Equals(part.Value));
	}

	/// <inheritdoc />
	public override Boolean Equals(Object? obj) {
		return this.Equals(obj as Key<TEntry>);
	}

	/// <inheritdoc />
	public override Int32 GetHashCode() {
		// Combined without an order, as the parts of equal keys may have been added in different ones.
		return this.parts.Aggregate(0, (hash, part) => {
			return hash ^ HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(part.Key), part.Value);
		});
	}

	/// <summary>
	/// Names the entry's type and the parts, without their values: they end up in logs, and may be personal.
	/// </summary>
	public override String ToString() {
		return $"{typeof(TEntry)} ({String.Join(", ", this.parts.Keys.Order(StringComparer.Ordinal))})";
	}
}
