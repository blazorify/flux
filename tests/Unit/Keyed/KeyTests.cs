using Blazorify.Flux.Keyed;
using Xunit;

namespace Blazorify.Flux.Tests.Unit.Keyed;

public class KeyTests {
	private static readonly Guid userID = Guid.NewGuid();

	/// <summary>
	/// A page builds the user first and a webhook the order first; both must reach the same entry, or the
	/// webhook's change never shows on the page.
	/// </summary>
	[Fact]
	public void Equals_SamePartsInAnotherOrder_IsEqual() {
		var page = Key.For<Order>().ByUser(userID).ByID(1);
		var webhook = Key.For<Order>().ByID(1).ByUser(userID);

		Assert.Equal(page, webhook);
		Assert.Equal(page.GetHashCode(), webhook.GetHashCode());
	}

	/// <summary>
	/// A part is found by its name however it is cased, so "year" and "Year" are not two entries.
	/// </summary>
	[Fact]
	public void Equals_NameInAnotherCase_IsEqual() {
		var lower = Key.For<Order>().By("year", 2026);
		var upper = Key.For<Order>().By("Year", 2026);

		Assert.Equal(lower, upper);
		Assert.Equal(lower.GetHashCode(), upper.GetHashCode());
	}

	/// <summary>
	/// Keys that differ in a value, a part, the type of a value, or which part holds which value.
	/// </summary>
	[Fact]
	public void Equals_DifferentParts_IsNotEqual() {
		var key = Key.For<Order>().ByUser(1).ByID(2);

		Assert.NotEqual(key, Key.For<Order>().ByUser(1).ByID(3));
		Assert.NotEqual(key, Key.For<Order>().ByID(2));
		Assert.NotEqual(key, Key.For<Order>().ByUser(1).ByID(2L));
		Assert.NotEqual(key, Key.For<Order>().ByUser(2).ByID(1));
		Assert.NotEqual(key, Key.For<Order>().ByUser(1).By("Year", 2));
	}

	/// <summary>
	/// User 1's order 1 and user 1's invoice 1 are two entries.
	/// </summary>
	[Fact]
	public void Equals_AnotherEntryType_IsNotEqual() {
		Assert.False(Key.For<Order>().ByUser(1).ByID(1).Equals((Object)Key.For<Invoice>().ByUser(1).ByID(1)));
	}

	/// <summary>
	/// The loader reads the parts back in the types they were given in.
	/// </summary>
	[Fact]
	public void Get_PartsGiven_ReturnsThem() {
		var key = Key.For<Order>().ByUser(userID).ByID("A-1").By("Day", DayOfWeek.Friday);

		Assert.Equal(userID, key.User<Guid>());
		Assert.Equal("A-1", key.ID<String>());
		Assert.Equal(DayOfWeek.Friday, key.Get<DayOfWeek>("day"));
	}

	/// <summary>
	/// A loader that expects a user reads a key built without one; the message names the part but no values,
	/// since it is logged.
	/// </summary>
	[Fact]
	public void User_MissingFromKey_ThrowsNamingThePart() {
		var exception = Assert.Throws<InvalidOperationException>(() => Key.For<Order>().ByID("private@example.com").User<Guid>());

		Assert.Contains("'User'", exception.Message);
		Assert.DoesNotContain("private@example.com", exception.Message);
	}

	/// <summary>
	/// The key was built with a number and the loader reads a longer number.
	/// </summary>
	[Fact]
	public void ID_AnotherType_Throws() {
		var exception = Assert.Throws<InvalidOperationException>(() => Key.For<Order>().ByID(1).ID<Int64>());

		Assert.Contains("System.Int32", exception.Message);
	}

	/// <summary>
	/// A visitor who is not signed in has no user ID. A key that took the null would be shared by all of them.
	/// </summary>
	[Fact]
	public void ByUser_Null_Throws() {
		Assert.Throws<ArgumentNullException>(() => Key.For<Order>().ByUser<String>(null!));
	}

	/// <summary>
	/// The same part given twice has no single meaning.
	/// </summary>
	[Fact]
	public void By_NameAlreadyThere_Throws() {
		var exception = Assert.Throws<ArgumentException>(() => Key.For<Order>().ByUser(1).By("user", 2));

		Assert.Contains("already has a part named 'user'", exception.Message);
	}

	/// <summary>
	/// Two arrays with the same numbers are not equal, so an entry keyed by one would load again every time.
	/// A record compares by value and is fine.
	/// </summary>
	[Fact]
	public void By_ValueComparedByReference_Throws() {
		Assert.Throws<ArgumentException>(() => Key.For<Order>().By("Numbers", new[] { 1 }));
		Assert.Equal(Key.For<Order>().By("Range", new Range(1, 2)), Key.For<Order>().By("Range", new Range(1, 2)));
	}

	private sealed record Order;

	private sealed record Invoice;

	private sealed record Range(Int32 From, Int32 To);
}
