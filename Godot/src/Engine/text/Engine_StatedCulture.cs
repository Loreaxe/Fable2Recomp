using System;

namespace Refii.Text;

/// <summary>
/// Which of a guest's statements of its language are to be believed at start.
/// </summary>
/// <remarks>
/// Fable 3 fills its language table at boot and marks the en-uk row as the one in use whatever the
/// console says, then opens its book and its fonts in the console's language. The mark is only put
/// right when the game itself is made, after the title screen. So the first row stated is a
/// placeholder: it counts once another one is stated, or once there is a game. Until then the host
/// keeps the language it worked out from the console, which is the one the game's title is in.
/// </remarks>
public sealed class Engine_StatedCulture
{
	private string? _first;
	private bool _settled;

	/// <summary>The culture to take from <paramref name="stated"/>, or null to keep the one in force.</summary>
	public string? Accept(string? stated, bool gameMade)
	{
		if (string.IsNullOrEmpty(stated))
		{
			return null;
		}

		_first ??= stated;
		_settled |= gameMade || !string.Equals(_first, stated, StringComparison.OrdinalIgnoreCase);
		return _settled ? stated : null;
	}
}
