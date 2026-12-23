using System.Collections.Concurrent;
using Blazorify.Flux.Interfaces;
using Blazorify.Flux.Keyed;

namespace Blazorify.Flux.Tests.Components.Fixtures;

public sealed record ChatTitle(String Text);

public sealed record RenameChat(String User, String Text) : IAction;

/// <summary>
/// The chat title of each visitor, loaded when a page first shows it.
/// </summary>
public sealed class ChatTitlesFeature : KeyedFeature<ChatTitle> {
	/// <summary>
	/// Whose titles were loaded.
	/// </summary>
	public ConcurrentQueue<String> Loads { get; } = new();

	protected override Task<ChatTitle?> Load(Key<ChatTitle> key, CancellationToken cancellationToken) {
		this.Loads.Enqueue(key.User<String>());

		return Task.FromResult<ChatTitle?>(new ChatTitle($"chat of {key.User<String>()}"));
	}

	protected override void ConfigureReducers(ReducerBuilder builder) {
		builder.On<RenameChat>((titles, action, key) => {
			return titles.Update(key.ByUser(action.User), title => {
				return title with { Text = action.Text };
			});
		});
	}
}
