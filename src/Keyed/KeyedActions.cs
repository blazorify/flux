using System;
using Blazorify.Flux.Interfaces;

namespace Blazorify.Flux.Keyed;

internal static class KeyedActions<TEntry> where TEntry : class {
	/// <summary>
	/// A component starts using an entry.
	/// </summary>
	public sealed record Enter(Key<TEntry> Key) : IAction;

	/// <summary>
	/// A component stops using an entry.
	/// </summary>
	public sealed record Leave(Key<TEntry> Key) : IAction;

	/// <summary>
	/// A load ended, with a value or a failure.
	/// </summary>
	public sealed record Loaded(Key<TEntry> Key, Int64 LoadID, TEntry? Value, Exception? Failure) : IAction;

	/// <summary>
	/// The time an unused entry is kept has passed.
	/// </summary>
	public sealed record Expire(Key<TEntry> Key, Int64 IdleID) : IAction;
}
