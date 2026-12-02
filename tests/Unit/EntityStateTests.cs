using Blazorify.Flux.Core;
using Blazorify.Flux.Entities;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Tests.Unit.Fixtures;
using Xunit;

namespace Blazorify.Flux.Tests.Unit;

public class EntityStateTests {
	private sealed record Item(Int32 ProductID, Int32 Quantity = 1);

	private sealed record Cart(Guid SessionID) {
		public EntityState<Item, Int32> Items { get; init; } = new([], item => item.ProductID);
	}

	private sealed record CartsState {
		public EntityState<Cart, Guid> Carts { get; init; } = new([], cart => cart.SessionID);
	}

	private sealed record AddToCart(Guid SessionID, Item Item) : IAction;

	private sealed record RemoveFromCart(Guid SessionID, Int32 ProductID) : IAction;

	private sealed class CartsFeature : Feature<CartsState> {
		protected override void ConfigureReducers(ReducerBuilder builder) {
			builder.On<AddToCart>((state, action) => {
				return state with {
					Carts = state.Carts.UpsertOne(action.SessionID, id => new Cart(id), cart => cart with {
						Items = cart.Items.UpsertOne(action.Item),
					}),
				};
			});

			builder.On<RemoveFromCart>((state, action) => {
				return state with {
					Carts = state.Carts.UpdateOne(action.SessionID, cart => cart with {
						Items = cart.Items.RemoveOne(action.ProductID),
					}),
				};
			});
		}

		protected override void ConfigureEffects(EffectBuilder builder) {
		}
	}

	private static EntityState<Item, Int32> Of(params Item[] items) {
		return new EntityState<Item, Int32>(items, item => item.ProductID);
	}

	/// <summary>
	/// Every method that changes a collection, with what it must leave behind when applied to products 1 and 2.
	/// </summary>
	public static TheoryData<String, Int32[]> Changes() {
		return new TheoryData<String, Int32[]> {
			{ "SetOne", [1, 2, 3] },
			{ "SetMany", [1, 2, 3] },
			{ "SetAll", [3] },
			{ "AddOne", [1, 2, 3] },
			{ "AddMany", [1, 2, 3] },
			{ "UpdateOne", [1, 2] },
			{ "UpdateOneWithFunction", [1, 2] },
			{ "UpdateMany", [1, 2] },
			{ "UpsertOne", [1, 2, 3] },
			{ "UpsertOneWithFunction", [1, 2, 3] },
			{ "UpsertMany", [1, 2, 3] },
			{ "RemoveOneByEntity", [2] },
			{ "RemoveOneByKey", [2] },
			{ "RemoveManyByEntity", [2] },
			{ "RemoveManyByKey", [2] },
			{ "RemoveAll", [] },
		};
	}

	private static EntityState<Item, Int32> Change(EntityState<Item, Int32> state, String method) {
		return method switch {
			"SetOne" => state.SetOne(new Item(3)),
			"SetMany" => state.SetMany([new Item(3)]),
			"SetAll" => state.SetAll([new Item(3)]),
			"AddOne" => state.AddOne(new Item(3)),
			"AddMany" => state.AddMany([new Item(3)]),
			"UpdateOne" => state.UpdateOne(new Item(1, 9)),
			"UpdateOneWithFunction" => state.UpdateOne(1, item => item with { Quantity = 9 }),
			"UpdateMany" => state.UpdateMany([new Item(1, 9)]),
			"UpsertOne" => state.UpsertOne(new Item(3)),
			"UpsertOneWithFunction" => state.UpsertOne(3, id => new Item(id), item => item),
			"UpsertMany" => state.UpsertMany([new Item(3)]),
			"RemoveOneByEntity" => state.RemoveOne(new Item(1)),
			"RemoveOneByKey" => state.RemoveOne(1),
			"RemoveManyByEntity" => state.RemoveMany([new Item(1)]),
			"RemoveManyByKey" => state.RemoveMany([1]),
			"RemoveAll" => state.RemoveAll(),
			_ => throw new ArgumentOutOfRangeException(nameof(method)),
		};
	}

