using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;
using Blazorify.Flux.Options;
using Blazorify.Flux.Tests.Components.Fixtures;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Key = Blazorify.Flux.Keyed.Key;

namespace Blazorify.Flux.Tests.Components;

/// <summary>
/// Two visitors share the store. Code one of them wrote into it must act for that visitor, whoever caused it
/// to run: an app that keeps its signed-in user in an AsyncLocal showed one visitor the chats of another.
/// </summary>
public class CallerContextTests : IAsyncLifetime {
	private static readonly AsyncLocal<Object?> request = new();

	private readonly VisitsFeature visits = new();
	private readonly ChatTitlesFeature titles = new();
	private readonly IStore store;
	private readonly IDispatcher dispatcher;
	private readonly Visitor a;
	private readonly Visitor b;

	public CallerContextTests() {
		var services = new ServiceCollection();

		services.AddSingleton<IStore>(sp => new Store(
			Microsoft.Extensions.Options.Options.Create(new BlazorifyFluxOptions()),
			sp,
			NullLogger<Store>.Instance
		));
		services.AddSingleton<IDispatcher>(sp => new Dispatcher(
			sp.GetRequiredService<IStore>(),
			NullLogger<Dispatcher>.Instance
		));

		var provider = services.BuildServiceProvider();

		this.store = provider.GetRequiredService<IStore>();
		this.dispatcher = provider.GetRequiredService<IDispatcher>();
		this.store.AddFeature(this.visits);
		this.store.AddFeature(this.titles);
		this.a = new Visitor("A", this.store, this.dispatcher);
		this.b = new Visitor("B", this.store, this.dispatcher);
	}

