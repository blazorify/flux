using System.Collections.Concurrent;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Options;
using Blazorify.Flux.Tests.Components.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Blazorify.Flux.Tests.Components;

/// <summary>
/// Two visitors use the store at the same moment. What one of them dispatched runs on their own page, so a slow
/// effect never freezes the page of the other.
/// </summary>
public sealed class EffectRendererTests : IAsyncLifetime {
	private static readonly TimeSpan patience = TimeSpan.FromSeconds(10);

	private readonly WorkFeature feature = new();
	private readonly ManualResetEventSlim slow = new();
	private readonly IDispatcher dispatcher;
	private readonly Visitor a;
	private readonly Visitor b;

	public EffectRendererTests() {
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
		var store = provider.GetRequiredService<IStore>();

		this.dispatcher = provider.GetRequiredService<IDispatcher>();
		store.AddFeature(this.feature);
		this.a = new Visitor("A", store, this.dispatcher);
		this.b = new Visitor("B", store, this.dispatcher);
	}

	public Task InitializeAsync() {
		return Task.CompletedTask;
	}

	public async Task DisposeAsync() {
		this.slow.Set();
		await this.a.DisposeAsync();
		await this.b.DisposeAsync();
	}

	/// <summary>
	/// B dispatches while A's page is applying an action, and B's effect is slow, at once or after its first
	/// await. A can go on clicking, and the effect is on B's page, where it may render.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Dispatch_WhileAnotherPageIsApplying_RunsASlowEffectOnItsOwnPage(Boolean slowAtOnce) {
		var onOwnPage = new ConcurrentQueue<Boolean>();
		using var busy = new ManualResetEventSlim();

		await this.DispatchFromBWhileBusy(this.a.OnPage, new Work("slow") {
			Effect = async _ => {
				onOwnPage.Enqueue(this.b.Renderer.Dispatcher.CheckAccess());

				if (!slowAtOnce) {
					await Task.Delay(1);
					onOwnPage.Enqueue(this.b.Renderer.Dispatcher.CheckAccess());
				}

				busy.Set();
				this.slow.Wait(patience);
			},
		});
		Wait(() => { return busy.IsSet; });