	/// <summary>
	/// Applies each change and looks at both the collection it started from and the one it returned.
	/// </summary>
	/// <remarks>
	/// Flux compares the old and new state by reference. The collection used to change itself and return the
	/// same instance, so a reducer that added to a cart notified nobody.
	/// </remarks>
	[Theory]
	[MemberData(nameof(Changes))]
	public void Change_ReturnsNewCollectionAndLeavesOriginal(String method, Int32[] expected) {
		var original = Of(new Item(1), new Item(2));

		var changed = Change(original, method);

		Assert.NotSame(original, changed);
		Assert.Equal(expected, changed.Select(item => item.ProductID));
		Assert.Equal([new Item(1), new Item(2)], original);
	}

	/// <summary>
	/// Applies each change again to a collection that already reflects it.
	/// </summary>
	/// <remarks>
	/// A new instance with nothing changed would re-render every component that shows the cart.
	/// </remarks>
	[Theory]
	[MemberData(nameof(Changes))]
	public void Change_WhenNothingChanges_ReturnsSameInstance(String method, Int32[] _) {
		var changed = Change(Of(new Item(1), new Item(2)), method);

		Assert.Same(changed, Change(changed, method));
	}

	/// <summary>
	/// Updates and removes a product that is not in the collection.
	/// </summary>
	/// <remarks>
	/// A second tab may already have removed the product from the cart.
	/// </remarks>
	[Fact]
	public void UpdateAndRemove_WhenKeyMissing_ReturnSameInstance() {
		var state = Of(new Item(1));

		Assert.Same(state, state.UpdateOne(new Item(2)));
		Assert.Same(state, state.UpdateOne(2, item => item with { Quantity = 9 }));
		Assert.Same(state, state.UpdateMany([new Item(2)]));
		Assert.Same(state, state.RemoveOne(2));
		Assert.Same(state, state.RemoveMany([2, 3]));
	}

	/// <summary>
	/// Sets an entity, then adds and removes the same key.
	/// </summary>
	/// <remarks>
	/// SetOne used to leave the key unrecorded: adding it again threw and removing it did nothing.
	/// </remarks>
	[Fact]
	public void SetOne_ThenAddAndRemoveSameKey_BehavesAsPresent() {
		var state = Of().SetOne(new Item(1));

		Assert.Same(state, state.AddOne(new Item(1, 9)));
		Assert.Empty(state.RemoveOne(1));
	}

	/// <summary>
	/// Reads present and missing products by key.
	/// </summary>
	/// <remarks>
	/// The collection had no way to read what it held.
	/// </remarks>
	[Fact]
	public void Read_ByKey_FindsOnlyPresentEntities() {
		var state = Of(new Item(1, 5));

		Assert.Equal(new Item(1, 5), state.Get(1));
		Assert.Null(state.Get(2));
		Assert.True(state.TryGet(1, out var found));
		Assert.Equal(new Item(1, 5), found);
		Assert.False(state.TryGet(2, out var missing));
		Assert.Null(missing);
		Assert.True(state.Contains(1));
		Assert.False(state.Contains(2));
		Assert.Single(state);
		Assert.Equal(1, state.Count);
	}

	/// <summary>
	/// Loops over products added out of key order, then replaced, removed and added again.
	/// </summary>
	/// <remarks>
	/// Cart lines must not jump around when a quantity changes; a line added again goes to the end.
	/// </remarks>
	[Fact]
	public void Enumerate_AfterChanges_KeepsInsertionOrder() {
		var state = Of(new Item(90), new Item(5), new Item(40));

		Assert.Equal([90, 5, 40], state.Select(item => item.ProductID));
		Assert.Equal([90, 5, 40], state.SetOne(new Item(90, 9)).Select(item => item.ProductID));
		Assert.Equal([5, 40, 90], state.RemoveOne(90).AddOne(new Item(90)).Select(item => item.ProductID));
	}

