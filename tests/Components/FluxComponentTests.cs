using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Options;
using Blazorify.Flux.Tests.Components.Fixtures;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Blazorify.Flux.Tests.Components;

public class FluxComponentTests : BunitContext {

	public FluxComponentTests() {
		this.Services.AddSingleton<IStore>(sp => new Store(
			Microsoft.Extensions.Options.Options.Create(new BlazorifyFluxOptions()),
			sp,
			NullLogger<Store>.Instance));
		this.Services.AddSingleton<IDispatcher>(sp => new Dispatcher(
			sp.GetRequiredService<IStore>(),
			NullLogger<Dispatcher>.Instance));
		this.Services.AddSingleton(NullLogger<Blazorify.Flux.Components.FluxComponent>.Instance);
	}

	[Fact]
	public void Render_WhenSubscribed_ComponentReceivesInitialStateViaReplay() {
		var store = this.Services.GetRequiredService<IStore>();
		store.AddFeature<ComponentTestState>(new ComponentTestFeature());

		var cut = this.Render<TestSubscriberComponent>();

		Assert.Equal(0, cut.Instance.LastObservedCounter);
	}

	[Fact]
	public async Task Dispatch_AfterRender_ComponentRerendersWithNewState() {
		var store = this.Services.GetRequiredService<IStore>();
		var dispatcher = this.Services.GetRequiredService<IDispatcher>();
		store.AddFeature<ComponentTestState>(new ComponentTestFeature());

		var cut = this.Render<TestSubscriberComponent>();
		await cut.InvokeAsync(() =>
			dispatcher.Dispatch(new ComponentTestActions.Increment()));

		cut.WaitForAssertion(() => Assert.Equal(1, cut.Instance.LastObservedCounter));
	}

	[Fact]
	public async Task DisposeAsync_AfterSubscribe_RemovesSubscriberEntryFromStore() {
		var store = (Store)this.Services.GetRequiredService<IStore>();
		store.AddFeature<ComponentTestState>(new ComponentTestFeature());

		var cut = this.Render<TestSubscriberComponent>();
		Assert.True(store.HasSubscriberEntry(typeof(ComponentTestState)));

		await this.DisposeComponentsAsync();

		Assert.False(store.HasSubscriberEntry(typeof(ComponentTestState)));
	}

	[Fact]
	public async Task AsyncCallback_WhenUserCallbackThrows_DoesNotPropagate_StateHasChangedStillRuns() {
		var store = this.Services.GetRequiredService<IStore>();
		var dispatcher = this.Services.GetRequiredService<IDispatcher>();
		store.AddFeature<ComponentTestState>(new ComponentTestFeature());

		var cut = this.Render<AsyncSubscriberComponent>(p => p
			.Add(c => c.ThrowOnCallback, true));

		await cut.InvokeAsync(() =>
			dispatcher.Dispatch(new ComponentTestActions.Increment()));

		cut.WaitForAssertion(() => Assert.True(cut.RenderCount >= 2));

		await this.DisposeComponentsAsync();
		Assert.False(this.Renderer.UnhandledException.IsCompleted);
	}

	[Fact]
	public async Task Subscribe_WhenTwoSiblingsRender_BothObserveTheSameStateSlice() {
		var store = this.Services.GetRequiredService<IStore>();
		var dispatcher = this.Services.GetRequiredService<IDispatcher>();
		store.AddFeature<ComponentTestState>(new ComponentTestFeature());

		var cut1 = this.Render<SiblingSubscriberComponent>(p => p.Add(c => c.Label, "first"));
		var cut2 = this.Render<SiblingSubscriberComponent>(p => p.Add(c => c.Label, "second"));

		await cut1.InvokeAsync(() =>
			dispatcher.Dispatch(new ComponentTestActions.IncrementBy(3)));

		cut1.WaitForAssertion(() => Assert.Equal(3, cut1.Instance.LastObservedCounter));
		cut2.WaitForAssertion(() => Assert.Equal(3, cut2.Instance.LastObservedCounter));
	}

	/// <summary>
	/// Renders a cart held as entities, then adds, re-adds and removes lines through the dispatcher.
	/// </summary>
	/// <remarks>
	/// The shape of Website's cart page: each change shows in the markup, a line added again keeps its place
	/// and only its quantity moves, and lines appear in the order they were added, not by key.
	/// </remarks>
	[Fact]
	public async Task Dispatch_EntityChanges_RerendersLinesInInsertionOrder() {
		var store = this.Services.GetRequiredService<IStore>();
		var dispatcher = this.Services.GetRequiredService<IDispatcher>();
		store.AddFeature<CartState>(new CartFeature());

		var cut = this.Render<CartComponent>();
		Assert.Empty(cut.FindAll("li"));

		await cut.InvokeAsync(() => {
			dispatcher.Dispatch(new CartActions.AddLine(9));
			dispatcher.Dispatch(new CartActions.AddLine(2));
			dispatcher.Dispatch(new CartActions.AddLine(9));
		});
		cut.WaitForAssertion(() => Assert.Equal(["9 x2", "2 x1"], cut.FindAll("li").Select(li => li.TextContent)));

		await cut.InvokeAsync(() => dispatcher.Dispatch(new CartActions.RemoveLine(9)));
		cut.WaitForAssertion(() => Assert.Equal(["2 x1"], cut.FindAll("li").Select(li => li.TextContent)));
	}

	/// <summary>
	/// A component selects one number from its state; other parts of that state change, then the number does.
	/// It must render once, for the number. Without a selector, every subscriber re-rendered on any change to
	/// the state it subscribed to.
	/// </summary>
	[Fact]
	public async Task Dispatch_SelectedValueUnchanged_DoesNotRerender() {
		var store = this.Services.GetRequiredService<IStore>();
		var dispatcher = this.Services.GetRequiredService<IDispatcher>();
		store.AddFeature<ComponentTestState>(new ComponentTestFeature());

		var cut = this.Render<SelectedCounterComponent>();
		var rendersBefore = cut.RenderCount;

		await cut.InvokeAsync(() => {
			dispatcher.Dispatch(new ComponentTestActions.SetName("first"));
			dispatcher.Dispatch(new ComponentTestActions.SetName("second"));
			dispatcher.Dispatch(new ComponentTestActions.Increment());
		});

		cut.WaitForAssertion(() => Assert.Equal("1", cut.Find("[data-testid=counter]").TextContent));
		Assert.Equal(rendersBefore + 1, cut.RenderCount);
	}
}
