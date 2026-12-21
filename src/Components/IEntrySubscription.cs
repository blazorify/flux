using System;

namespace Blazorify.Flux.Components;

internal interface IEntrySubscription : IDisposable {
	/// <summary>
	/// Asks the component for its key again, and moves to that entry when it is another one.
	/// </summary>
	void Refresh();
}
