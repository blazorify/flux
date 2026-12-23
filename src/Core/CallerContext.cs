using System.Threading;

namespace Blazorify.Flux.Core;

/// <summary>
/// Takes the ExecutionContext of the running code, so that its callback can run in it later on a thread that
/// belongs to somebody else.
/// </summary>
internal static class CallerContext {
	/// <summary>
	/// The caller's context, also when the caller suppressed its flow.
	/// </summary>
	/// <remarks>
	/// <see cref="ExecutionContext.Capture"/> returns null while the flow is suppressed. Without a context the
	/// callback would run in the one of whoever dispatches, which may be another visitor's.
	/// </remarks>
	public static ExecutionContext Capture() {
		if (!ExecutionContext.IsFlowSuppressed()) {
			return ExecutionContext.Capture()!;
		}

		ExecutionContext.RestoreFlow();

		try {
			return ExecutionContext.Capture()!;
		} finally {
			ExecutionContext.SuppressFlow();
		}
	}
}
