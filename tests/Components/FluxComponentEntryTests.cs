using Blazorify.Flux.Components;
using Blazorify.Flux.Core;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;
using Blazorify.Flux.Options;
using Blazorify.Flux.Tests.Components.Fixtures;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Blazorify.Flux.Tests.Components;

public class FluxComponentEntryTests : BunitContext {
	private static readonly Guid userID = Guid.NewGuid();

	private readonly FakeTimeProvider clock = new();
	private readonly OrdersFeature orders = new();

	public FluxComponentEntryTests() {
		this.Services.AddSingleton<TimeProvider>(this.clock);
		this.Services.AddSingleton<IStore>(sp => new Store(
			Microsoft.Extensions.Options.Options.Create(new BlazorifyFluxOptions()),
			sp,
			NullLogger<Store>.Instance));
		this.Services.AddSingleton<IDispatcher>(sp => new Dispatcher(
			sp.GetRequiredService<IStore>(),
			NullLogger<Dispatcher>.Instance));
		this.Services.AddSingleton(NullLogger<FluxComponent>.Instance);
	}

	private IStore Store => this.Services.GetRequiredService<IStore>();

	private IDispatcher Dispatcher => this.Services.GetRequiredService<IDispatcher>();

	/// <summary>
	/// The order page of a signed-in user: loading, then the order, then a payment from elsewhere.
	/// </summary>
	[Fact]
	public void Subscribe_Entry_ShowsLoadingThenTheValueThenAChange() {
		this.Store.AddFeature(this.orders);
		var page = this.RenderOrder(1);
		Assert.Equal("loading", page.Find("p").TextContent);

		this.orders.Return(1, "new");
		page.WaitForAssertion(() => Assert.Equal("order 1 new", page.Find("p").TextContent));

		this.Dispatcher.Dispatch(new OrderPaid(userID, 1));
		page.WaitForAssertion(() => Assert.Equal("order 1 paid", page.Find("p").TextContent));
		Assert.Equal((userID, 1), Assert.Single(this.orders.Loads));
	}

	/// <summary>
	/// The visitor goes from /orders/1 to /orders/2, and Blazor keeps the page. It must show the second order,
	/// and at no render the first order under the second's number.
	/// </summary>
	[Fact]
	public void SetParameters_AnotherOrder_MovesWithoutShowingTheOldOne() {
		this.Store.AddFeature(this.orders);
		var page = this.Render<OrderHostComponent>(p => p.Add(c => c.OrderID, 1).Add(c => c.UserID, userID));
		this.orders.Return(1, "new");
		page.WaitForAssertion(() => Assert.Equal("order 1 new", page.Find("p").TextContent));

		page.Render(p => p.Add(c => c.OrderID, 2));
		page.WaitForAssertion(() => Assert.Equal("loading", page.Find("p").TextContent));

		this.orders.Return(2, "new");
		page.WaitForAssertion(() => Assert.Equal("order 2 new", page.Find("p").TextContent));

		this.Dispatcher.Dispatch(new OrderPaid(userID, 1));
		this.Dispatcher.Dispatch(new OrderPaid(userID, 2));
		page.WaitForAssertion(() => Assert.Equal("order 2 paid", page.Find("p").TextContent));

		Assert.DoesNotContain(page.FindComponent<OrderComponent>().Instance.Rendered, rendered => rendered.StartsWith("2: order 1"));
	}

	/// <summary>
	/// Who is signed in is known only after the first render. Until then nothing loads; then the order does.
	/// </summary>
	[Fact]
	public async Task Subscribe_KeyKnownLater_LoadsOnceItIs() {
		this.Store.AddFeature(this.orders);
		var user = new TaskCompletionSource<Guid?>();
		var page = this.Render<OrderComponent>(p => p.Add(c => c.OrderID, 1).Add(c => c.User, user.Task));
		Assert.Equal("nothing yet", page.Find("p").TextContent);
		Assert.Empty(this.orders.Loads);

		await page.InvokeAsync(() => user.SetResult(userID));
		this.orders.Return(1, "new");

		page.WaitForAssertion(() => Assert.Equal("order 1 new", page.Find("p").TextContent));
	}

	/// <summary>
	/// The page closes and the minute passes: the entry is dropped, so the page had let it go.
	/// </summary>
	[Fact]
	public async Task DisposeAsync_AfterSubscribe_ReleasesTheEntry() {
		this.Store.AddFeature(this.orders);
		var page = this.RenderOrder(1);
		this.orders.Return(1, "new");
		page.WaitForAssertion(() => Assert.Equal("order 1 new", page.Find("p").TextContent));

		// bUnit does not dispose a component that is still rendering, so the render ends first.
		await page.InvokeAsync(() => { });
		await this.DisposeComponentsAsync();
		Assert.False(((Store)this.Store).HasSubscriberEntry(typeof(KeyedState<Order>)));

		// The thread that brought the order may still be the one to apply the release, so the wait may not have
		// begun at the first try.
		Assert.True(SpinWait.SpinUntil(() => {
			this.clock.Advance(TimeSpan.FromMinutes(1));

			return this.orders.State.Count == 0;
		}, TimeSpan.FromSeconds(10)));
	}

	/// <summary>
	/// The visitor leaves while the page still waits to learn who they are. The page then subscribes although
	/// it is gone; nothing would ever release that entry.
	/// </summary>
	[Fact]
	public async Task Subscribe_AfterDispose_UsesNothing() {
		this.Store.AddFeature(this.orders);
		var wait = new TaskCompletionSource();
		var page = this.Render<LateSubscriberComponent>(p => p.Add(c => c.Wait, wait.Task));
		var instance = page.Instance;

		await this.DisposeComponentsAsync();
		wait.SetResult();
		SpinWait.SpinUntil(() => instance.Subscribed, TimeSpan.FromSeconds(10));

		Assert.True(instance.Subscribed);
		Assert.Equal(0, this.orders.State.Count);
	}

	/// <summary>
	/// The database is down: the page can say so.
	/// </summary>
	[Fact]
	public void Subscribe_LoaderThrows_ShowsTheFailure() {
		this.Store.AddFeature(this.orders);
		var page = this.RenderOrder(1);

		this.orders.Fail(1);

		page.WaitForAssertion(() => Assert.Equal("failed", page.Find("p").TextContent));
	}

	/// <summary>
	/// Nobody declared a collection of orders. The page is told, instead of loading forever.
	/// </summary>
	[Fact]
	public void Subscribe_NoCollection_ShowsAFailure() {
		var page = this.RenderOrder(1);

		Assert.Equal("failed", page.Find("p").TextContent);
	}

	private IRenderedComponent<OrderComponent> RenderOrder(Int32 orderID) {
		return this.Render<OrderComponent>(p => p.Add(c => c.OrderID, orderID).Add(c => c.User, Task.FromResult<Guid?>(userID)));
	}
}