	public Task InitializeAsync() {
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() {
		await this.a.DisposeAsync();
		await this.b.DisposeAsync();
	}

	/// <summary>
	/// B subscribes, on their page or in a request, and A dispatches. Every kind of subscription is called for
	/// B, both with the first value and with the change; an async one also after its first await.
	/// </summary>
	[Theory]
	[InlineData("state", true)]
	[InlineData("state", false)]
	[InlineData("selector", true)]
	[InlineData("selector", false)]
	[InlineData("async selector", true)]
	[InlineData("async selector", false)]
	[InlineData("composed", true)]
	[InlineData("composed", false)]
	[InlineData("async composed", true)]
	[InlineData("async composed", false)]
	public async Task Subscribe_AnotherVisitorDispatches_RunsForTheSubscriber(String way, Boolean onPage) {
		var seen = new ConcurrentQueue<String>();
		var perCall = way.StartsWith("async") ? 2 : 1;

		void Subscribe() {
			var selector = this.store.Select<VisitsState, Int32>(state => state.Count);
			var composed = this.store.Select(selector, this.store.Select<KeyedState<ChatTitle>, Int32>(state => state.Count), (visits, _) => visits);

			void Read() {
				seen.Enqueue(Visitor.Current);
			}

			async Task ReadTwice() {
				seen.Enqueue(Visitor.Current);
				await Task.Delay(1);
				seen.Enqueue(Visitor.Current);
			}

			_ = way switch {
				"state" => this.store.Subscribe<VisitsState>(_ => { Read(); }),
				"selector" => this.store.Subscribe(selector, _ => { Read(); }),
				"async selector" => this.store.Subscribe(selector, _ => { return ReadTwice(); }),
				"composed" => this.store.Subscribe(composed, _ => { Read(); }),
				"async composed" => this.store.Subscribe(composed, _ => { return ReadTwice(); }),
				_ => throw new ArgumentOutOfRangeException(nameof(way)),
			};
		}

		await (onPage ? this.b.OnPage(Subscribe) : this.b.InRequest(Subscribe));
		WaitFor(seen, perCall);
		await this.a.OnPage(() => { this.dispatcher.Dispatch(new Visit()); });
		WaitFor(seen, perCall * 2);

		Assert.Equal(Enumerable.Repeat("B", perCall * 2), seen);
	}

	/// <summary>
	/// The projector is the subscriber's code too, and runs again for every change.
	/// </summary>
	[Fact]
	public async Task Subscribe_AnotherVisitorDispatches_SelectsForTheSubscriber() {
		var seen = new ConcurrentQueue<String>();

		await this.b.OnPage(() => {
			this.store.Subscribe(this.store.Select<VisitsState, Int32>(state => {
				seen.Enqueue(Visitor.Current);

				return state.Count;
			}), _ => { });
		});
		await this.a.OnPage(() => { this.dispatcher.Dispatch(new Visit()); });
		WaitFor(seen, 2);

		Assert.Equal(["B", "B"], seen);
	}

	/// <summary>
	/// B's component is open while A dispatches: its callback runs, and it renders, for B.
	/// </summary>
	[Theory]
	[InlineData("state")]
	[InlineData("async")]
	[InlineData("value")]
	public async Task FluxComponent_AnotherVisitorDispatches_RunsAndRendersForItsVisitor(String way) {
		var page = await this.OpenReader(way);
		WaitFor(page.Instance.Callbacks, 1);
		await this.b.OnPage(() => { });
		var renders = page.Instance.Renders.Count;

		await this.a.OnPage(() => { this.dispatcher.Dispatch(new Visit()); });
		WaitFor(page.Instance.Callbacks, 2);
		WaitFor(page.Instance.Renders, renders + 1);

		Assert.Equal(["B", "B"], page.Instance.Callbacks);
		Assert.All(page.Instance.Renders, visitor => { Assert.Equal("B", visitor); });
	}

	/// <summary>
	/// B's title loads, which nobody dispatches, and is then renamed by A. B's component is called for B each time.
	/// </summary>
	[Fact]
	public async Task FluxComponent_EntryLoadsAndAnotherVisitorChangesIt_RunsForItsVisitor() {
		var page = await this.OpenReader("entry");
		Wait(() => { return this.titles.State.Read(Key.For<ChatTitle>().ByUser("B")).Value is not null; });
		await this.b.OnPage(() => { });
		var loaded = page.Instance.Callbacks.Count;

		await this.a.OnPage(() => { this.dispatcher.Dispatch(new RenameChat("B", "renamed")); });
		WaitFor(page.Instance.Callbacks, loaded + 1);

		Assert.All(page.Instance.Callbacks, visitor => { Assert.Equal("B", visitor); });
	}

	/// <summary>
	/// A's action makes a panel on B's page show B's chat title. The title belongs to whoever is signed in, and
	/// that is B.
	/// </summary>
	[Fact]
	public async Task FluxComponent_AnotherVisitorMakesAChildAppear_ShowsItsOwnVisitorsEntry() {
		var page = default(IRenderedComponent<ChatPanelComponent>);
		await this.b.OnPage(() => { page = this.b.Render<ChatPanelComponent>(); });

		await this.a.OnPage(() => { this.dispatcher.Dispatch(new Visit()); });
		WaitFor(this.titles.Loads, 1);

		page!.WaitForAssertion(() => { Assert.Equal("chat of B", page!.Find("p").TextContent); });
	}

	/// <summary>
	/// B dispatches while A's thread is still applying an action, so A's thread applies B's too. It does so for
	/// B: in the reducer, in the effect, and after the effect's first await.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Dispatch_WhileAnotherVisitorIsDispatching_RunsForItsOwnVisitor(Boolean onPage) {
		using var held = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();

		void Hold() {
			this.dispatcher.Dispatch(new HoldDispatcher(held, release));
		}

		void Visit() {
			this.dispatcher.Dispatch(new Visit());
		}

		var holding = Task.Run(() => { return onPage ? this.a.OnPage(Hold) : this.a.InRequest(Hold); });
		Wait(() => { return held.IsSet; });
		await (onPage ? this.b.OnPage(Visit) : this.b.InRequest(Visit));
		Assert.Empty(this.visits.ReducedFor);
		release.Set();
		await holding;
		WaitFor(this.visits.EffectRanFor, 2);

		Assert.Equal(["B"], this.visits.ReducedFor);
		Assert.Equal(["B", "B"], this.visits.EffectRanFor);
	}

	/// <summary>
	/// The thread that brings a loaded title is still telling its subscribers when B dispatches, and applies B's
	/// action as well. That thread acts for nobody; B's action still runs for B.
	/// </summary>
	[Fact]
	public async Task Dispatch_WhileALoadIsBeingApplied_RunsForItsOwnVisitor() {
		using var held = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();

		await this.a.InRequest(() => {
			this.store.Subscribe(this.store.Select<KeyedState<ChatTitle>, ChatTitle?>(state => {
				return state.Read(Key.For<ChatTitle>().ByUser("A")).Value;
			}), title => {
				if (title is not null) {
					held.Set();
					release.Wait(TimeSpan.FromSeconds(10));
				}
			});
		});
		await this.a.OnPage(() => { this.a.Render<ChatTitleComponent>(); });
		Wait(() => { return held.IsSet; });
		await this.b.OnPage(() => { this.dispatcher.Dispatch(new Visit()); });
		Assert.Empty(this.visits.ReducedFor);
		release.Set();
		WaitFor(this.visits.EffectRanFor, 2);

		Assert.Equal(["B"], this.visits.ReducedFor);
		Assert.Equal(["B", "B"], this.visits.EffectRanFor);
	}

