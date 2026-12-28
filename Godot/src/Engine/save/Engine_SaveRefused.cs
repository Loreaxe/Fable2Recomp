using Refii.Text;
using Refii.Ui;

namespace Refii.Save;

/// <summary>
/// A SAVE THE DISK REFUSED (full, read-only, gone): neither title has words for it, so the host says it in
/// its own box. Stated by the save writers' hooks (<c>core/save_refused.h</c>), which run after the runtime
/// put the last good save back.
/// </summary>
public static class Engine_SaveRefused
{
	/// <summary>kHostSaveRefusedKind (core/save_refused.h), without fields.</summary>
	public const int Kind = 1008;

	/// <summary>kHostNewHeroRefusedKind: a new hero's first save, which saving again does not make.</summary>
	public const int NewHeroKind = 1009;

	/// <summary>Tells the player, not again while it is still up: a full disk refuses every autosave.</summary>
	public static void Tell(bool newHero = false)
	{
		string title = Engine_OwnWords.Say("REFII_SAVE_REFUSED_TITLE");
		string text = Engine_OwnWords.Say(newHero ? "REFII_NEW_HERO_REFUSED" : "REFII_SAVE_REFUSED");
		if (Engine_UiHostBoxes.Notice != Engine_UiHostBoxes.Joined(title, text))
		{
			Engine_UiHostBoxes.TellHeaded(title, text, null);
		}
	}
}
