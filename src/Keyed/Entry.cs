using System;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// What a component is given for a key: the value, and whether it is loading or failed to load.
/// </summary>
/// <remarks>
/// No value, not loading and no failure means the loader found nothing.
/// </remarks>
/// <typeparam name="TEntry">The type of the value.</typeparam>
public sealed class Entry<TEntry> where TEntry : class {
	internal static readonly Entry<TEntry> Pending = new(null, true, null);

	internal Entry(TEntry? value, Boolean loading, Exception? failure) {
		this.Value = value;
		this.Loading = loading;
		this.Failure = failure;
	}

	/// <summary>
	/// The value, or null when there is none. It stays while the entry loads again, and when that fails.
	/// </summary>
	public TEntry? Value { get; }

	/// <summary>
	/// Whether the entry is being loaded, for the first time or again.
	/// </summary>
	public Boolean Loading { get; }

	/// <summary>
	/// What the last load threw, or null when it succeeded. It is logged already, and its message may hold
	/// details a visitor should not see.
	/// </summary>
	public Exception? Failure { get; }
}
