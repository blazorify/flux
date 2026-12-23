using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;
using Blazorify.Flux.Tests.Integration.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Blazorify.Flux.Tests.Integration;

public class FeatureDiscoveryTests {

	// xUnit v2 AsyncTestSyncContext defers Posts past synchronous Asserts; null Current makes notifications fire inline.
	private static void ClearSyncContext() =>
		SynchronizationContext.SetSynchronizationContext(null);

	private static ServiceProvider BuildProvider() {
		var services = new ServiceCollection();
		services.AddSingleton<ILogger<Store>>(NullLogger<Store>.Instance);
		services.AddSingleton<ILogger<Dispatcher>>(NullLogger<Dispatcher>.Instance);
		services.AddSingleton<FeatureBuilds>();
		services.AddBlazorifyFlux(opts => {
			opts.Assemblies = [typeof(DiscoverableFeature).Assembly];
		});
		return services.BuildServiceProvider();
	}

	[Fact]
	public void Initialize_WhenDiscoverableFeatureInScannedAssembly_RegistersFeature() {
		ClearSyncContext();
		using var sp = BuildProvider();
		var store = sp.GetRequiredService<IStore>();

		store.Initialize();

		Assert.NotNull(store.GetFeature<DiscoverableState>());
	}

	[Fact]
	public void Initialize_WhenFailingFeatureCoexistsWithDiscoverable_SkipsFailureRegistersWorking() {
		ClearSyncContext();
		using var sp = BuildProvider();
		var store = sp.GetRequiredService<IStore>();

		store.Initialize();

		Assert.Null(store.GetFeature<FailingDiscoverableState>());
		Assert.NotNull(store.GetFeature<DiscoverableState>());
	}

	[Fact]
	public void Initialize_WhenCalledTwice_IsIdempotent() {
		ClearSyncContext();
		using var sp = BuildProvider();
		var store = sp.GetRequiredService<IStore>();

		store.Initialize();
		var featureAfterFirst = store.GetFeature<DiscoverableState>();

		store.Initialize();

		Assert.Same(featureAfterFirst, store.GetFeature<DiscoverableState>());
	}

	/// <summary>
	/// An app declares a keyed collection the way it declares a feature; the scan must find it too, although it
	/// does not derive from Feature directly.
	/// </summary>
	[Fact]
	public void Initialize_KeyedFeatureInScannedAssembly_RegistersIt() {
		ClearSyncContext();
		using var sp = BuildProvider();
		var store = sp.GetRequiredService<IStore>();

		store.Initialize();

		Assert.IsType<DiscoverableEntriesFeature>(store.GetFeature<KeyedState<DiscoverableEntry>>());
	}

	/// <summary>
	/// Eight circuits start at once and each initializes the shared store; every feature must be built once.
	/// Initialize used to run unguarded, building a feature more than once in 285 of 300 probe runs, with
	/// plain dictionaries written from several threads.
	/// </summary>
	[Fact]
	public void Initialize_WhenCircuitsStartAtOnce_BuildsEachFeatureOnce() {
		ClearSyncContext();

		for (var run = 0; run < 50; run++) {
			using var sp = BuildProvider();
			var store = sp.GetRequiredService<IStore>();

			Parallel.For(0, 8, _ => store.Initialize());

			Assert.Equal(1, sp.GetRequiredService<FeatureBuilds>().Count);
			Assert.NotNull(store.GetFeature<CountedState>());
		}
	}

	// === Fixtures ===

	public sealed class FeatureBuilds {
		private int count;

		public int Count => Volatile.Read(ref this.count);

		public void Add() {
			Interlocked.Increment(ref this.count);
		}
	}

	public record CountedState;

	public class CountedFeature : Feature<CountedState> {
		public CountedFeature(FeatureBuilds builds) {
			builds.Add();
		}

		protected override void ConfigureReducers(ReducerBuilder builder) {
		}

		protected override void ConfigureEffects(EffectBuilder builder) {
		}
	}
}
