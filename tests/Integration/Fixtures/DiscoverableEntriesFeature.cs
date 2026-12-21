using Blazorify.Flux.Keyed;

namespace Blazorify.Flux.Tests.Integration.Fixtures;

public sealed record DiscoverableEntry(Int32 ID);

public sealed class DiscoverableEntriesFeature : KeyedFeature<DiscoverableEntry> {
	protected override Task<DiscoverableEntry?> Load(Key<DiscoverableEntry> key, CancellationToken cancellationToken) {
		return Task.FromResult<DiscoverableEntry?>(new DiscoverableEntry(key.ID<Int32>()));
	}
}
