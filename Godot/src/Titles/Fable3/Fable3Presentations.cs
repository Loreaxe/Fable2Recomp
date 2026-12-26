namespace Refii.Titles.Fable3;

using Refii.Ui;

/// <summary>
/// The shared presentation host over Fable 3's banks, standing no screen of its own: Fable 3's
/// owned surfaces read their `.bgf` documents, pattern books, theme and textures from it, as
/// Fable 2's UI reads its own (art/gui/gameface/*.bgf in guiscripts.bnk, GUI art in
/// art/gui/gui_textures.bnk and art/gui_memmount/…, every name hashed as the shared table does).
/// </summary>
public partial class Fable3Presentations : Engine_UiPresentationHost
{
	/// <summary>Raised once the banks are indexed and documents can be read.</summary>
	public event System.Action? Loaded;

	private bool _cultureMissed;

	public override void _EnterTree() => Refii.Text.Engine_GameCulture.Changed += FollowGuestCulture;

	public override void _ExitTree()
	{
		Refii.Text.Engine_GameCulture.Changed -= FollowGuestCulture;
		base._ExitTree();
	}

	/// <summary>
	/// The guest names its language only once its culture table is built, after this host has read
	/// en-uk's fonts: without the other culture's, every HUD message in it draws the missing glyph.
	/// </summary>
	private void FollowGuestCulture(string culture)
	{
		_cultureMissed = !ReloadForCulture(culture);
	}

	protected override void OnLoaded()
	{
		if (_cultureMissed)
		{
			// The banks were still being read, in the culture before.
			_cultureMissed = false;
			ReloadForCulture(Refii.Text.Engine_GameCulture.Current);
		}

		Loaded?.Invoke();
	}
}
