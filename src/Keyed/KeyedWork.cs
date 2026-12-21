using System;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// Something a reducer asks for but may not do itself, since reducers are pure. The feature does it once the
/// new state is in place.
/// </summary>
internal abstract record KeyedWork<TEntry> where TEntry : class {
	public sealed record StartLoad(Key<TEntry> Key, Int64 LoadID) : KeyedWork<TEntry>;

	public sealed record CancelLoad(Int64 LoadID) : KeyedWork<TEntry>;

	public sealed record StartExpiry(Key<TEntry> Key, Int64 IdleID) : KeyedWork<TEntry>;

	public sealed record CancelExpiry(Int64 IdleID) : KeyedWork<TEntry>;

	public sealed record WarnAboutUser : KeyedWork<TEntry>;

	public sealed record WarnAboutType(String Part, Type Before, Type Now) : KeyedWork<TEntry>;
}