	/// <summary>
	/// B subscribed and dispatched while the flow of its context was suppressed, as code that starts background
	/// work does. Nothing may run for A instead.
	/// </summary>
	[Fact]
	public async Task FlowSuppressed_AnotherVisitorDispatches_NeverRunsForThem() {
		using var held = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		var seen = new ConcurrentQueue<String>();

		await this.b.InRequest(() => {
			using (ExecutionContext.SuppressFlow()) {
				this.store.Subscribe<VisitsState>(_ => { seen.Enqueue(Visitor.Current); });
			}
		});
		var holding = Task.Run(() => {
			return this.a.InRequest(() => { this.dispatcher.Dispatch(new HoldDispatcher(held, release)); });
		});
		Wait(() => { return held.IsSet; });
		await this.b.InRequest(() => {
			using (ExecutionContext.SuppressFlow()) {
				this.dispatcher.Dispatch(new Visit());
				Assert.True(ExecutionContext.IsFlowSuppressed());
			}
		});
		release.Set();
		await holding;
		WaitFor(this.visits.EffectRanFor, 2);

		Assert.Equal(["B", "B"], seen);
		Assert.Equal(["B"], this.visits.ReducedFor);
		Assert.Equal(["B", "B"], this.visits.EffectRanFor);
	}

	/// <summary>
	/// A component keeps its subscription in a field and is itself kept after it was disposed. What was ambient
	/// when it subscribed, such as a whole request, must not stay in memory with it.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void Dispose_SubscriptionStillReferenced_LetsGoOfWhatWasAmbient(Boolean composed) {
		var ambient = this.SubscribeInRequest(composed, out var subscription);
		Collect();
		Assert.True(ambient.IsAlive);

		subscription.Dispose();
		Collect();

		Assert.False(ambient.IsAlive);
		GC.KeepAlive(subscription);
	}

	/// <summary>
	/// The first subscriber to hear of a change unsubscribes the second, which was about to be told on the same
	/// thread. The second is skipped, and the third still hears of it.
	/// </summary>
	[Fact]
	public async Task Dispose_ByAnotherSubscriberDuringADispatch_SkipsOnlyThatSubscriber() {
		var seen = new ConcurrentQueue<String>();
		var second = default(IDisposable);

		await this.b.InRequest(() => {
			this.store.Subscribe<VisitsState>(_ => { second?.Dispose(); });
			second = this.store.Subscribe<VisitsState>(state => { seen.Enqueue($"second {state.Count}"); });
			this.store.Subscribe<VisitsState>(state => { seen.Enqueue($"third {state.Count} {Visitor.Current}"); });
		});
		await this.a.InRequest(() => { this.dispatcher.Dispatch(new Visit()); });

		Assert.Equal(["second 0", "third 0 B", "third 1 B"], seen);
	}

	/// <summary>
	/// B unsubscribes while its callback is still running. The callback goes on for B, also after it awaited.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Dispose_WhileTheCallbackRuns_StillRunsForTheSubscriber(Boolean onPage) {
		var seen = new ConcurrentQueue<String>();
		var subscription = default(IDisposable);

		void Subscribe() {
			subscription = this.store.Subscribe(this.store.Select<VisitsState, Int32>(state => state.Count), async count => {
				if (count == 0) {
					return;
				}

				subscription!.Dispose();
				seen.Enqueue(Visitor.Current);
				await Task.Delay(1);
				seen.Enqueue(Visitor.Current);
			});
		}

		await (onPage ? this.b.OnPage(Subscribe) : this.b.InRequest(Subscribe));
		await this.a.OnPage(() => { this.dispatcher.Dispatch(new Visit()); });
		WaitFor(seen, 2);

		Assert.Equal(["B", "B"], seen);
	}

	// Not inlined, so that no local of the test keeps the ambient object alive.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private WeakReference SubscribeInRequest(Boolean composed, out IDisposable subscription) {
		var ambient = new Object();
		var subscribed = default(IDisposable);

		ExecutionContext.Run(ExecutionContext.Capture()!, _ => {
			request.Value = ambient;
			subscribed = composed
				? this.store.Subscribe(this.store.Select(
					this.store.Select<VisitsState, Int32>(state => state.Count),
					this.store.Select<KeyedState<ChatTitle>, Int32>(state => state.Count),
					(visits, titles) => visits + titles
				), static (Int32 _) => { })
				: this.store.Subscribe<VisitsState>(static _ => { });
		}, null);
		subscription = subscribed!;

		return new WeakReference(ambient);
	}

	private static void Collect() {
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
	}

	private async Task<IRenderedComponent<ReaderComponent>> OpenReader(String way) {
		var page = default(IRenderedComponent<ReaderComponent>);
		await this.b.OnPage(() => {
			page = this.b.Render<ReaderComponent>(parameters => { parameters.Add(component => component.Way, way); });
		});

		return page!;
	}

	private static void WaitFor(ConcurrentQueue<String> seen, Int32 count) {
		Wait(() => { return seen.Count >= count; });
	}

	private static void Wait(Func<Boolean> condition) {
		Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "Waited 10 seconds for nothing.");
	}
}