		Assert.True(await Responds(this.a));
		Assert.All(onOwnPage, Assert.True);
	}

	/// <summary>
	/// B clicks while a background service is applying an action. B's effect still starts on B's page.
	/// </summary>
	[Fact]
	public async Task Dispatch_WhileABackgroundThreadIsApplying_RunsTheEffectOnItsOwnPage() {
		var onOwnPage = new ConcurrentQueue<Boolean>();

		await this.DispatchFromBWhileBusy(this.a.InRequest, new Work("effect") {
			Effect = _ => {
				onOwnPage.Enqueue(this.b.Renderer.Dispatcher.CheckAccess());

				return Task.CompletedTask;
			},
		});
		Wait(() => { return !onOwnPage.IsEmpty; });

		Assert.Equal([true], onOwnPage);
	}

	/// <summary>
	/// B clicks twice: the first while A's page is applying, the second when nobody is. B's effects start in the
	/// order of the clicks.
	/// </summary>
	[Fact]
	public async Task Dispatch_AfterAnEffectThatStillWaitsForThePage_StartsEffectsInOrder() {
		using var held = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		var started = new ConcurrentQueue<String>();

		Work Click(String name) {
			return new Work(name) {
				Effect = _ => {
					started.Enqueue(name);

					return Task.CompletedTask;
				},
			};
		}

		var holding = Task.Run(() => {
			return this.a.OnPage(() => { this.dispatcher.Dispatch(new HoldingWork(held, release).ToWork()); });
		});
		Wait(() => { return held.IsSet; });
		await this.b.OnPage(() => {
			this.dispatcher.Dispatch(Click("first"));
			release.Set();
			Wait(() => { return this.feature.State.Done.Contains("first"); });
			holding.Wait(patience);
			this.dispatcher.Dispatch(Click("second"));
		});
		Wait(() => { return started.Count == 2; });

		Assert.Equal(["first", "second"], started);
		Assert.Equal(["hold", "first", "second"], this.feature.State.Done);
	}

	/// <summary>
	/// An effect that had to wait for B's page dispatches another action. The effects of that one start after it,
	/// not in the middle of it.
	/// </summary>
	[Fact]
	public async Task Dispatch_FromAnEffectThatWaitedForThePage_StartsEffectsAfterIt() {
		var steps = new ConcurrentQueue<String>();

		await this.DispatchFromBWhileBusy(this.a.OnPage, new Work("first") {
			Effect = dispatcher => {
				// The page that applied this action is done by then, so this one applies the next itself.
				this.a.OnPage(() => { }).Wait(patience);
				dispatcher.Dispatch(new Work("second") {
					Effect = _ => {
						steps.Enqueue("second");

						return Task.CompletedTask;
					},
				});
				steps.Enqueue("first");

				return Task.CompletedTask;
			},
		});
		Wait(() => { return steps.Count == 2; });

		Assert.Equal(["first", "second"], steps);
	}

	/// <summary>
	/// B closes the page before the effect gets to run. It runs all the same, on nobody else's page, and the
	/// store goes on.
	/// </summary>
	[Fact]
	public async Task Dispatch_ThenThePageCloses_StillRunsTheEffectAndLaterActions() {
		using var held = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		var ranOnA = new ConcurrentQueue<Boolean>();

		var holding = Task.Run(() => {
			return this.a.OnPage(() => { this.dispatcher.Dispatch(new HoldingWork(held, release).ToWork()); });
		});
		Wait(() => { return held.IsSet; });
		await this.b.OnPage(() => {
			this.dispatcher.Dispatch(new Work("closing") {
				Effect = _ => {
					ranOnA.Enqueue(this.a.Renderer.Dispatcher.CheckAccess());

					throw new ObjectDisposedException("the page's services");
				},
			});
		});
		await this.b.DisposeAsync();
		release.Set();
		await holding;
		Wait(() => { return !ranOnA.IsEmpty; });
		await this.a.OnPage(() => { this.dispatcher.Dispatch(new Work("later")); });

		Assert.Equal([false], ranOnA);
		Wait(() => { return this.feature.State.Done.Contains("later"); });
	}

	/// <summary>
	/// Nobody else is dispatching. The change and the start of the effect are there when Dispatch returns, and an
	/// action the effect dispatches at once is applied as well: on a page, and without one.
	/// </summary>
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Dispatch_NobodyElseIsDispatching_IsDoneWhenItReturns(Boolean onPage) {
		var thread = 0;
		var effectThread = 0;
		var done = default(IReadOnlyList<String>);

		void Click() {
			thread = Environment.CurrentManagedThreadId;
			this.dispatcher.Dispatch(new Work("click") {
				Effect = dispatcher => {
					effectThread = Environment.CurrentManagedThreadId;
					dispatcher.Dispatch(new Work("from the effect"));

					return Task.CompletedTask;
				},
			});
			done = this.feature.State.Done;
		}

		await (onPage ? this.b.OnPage(Click) : this.b.InRequest(Click));

		Assert.Equal(thread, effectThread);
		Assert.Equal(["click", "from the effect"], done);
	}

	private async Task DispatchFromBWhileBusy(Func<Action, Task> applying, Work work) {
		var held = new ManualResetEventSlim();
		var release = new ManualResetEventSlim();

		_ = Task.Run(() => {
			return applying(() => { this.dispatcher.Dispatch(new HoldingWork(held, release).ToWork()); });
		});
		Wait(() => { return held.IsSet; });
		await this.b.OnPage(() => { this.dispatcher.Dispatch(work); });
		release.Set();
	}

	private static async Task<Boolean> Responds(Visitor visitor) {
		var click = Task.Run(() => { return visitor.OnPage(() => { }); });

		return await Task.WhenAny(click, Task.Delay(TimeSpan.FromSeconds(2))) == click;
	}

	private static void Wait(Func<Boolean> condition) {
		Assert.True(SpinWait.SpinUntil(condition, patience), "Waited 10 seconds for nothing.");
	}

	/// <summary>
	/// Keeps whoever applies it busy until the test lets go.
	/// </summary>
	private sealed record HoldingWork(ManualResetEventSlim Held, ManualResetEventSlim Release) {
		public Work ToWork() {
			return new Work("hold") {
				Reduce = () => {
					this.Held.Set();
					this.Release.Wait(patience);
				},
			};
		}
	}
}
