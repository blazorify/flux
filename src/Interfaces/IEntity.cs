using System;

namespace Blazorify.Flux.Interfaces {
	/// <summary>
	/// Marks nothing; an EntityState collection takes a key selector instead.
	/// </summary>
	[Obsolete("Nothing uses IEntity. Give EntityState a key selector instead. IEntity is removed in 2.0.")]
	public interface IEntity {
	}
}
