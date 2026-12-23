namespace Blazorify.Flux.Keyed;

/// <summary>
/// Starts the key of an entry in a keyed collection.
/// </summary>
/// <remarks>
/// A reducer and a component subscription are handed a started key. Use this anywhere else, for example to
/// build a <see cref="Reload{TEntry}"/>.
/// </remarks>
public static class Key {
	/// <summary>
	/// Starts a key for an entry of this type. Without any part it names the only entry of its collection.
	/// </summary>
	/// <typeparam name="TEntry">The type of the entry; keys of two types are never equal.</typeparam>
	/// <example>
	/// <code>
	/// Key.For&lt;Order&gt;().ByUser(userID).ByID(orderID)
	/// </code>
	/// </example>
	public static Key<TEntry> For<TEntry>() where TEntry : class {
		return Key<TEntry>.Empty;
	}
}
