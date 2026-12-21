using System.Globalization;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;
using Blazorify.Flux.Tests.Unit.Fixtures;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Blazorify.Flux.Tests.Unit.Keyed;

public class KeyedFeatureTests {
	private static readonly TimeSpan almostIdle = TimeSpan.FromSeconds(59);
	private static readonly TimeSpan idle = TimeSpan.FromSeconds(60);

	// === Loading ===

	/// <summary>
	/// A page opens an order nobody has open. It must first be told the order is loading, never that there is
	/// none, and then be given it.
	/// </summary>
	[Fact]
	public void Use_FirstTime_ShowsLoadingThenTheValue() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);

		Assert.True(view.Last.Loading);
		Assert.Null(view.Last.Value);

		orders.WaitForLoad(1).Return("new");
		view.WaitUntilLoaded();

		Assert.Equal("new", view.Status);
		Assert.Equal(2, view.Shown.Count);
	}

	/// <summary>
	/// Sixty-four circuits open the same order at the same moment, twenty times over. The order must be read
	/// once each time, and all of them must get it.
	/// </summary>
	[Fact]
	public void Use_ManyCircuitsAtOnce_LoadsOnce() {
		for (var run = 0; run < 20; run++) {
			var orders = new KeyedOrders();
			var views = new OrderView[64];

			RunAtOnce(views.Length, index => views[index] = orders.Use(1));

			orders.WaitForLoad(1).Return("new");

			Assert.All(views, view => {
				Wait.Until(() => view.Status == "new", "every circuit to get the order");
			});
			Assert.Single(orders.Feature.Loads);
		}
	}

	/// <summary>
	/// A second page opens an order that has loaded already: it gets the value at once, from no second load.
	/// </summary>
	[Fact]
	public void Use_AlreadyLoaded_ShowsTheValueAtOnce() {
		var orders = new KeyedOrders();
		using var first = LoadOrder(orders, "new");
		using var second = orders.Use(1);

		Assert.Equal("new", Assert.Single(second.Shown).Value?.Status);
		Assert.False(second.Last.Loading);
		Assert.Single(orders.Feature.Loads);
	}

	/// <summary>
	/// Two orders are on screen. Each loads on its own, and a change to one does not call the other's page.
	/// </summary>
	[Fact]
	public void Use_TwoKeys_AreIndependent() {
		var orders = new KeyedOrders();
		using var first = LoadOrder(orders, "new");
		using var second = orders.Use(2);

		orders.WaitForLoad(2).Return("other");
		second.WaitUntilLoaded();
		var shownBefore = first.Shown.Count;

		orders.Dispatch(new ChangeOrder(2, "paid"));

		Assert.Equal("paid", second.Status);
		Assert.Equal("new", first.Status);
		Assert.Equal(shownBefore, first.Shown.Count);
	}

	/// <summary>
	/// The loader finds nothing: not loading, no failure, no value.
	/// </summary>
	[Fact]
	public void Load_ReturnsNothing_ShowsNoValue() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);

		orders.WaitForLoad(1).ReturnNothing();
		view.WaitUntilLoaded();

		Assert.Null(view.Last.Value);
		Assert.Null(view.Last.Failure);
	}

	/// <summary>
	/// The first visitor's request data and culture must not reach the loader: the entry is shared, and would
	/// be one visitor's version of it for everybody.
	/// </summary>
	[Fact]
	public void Load_DispatcherHasAmbientContext_DoesNotSeeIt() {
		var ambient = new AsyncLocal<String?>();
		var seen = "not called";
		var culture = "not called";
		var orders = new KeyedOrders(new OrdersFeature {
			Loader = _ => {
				seen = ambient.Value;
				culture = CultureInfo.CurrentCulture.Name;

				return Task.FromResult<Order?>(null);
			},
		});
		var cultureBefore = CultureInfo.CurrentCulture;

		try {
			ambient.Value = "first visitor";
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ro-MD");

			using var view = orders.Use(1);
			view.WaitUntilLoaded();
		} finally {
			CultureInfo.CurrentCulture = cultureBefore;
		}

		Assert.Null(seen);
		Assert.NotEqual("ro-MD", culture);
	}

	// === Changes ===

	/// <summary>
	/// An order is changed while nothing loads. The change shows, and nothing is read again.
	/// </summary>
	[Fact]
	public void Update_NoLoadRunning_ShowsTheChangeWithoutLoading() {
		var orders = new KeyedOrders();
		using var view = LoadOrder(orders, "new");

		orders.Dispatch(new ChangeOrder(1, "paid"));

		Assert.Equal("paid", view.Status);
		Assert.False(view.Last.Loading);
		Assert.Single(orders.Feature.Loads);
	}

	/// <summary>
	/// An order is being read again when a payment changes it. The payment shows at once, what the overtaken
	/// load read is never shown, and one more load brings what is saved now.
	/// </summary>
	[Theory]
	[MemberData(nameof(Changes))]
	public void Change_DuringLoad_ShowsAtOnceThenLoadsAgain(Object change) {
		var orders = new KeyedOrders();
		using var view = LoadOrder(orders, "new");

		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));
		var overtaken = orders.WaitForLoad(2);

		orders.Dispatch((IAction)change);

		Assert.Equal(change is RemoveOrder ? null : "paid", view.Status);
		Assert.True(view.Last.Loading);

		overtaken.Return("old");
		orders.WaitForLoad(3).Return("paid and packed");
		view.WaitUntilLoaded();

		Assert.Equal("paid and packed", view.Status);
		Assert.DoesNotContain("old", view.Statuses);
		Assert.Equal(3, orders.Feature.Loads.Count);
	}

	public static TheoryData<Object> Changes() {
		return new(new ChangeOrder(1, "paid"), new SetOrder(1, "paid"), new RemoveOrder(1));
	}

	/// <summary>
	/// Twenty changes from several threads arrive during one load. One load follows, not twenty.
	/// </summary>
	[Fact]
	public void Change_ManyDuringOneLoad_ShareOneFollowingLoad() {
		var orders = new KeyedOrders();
		using var view = LoadOrder(orders, "new");

		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));
		var overtaken = orders.WaitForLoad(2);

		RunAtOnce(20, index => orders.Dispatcher.Dispatch(new ChangeOrder(1, $"change {index}")));
		Wait.Until(() => view.Statuses.Count() == 21, "every change to show");
		Assert.Equal(2, orders.Feature.Loads.Count);

		overtaken.Return("old");
		orders.WaitForLoad(3).Return("final");
		view.WaitUntilLoaded();

		Assert.Equal("final", view.Status);
		Assert.Equal(3, orders.Feature.Loads.Count);
	}

	/// <summary>
	/// A webhook marks an order paid while the page is still loading it for the first time. There is no value
	/// to change yet, and what is being read may be from before the payment: it is dropped and read again.
	/// </summary>
	[Fact]
	public void Update_DuringFirstLoad_LoadsAgainWithoutShowingTheOldValue() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);
		var overtaken = orders.WaitForLoad(1);

		orders.Dispatch(new ChangeOrder(1, "paid"));
		overtaken.Return("new");
		orders.WaitForLoad(2).Return("paid");
		view.WaitUntilLoaded();

		Assert.Equal(["paid"], view.Statuses);
	}

	/// <summary>
	/// Reload pressed while a load runs: the running one may have read before whatever made someone reload.
	/// </summary>
	[Fact]
	public void Reload_DuringLoad_LoadsOnceMore() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);
		var first = orders.WaitForLoad(1);

		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));
		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));
		first.Return("old");
		orders.WaitForLoad(2).Return("current");
		view.WaitUntilLoaded();

		Assert.Equal(["current"], view.Statuses);
		Assert.Equal(2, orders.Feature.Loads.Count);
	}

	/// <summary>
	/// An effect puts an order in the store before any page asks for it. The page shows it without a load.
	/// </summary>
	[Fact]
	public void Set_NobodyUsesIt_IsShownWithoutLoading() {
		var orders = new KeyedOrders();

		orders.Dispatch(new SetOrder(1, "ready"));
		using var view = orders.Use(1);

		Assert.Equal("ready", view.Status);
		Assert.Empty(orders.Feature.Loads);
	}

	/// <summary>
	/// An action changes an order nobody has open. Nothing is loaded or kept for it.
	/// </summary>
	[Fact]
	public void Update_NobodyUsesIt_DoesNothing() {
		var orders = new KeyedOrders();

		orders.Dispatch(new ChangeOrder(1, "paid"));
		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));

		Assert.Empty(orders.Feature.Loads);
		Assert.Equal(0, orders.Feature.State.Count);
	}

	/// <summary>
	/// A reducer throws halfway. The entry stays as it was and later changes still work.
	/// </summary>
	[Fact]
	public void Update_Throws_LeavesTheEntryAlone() {
		var orders = new KeyedOrders();
		using var view = LoadOrder(orders, "new");

		orders.Dispatch(new BreakOrder(1));
		Assert.Equal("new", view.Status);

		orders.Dispatch(new ChangeOrder(1, "paid"));
		Assert.Equal("paid", view.Status);
	}

	/// <summary>
	/// A developer tests reducers by calling the feature directly, without a store.
	/// </summary>
	[Fact]
	public void Reduce_WithoutAStore_ChangesTheState() {
		var feature = new OrdersFeature();

		feature.Reduce(new SetOrder(1, "new"), _ => { });
		feature.Reduce(new ChangeOrder(1, "paid"), _ => { });

		Assert.Equal("paid", feature.State.Read(Key.For<Order>().ByID(1)).Value?.Status);
	}

	// === Failures ===

	/// <summary>
	/// The database is down: the page is told, the failure is logged, and trying again works.
	/// </summary>
	[Fact]
	public void Load_Throws_ShowsAndLogsTheFailureUntilReloaded() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);
		var failure = new InvalidOperationException("The database is down");

		orders.WaitForLoad(1).Fail(failure);
		view.WaitUntilLoaded();

		Assert.Same(failure, view.Last.Failure);
		Assert.Same(failure, Assert.Single(orders.Logger.Entries, entry => entry.Level == LogLevel.Error).Exception);

		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));
		Assert.True(view.Last.Loading);
		Assert.Null(view.Last.Failure);

		orders.WaitForLoad(2).Return("new");
		view.WaitUntilLoaded();
		Assert.Equal("new", view.Status);
	}

	/// <summary>
	/// Reading an order again fails. The page keeps the order it had, with the failure beside it.
	/// </summary>
	[Fact]
	public void Load_ThrowsOnReload_KeepsTheValue() {
		var orders = new KeyedOrders();
		using var view = LoadOrder(orders, "new");

		orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(1)));
		orders.WaitForLoad(2).Fail(new InvalidOperationException());
		view.WaitUntilLoaded();

		Assert.Equal("new", view.Status);
		Assert.NotNull(view.Last.Failure);
	}

	/// <summary>
	/// The next visitor of a failed order gets a new attempt, and is not shown the failure of the last one.
	/// </summary>
	[Fact]
	public void Use_FailedBefore_LoadsAgain() {
		var orders = new KeyedOrders();
		using var first = orders.Use(1);
		orders.WaitForLoad(1).Fail(new InvalidOperationException());
		first.WaitUntilLoaded();

		using var second = orders.Use(1);
		Assert.True(Assert.Single(second.Shown).Loading);

		orders.WaitForLoad(2).Return("new");
		second.WaitUntilLoaded();

		Assert.Equal("new", second.Status);
		Assert.Equal("new", first.Status);
	}

	/// <summary>
	/// The key has no user but the loader reads one, and so throws before it returns a task.
	/// </summary>
	[Fact]
	public void Load_ThrowsBeforeReturningATask_ShowsTheFailure() {
		var orders = new KeyedOrders(new OrdersFeature {
			Loader = key => Task.FromResult<Order?>(new Order(1, key.User<Guid>().ToString())),
		});
		using var view = orders.Use(1);

		view.WaitUntilLoaded();

		Assert.Contains("'User'", view.Last.Failure?.Message);
	}

	// === Keeping and dropping ===

	/// <summary>
	/// A page is prerendered and then starts for real, or a visitor goes back within the minute: the order is
	/// still there and is not read again. Coming back also ends the wait that had begun.
	/// </summary>
	[Fact]
	public void Use_BackWithinTheMinute_DoesNotLoadAgain() {
		var orders = new KeyedOrders();
		LoadOrder(orders, "new").Dispose();

		orders.Advance(almostIdle);
		using var back = orders.Use(1);
		Assert.Equal("new", back.Status);

		orders.Advance(idle);
		Assert.Equal(1, orders.Feature.State.Count);

		orders.Dispatch(new ChangeOrder(1, "paid"));
		Assert.Equal("paid", back.Status);
		Assert.Single(orders.Feature.Loads);
	}

	/// <summary>
	/// The minute ends just as a visitor comes back: the clock's action is already queued behind theirs when
	/// the wait is called off. It must not take the entry from under them.
	/// </summary>
	[Fact]
	public void Expire_QueuedBehindAReturn_KeepsTheEntry() {
		var key = Key.For<Order>().ByID(1);
		var left = new KeyedState<Order>().Enter(key).Leave(key);
		var expiry = Assert.Single(left.Work.OfType<KeyedWork<Order>.StartExpiry>());

		var state = left.Enter(key).Expire(key, expiry.IdleID);

		Assert.Equal(1, state.Count);
		Assert.Equal(0, left.Expire(key, expiry.IdleID).Count);
	}

	/// <summary>
	/// Everyone left a minute ago: the order is dropped, and the next visitor reads it again.
	/// </summary>
	[Fact]
	public void Leave_AMinutePasses_DropsTheEntry() {
		var orders = new KeyedOrders();
		LoadOrder(orders, "new").Dispose();

		orders.Advance(almostIdle);
		Assert.Equal(1, orders.Feature.State.Count);

		orders.Advance(idle - almostIdle);
		Assert.Equal(0, orders.Feature.State.Count);

		using var later = orders.Use(1);
		Assert.True(later.Last.Loading);
		orders.WaitForLoad(2);
	}

	/// <summary>
	/// Two pages show the order and one closes. The other still uses it, so no wait begins.
	/// </summary>
	[Fact]
	public void Leave_OthersStillUseIt_KeepsTheEntry() {
		var orders = new KeyedOrders();
		using var staying = LoadOrder(orders, "new");
		orders.Use(1).Dispose();

		orders.Advance(idle);

		Assert.Equal(1, orders.Feature.State.Count);
	}

	/// <summary>
	/// Leaving, coming back and leaving again counts the minute from the last time.
	/// </summary>
	[Fact]
	public void Leave_Twice_WaitsFromTheLastTime() {
		var orders = new KeyedOrders();
		LoadOrder(orders, "new").Dispose();
		orders.Advance(almostIdle);
		orders.Use(1).Dispose();

		orders.Advance(almostIdle);
		Assert.Equal(1, orders.Feature.State.Count);

		orders.Advance(idle - almostIdle);
		Assert.Equal(0, orders.Feature.State.Count);
	}

	/// <summary>
	/// A slow load is still running when its entry is dropped. The loader is told to stop, and a result that
	/// comes anyway brings nothing back.
	/// </summary>
	[Fact]
	public void Leave_StillLoadingAfterAMinute_CancelsTheLoad() {
		var orders = new KeyedOrders();
		orders.Use(1).Dispose();
		var load = orders.WaitForLoad(1);
		Assert.False(load.CancellationToken.IsCancellationRequested);

		orders.Advance(idle);
		Wait.Until(() => load.CancellationToken.IsCancellationRequested, "the load to be cancelled");

		using var later = orders.Use(1);
		load.Return("too late");
		orders.WaitForLoad(2).Return("new");
		later.WaitUntilLoaded();

		Assert.Equal(["new"], later.Statuses);
	}

	/// <summary>
	/// A list of countries, the same for everyone, stays for good once it has loaded.
	/// </summary>
	[Fact]
	public void Leave_KeepAlways_KeepsTheEntry() {
		var orders = new KeyedOrders(new KeptOrdersFeature());
		LoadOrder(orders, "new").Dispose();

		orders.Advance(TimeSpan.FromDays(1));
		using var later = orders.Use(1);

		Assert.Equal("new", later.Status);
		Assert.Single(orders.Feature.Loads);
	}

	/// <summary>
	/// A reducer removes an order nobody is looking at: gone at once, under either policy.
	/// </summary>
	[Fact]
	public void Remove_NobodyUsesIt_DropsTheEntry() {
		var orders = new KeyedOrders(new KeptOrdersFeature());
		LoadOrder(orders, "new").Dispose();

		orders.Dispatch(new RemoveOrder(1));

		Assert.Equal(0, orders.Feature.State.Count);
	}

	/// <summary>
	/// An order put in the store that nobody ever opens is dropped like any other.
	/// </summary>
	[Fact]
	public void Set_NobodyEverUsesIt_DropsTheEntry() {
		var orders = new KeyedOrders();
		orders.Dispatch(new SetOrder(1, "ready"));

		orders.Advance(idle);

		Assert.Equal(0, orders.Feature.State.Count);
	}

	/// <summary>
	/// Circuits open and close the same few orders while webhooks change and reload them, all at once. In the
	/// end every open page shows what is saved, and when all have left nothing is kept.
	/// </summary>
	[Fact]
	public void Use_CircuitsAndChangesAtOnce_EndsConsistent() {
		var saved = 0;
		var orders = new KeyedOrders(new OrdersFeature {
			Loader = async key => {
				var status = Volatile.Read(ref saved).ToString();
				await Task.Yield();

				return new Order(key.ID<Int32>(), status);
			},
		});
		var staying = Enumerable.Range(0, 4).Select(orderID => orders.Use(orderID)).ToArray();

		RunAtOnce(12, worker => {
			for (var step = 0; step < 300; step++) {
				var orderID = (worker + step) % 4;

				if (worker % 3 == 0) {
					var status = Interlocked.Increment(ref saved).ToString();
					orders.Dispatcher.Dispatch(new ChangeOrder(orderID, status));
				} else if (worker % 3 == 1) {
					orders.Dispatcher.Dispatch(new Reload<Order>(Key.For<Order>().ByID(orderID)));
				} else {
					orders.Use(orderID).Dispose();
				}
			}
		});

		foreach (var orderID in Enumerable.Range(0, 4)) {
			orders.Dispatch(new Reload<Order>(Key.For<Order>().ByID(orderID)));
		}

		Assert.All(staying, view => {
			Wait.Until(() => !view.Last.Loading && view.Status == saved.ToString(), "every open page to show what is saved");
			view.Dispose();
		});

		orders.Advance(idle);
		Assert.Equal(0, orders.Feature.State.Count);
	}

	// === Moving to another key ===

	/// <summary>
	/// A page goes from order 1 to order 2: it uses the second, no longer hears of the first, and lets it go.
	/// </summary>
	[Fact]
	public void Refresh_KeyChanged_MovesToTheOtherEntry() {
		var orders = new KeyedOrders();
		var orderID = 1;
		using var view = orders.Use(key => key.ByID(orderID));
		orders.WaitForLoad(1).Return("first");
		view.WaitUntilLoaded();

		orderID = 2;
		view.Refresh();
		Assert.True(view.Last.Loading);
		Assert.Null(view.Last.Value);

		orders.WaitForLoad(2).Return("second");
		view.WaitUntilLoaded();
		orders.Dispatch(new ChangeOrder(1, "changed"));
		Assert.Equal("second", view.Status);

		orders.Advance(idle);
		Assert.Equal(1, orders.Feature.State.Count);
	}

	/// <summary>
	/// The page is rendered again for the same order: nothing is released, loaded or delivered.
	/// </summary>
	[Fact]
	public void Refresh_SameKey_DoesNothing() {
		var orders = new KeyedOrders();
		using var view = LoadOrder(orders, "new");
		var shownBefore = view.Shown.Count;

		view.Refresh();

		Assert.Equal(shownBefore, view.Shown.Count);
		Assert.Single(orders.Feature.Loads);
	}

	/// <summary>
	/// The visitor signs out and the page has no key any more. The order must not stay on screen.
	/// </summary>
	[Fact]
	public void Refresh_KeyGone_TakesTheValueAway() {
		var orders = new KeyedOrders();
		var signedIn = true;
		using var view = orders.Use(key => signedIn ? key.ByID(1) : null);
		orders.WaitForLoad(1).Return("new");
		view.WaitUntilLoaded();

		signedIn = false;
		view.Refresh();

		Assert.Null(view.Last.Value);
		orders.Advance(idle);
		Assert.Equal(0, orders.Feature.State.Count);
	}

	// === Warnings ===

	/// <summary>
	/// The page builds its key without the user and the webhook with one. The webhook's change can never reach
	/// the page, so the log says so, once.
	/// </summary>
	[Fact]
	public void Use_WithAndWithoutAUser_WarnsOnce() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);
		Assert.Empty(orders.Logger.Entries);

		orders.Dispatch(new MarkOrderOfUser(Guid.NewGuid(), 1));
		orders.Dispatch(new MarkOrderOfUser(Guid.NewGuid(), 1));

		var (level, _, message) = Assert.Single(orders.Logger.Entries);
		Assert.Equal(LogLevel.Warning, level);
		Assert.Contains("user", message);
	}

	/// <summary>
	/// One caller gives the ID as an Int32 and another as an Int64: 1 and 1L look the same and are two keys.
	/// </summary>
	[Fact]
	public void Use_PartInAnotherType_WarnsOnce() {
		var orders = new KeyedOrders();
		using var view = orders.Use(1);

		orders.Use(key => key.ByID(1L)).Dispose();
		orders.Use(key => key.ByID(2L)).Dispose();

		var (level, _, message) = Assert.Single(orders.Logger.Entries, entry => entry.Level == LogLevel.Warning);
		Assert.Equal(LogLevel.Warning, level);
		Assert.Contains("System.Int32", message);
		Assert.Contains("System.Int64", message);
	}

	/// <summary>
	/// A second feature holds the same type of entry. It cannot be used, and that is an error in the log
	/// rather than something to find out later.
	/// </summary>
	[Fact]
	public void AddFeature_SecondCollectionOfAType_LogsAnError() {
		var orders = new KeyedOrders();

		orders.Store.AddFeature(new KeptOrdersFeature());

		var (level, _, message) = Assert.Single(orders.Logger.Entries);
		Assert.Equal(LogLevel.Error, level);
		Assert.Contains(nameof(KeptOrdersFeature), message);
		Assert.Same(orders.Feature, orders.Store.GetFeature<KeyedState<Order>>());
	}

	private static OrderView LoadOrder(KeyedOrders orders, String status) {
		var view = orders.Use(1);
		orders.WaitForLoad(1).Return(status);
		view.WaitUntilLoaded();

		return view;
	}

	private static void RunAtOnce(Int32 count, Action<Int32> run) {
		using var start = new Barrier(count);

		var threads = Enumerable.Range(0, count).Select(index => new Thread(() => {
			start.SignalAndWait();
			run(index);
		})).ToArray();

		foreach (var thread in threads) {
			thread.Start();
		}

		foreach (var thread in threads) {
			thread.Join();
		}
	}
}