	/// <summary>
	/// Raises a quantity without fetching the item first.
	/// </summary>
	/// <remarks>
	/// The plus button on a cart line.
	/// </remarks>
	[Fact]
	public void UpdateOne_WithFunction_ReceivesCurrentEntity() {
		var state = Of(new Item(1, 2)).UpdateOne(1, item => item with { Quantity = item.Quantity + 1 });

		Assert.Equal(new Item(1, 3), state.Get(1));
	}

	/// <summary>
	/// Upserts with a function, with the product missing and then present.
	/// </summary>
	/// <remarks>
	/// The first product put in a session's cart has to create the cart, and the change applies to it at once.
	/// </remarks>
	[Fact]
	public void UpsertOne_WithFunction_CreatesOnlyWhenMissing() {
		var created = 0;
		Item Create(Int32 id) {
			created++;

			return new Item(id, 0);
		}

		var state = Of().UpsertOne(1, Create, item => item with { Quantity = item.Quantity + 1 });
		Assert.Equal(new Item(1, 1), state.Get(1));

		state = state.UpsertOne(1, Create, item => item with { Quantity = item.Quantity + 1 });
		Assert.Equal(new Item(1, 2), state.Get(1));
		Assert.Equal(1, created);
	}

	/// <summary>
	/// Returns an entity with another key from an update and from an upsert.
	/// </summary>
	/// <remarks>
	/// Stored under the old key, it could be found by one key and removed by another.
	/// </remarks>
	[Fact]
	public void UpdateAndUpsert_WhenFunctionChangesKey_Throw() {
		var state = Of(new Item(1));

		Assert.Throws<InvalidOperationException>(() => {
			state.UpdateOne(1, item => item with { ProductID = 2 });
		});
		Assert.Throws<InvalidOperationException>(() => {
			state.UpsertOne(3, id => new Item(id + 1), item => item);
		});
	}

	/// <summary>
	/// Passes the same key twice in one call.
	/// </summary>
	/// <remarks>
	/// A joined query returns the same product twice; Add keeps the first, Set, Upsert and the constructor
	/// keep the last.
	/// </remarks>
	[Fact]
	public void Many_WithDuplicateKeys_AddKeepsFirstAndSetKeepsLast() {
		Item[] items = [new Item(1, 1), new Item(1, 2)];

		Assert.Equal([new Item(1, 2)], Of(items));
		Assert.Equal([new Item(1, 1)], Of().AddMany(items));
		Assert.Equal([new Item(1, 2)], Of().SetMany(items));
		Assert.Equal([new Item(1, 2)], Of().UpsertMany(items));
		Assert.Equal([new Item(1, 2)], Of(new Item(5)).SetAll(items));
	}

	/// <summary>
	/// Passes null to each method that takes an argument that can be null.
	/// </summary>
	/// <remarks>
	/// The fault is named at the reducer that made it rather than inside the collection.
	/// </remarks>
	[Fact]
	public void Methods_WithNullArgument_ThrowArgumentNull() {
		var state = Of(new Item(1));
		(String Parameter, Action Invoke)[] calls = [
			("initialEntities", () => { _ = new EntityState<Item, Int32>(null!, item => item.ProductID); }),
			("keySelector", () => { _ = new EntityState<Item, Int32>([], null!); }),
			("entity", () => { state.SetOne(null!); }),
			("entities", () => { state.SetMany(null!); }),
			("entities", () => { state.SetAll(null!); }),
			("entity", () => { state.AddOne(null!); }),
			("entities", () => { state.AddMany(null!); }),
			("entity", () => { state.UpdateOne(null!); }),
			("update", () => { state.UpdateOne(1, null!); }),
			("entities", () => { state.UpdateMany(null!); }),
			("entity", () => { state.UpsertOne(null!); }),
			("create", () => { state.UpsertOne(1, null!, item => item); }),
			("update", () => { state.UpsertOne(1, id => new Item(id), null!); }),
			("entities", () => { state.UpsertMany(null!); }),
			("entity", () => { state.RemoveOne((Item)null!); }),
			("entities", () => { state.RemoveMany((IEnumerable<Item>)null!); }),
			("keys", () => { state.RemoveMany((IEnumerable<Int32>)null!); }),
		];

		Assert.All(calls, call => {
			Assert.Throws<ArgumentNullException>(call.Parameter, call.Invoke);
		});
	}

