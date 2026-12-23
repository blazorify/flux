using System;
using Blazorify.Flux.Interfaces;
using Microsoft.Extensions.Logging;

namespace Blazorify.Flux.Keyed;

/// <summary>
/// Lets the store hand a keyed feature what it needs, so that a developer's constructor does not have to.
/// </summary>
internal interface IKeyedFeature {
	void Attach(Func<IDispatcher> dispatcher, TimeProvider time, ILogger logger);
}
