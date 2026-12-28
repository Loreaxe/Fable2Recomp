namespace Refii.Titles.Fable3;

using System;
using Refii.Core;
using Refii.Text;

/// <summary>
/// WHAT THE GAME SAYS WHEN EVERY SAVE SLOT IS USED. It keeps one line for it
/// (TEXT_GUI_OPTIONS_NEWGAME_CANNOT_LIMIT), which counts five slots and sends the player to the Xbox
/// Dashboard to delete one. Here there are ten (<see cref="Engine_Title.SaveSlots"/>) and no dashboard, so the
/// line is said in our words in both places it is shown: Options' New Game question, whose YES goes back to
/// the title screen and whose X replaces a save, and the title screen's "No free save slots" box, which can
/// only load the last save or go on, so its line says where a save can be replaced.
/// </summary>
/// <remarks>
/// Only the game's own line is replaced: the text must be the book's line for that tag, and that line must
/// still name the Xbox, as it does in every language on the discs. A line a mod restated is left alone.
/// </remarks>
public static class Fable3SaveLimitWords
{
	/// <summary>The game's line, by the book's key for its tag.</summary>
	public static readonly uint Tag = Engine_GameHash.Fnv1("TEXT_GUI_OPTIONS_NEWGAME_CANNOT_LIMIT");

	/// <summary>Our line on Options' New Game question; {0} is the number of slots.</summary>
	public const string QuestionWord = "REFII_F3_SAVES_ALL_USED_QUESTION";

	/// <summary>Our line in the title screen's box; {0} is the number of slots.</summary>
	public const string BoxWord = "REFII_F3_SAVES_ALL_USED_BOX";

	/// <summary><paramref name="text"/> as Options' question says it, given the book's line for <see cref="Tag"/>.</summary>
	public static string Question(string text, string? bookLine) => Restated(text, bookLine) ? Say(QuestionWord) : text;

	/// <summary><paramref name="text"/> as the title screen's box says it, given the book's line for <see cref="Tag"/>.</summary>
	public static string Box(string text, string? bookLine) => Restated(text, bookLine) ? Say(BoxWord) : text;

	/// <summary>The text is the game's own line. The game wraps lines of its own, so white space is not compared.</summary>
	private static bool Restated(string text, string? bookLine) =>
		text.Length != 0 && bookLine is { Length: > 0 } && bookLine.Contains("Xbox", StringComparison.OrdinalIgnoreCase) &&
		Fable3Elements.Normalise(text) == Fable3Elements.Normalise(bookLine);

	private static string Say(string key) => Engine_OwnWords.Say(key, Engine_Title.Fable3.SaveSlots);
}