	/// <summary>
	/// Fills and empties two sessions' carts through a real store and dispatcher.
	/// </summary>
	/// <remarks>
	/// The case the collection is for: one notification for each real change, none for a change of nothing,
	/// and another session's cart untouched.
	/// </remarks>
	[Fact]
	public void Dispatch_CartsBySession_NotifiesOnlyOnRealChanges() {
		SynchronizationContext.SetSynchronizationContext(null);
		TestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature(new CartsFeature());

		var seen = new List<CartsState>();
		using var subscription = store.Subscribe<CartsState>(seen.Add);
		var mine = Guid.NewGuid();
		var other = Guid.NewGuid();

		dispatcher.Dispatch(new AddToCart(mine, new Item(1)));
		dispatcher.Dispatch(new AddToCart(other, new Item(7)));
		dispatcher.Dispatch(new AddToCart(mine, new Item(2)));
		Assert.Equal(4, seen.Count);

		dispatcher.Dispatch(new RemoveFromCart(mine, 99));
		dispatcher.Dispatch(new RemoveFromCart(Guid.NewGuid(), 1));
		dispatcher.Dispatch(new AddToCart(mine, new Item(2)));
		Assert.Equal(4, seen.Count);

		dispatcher.Dispatch(new RemoveFromCart(mine, 1));
		Assert.Equal(5, seen.Count);
		Assert.Equal([new Item(2)], seen[^1].Carts.Get(mine)!.Items);
		Assert.Equal([new Item(7)], seen[^1].Carts.Get(other)!.Items);
		Assert.Empty(seen[0].Carts);
	}

	/// <summary>
	/// Subscribes to one session's cart through a selector, then changes other carts and that one.
	/// </summary>
	/// <remarks>
	/// The store is shared by every visitor, so a page selecting its own cart must not hear about anyone
	/// else's. It holds because a change leaves every other cart the same instance.
	/// </remarks>
	[Fact]
	public void Subscribe_SelectorOnOneCart_NotifiesOnlyWhenThatCartChanges() {
		SynchronizationContext.SetSynchronizationContext(null);
		TestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature(new CartsFeature());
		var mine = Guid.NewGuid();
		var other = Guid.NewGuid();
		dispatcher.Dispatch(new AddToCart(mine, new Item(1)));

		var seen = new List<Cart?>();
		var selector = store.Select<CartsState, Cart?>(state => {
			return state.Carts.Get(mine);
		});
		using var subscription = store.Subscribe(selector, seen.Add);

		dispatcher.Dispatch(new AddToCart(other, new Item(7)));
		dispatcher.Dispatch(new AddToCart(other, new Item(8)));
		dispatcher.Dispatch(new RemoveFromCart(other, 7));
		Assert.Single(seen);

		dispatcher.Dispatch(new AddToCart(mine, new Item(2)));
		Assert.Equal(2, seen.Count);
		Assert.Equal([new Item(1), new Item(2)], seen[^1]!.Items);
	}

	/// <summary>
	/// Adds 500 different items to one cart from many threads at once.
	/// </summary>
	/// <remarks>
	/// Every visitor dispatches into the same store, so two reducers building on the same cart must never
	/// lose one another's change.
	/// </remarks>
	[Fact]
	public void Dispatch_FromManyThreads_KeepsEveryChange() {
		SynchronizationContext.SetSynchronizationContext(null);
		TestServices.BuildWithStore(out var store, out var dispatcher);
		store.AddFeature(new CartsFeature());
		var shared = Guid.NewGuid();

		Parallel.For(0, 500, new ParallelOptions { MaxDegreeOfParallelism = 8 }, productID => {
			dispatcher.Dispatch(new AddToCart(shared, new Item(productID)));
		});

		var latest = default(CartsState);
		using (store.Subscribe<CartsState>(state => { latest = state; })) {
		}
		var items = latest!.Carts.Get(shared)!.Items;
		Assert.Equal(500, items.Count);
		Assert.All(Enumerable.Range(0, 500), productID => Assert.True(items.Contains(productID)));
	}
}
