using Blazorify.Flux.Interfaces;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// Loads an entry again, for everyone using it. An entry the store does not hold is left alone; it loads when
/// a component first uses it.
/// </summary>
/// <param name="Key">The key of the entry.</param>
/// <typeparam name="TEntry">The type of the entry.</typeparam>
/// <example>
/// <code>
/// this.Dispatch(new Reload&lt;Order&gt;(Key.For&lt;Order&gt;().ByUser(this.userID).ByID(this.OrderID)));
/// </code>
/// </example>
public sealed record Reload<TEntry>(Key<TEntry> Key) : IAction where TEntry : class;
