namespace Blazorify.Flux.Keyed;

/// <summary>
/// How long a keyed collection keeps an entry.
/// </summary>
public enum Keep {
	/// <summary>
	/// Until one minute after the last component using it has left.
	/// </summary>
	WhileUsed,

	/// <summary>
	/// For the life of the store, or until a reducer removes it. Meant for data shared by everyone; entries
	/// kept per user add up.
	/// </summary>
	Always,
}
