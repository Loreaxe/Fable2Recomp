namespace Refii.Video;

/// <summary>
/// Whether the 3D scene behind a film is worth drawing. A film that covers the window hides every
/// pixel of it, and the scene is by far the dearer of the two: the opening film plays over the loaded
/// childhood level, so a machine that draws that level at fewer than the film's 30 pictures a second
/// showed the film at the level's rate.
/// </summary>
public static class Engine_FilmScene
{
	/// <summary>
	/// The scene draws again this long before the film's last picture: its history (temporal
	/// antialiasing, exposure, ambient occlusion) has settled, and whatever it still has to compile is
	/// compiled, by the time it is seen.
	/// </summary>
	public const double LeadSeconds = 2.0;

	/// <summary>
	/// True while a film covers the window with more than <see cref="LeadSeconds"/> of it to come.
	/// Never while a level still builds (<paramref name="loadHeld"/>): the build waits for frames of
	/// its own scene, and the shaders drawn there are compiled for the moment it is shown. Pure.
	/// </summary>
	public static bool Hidden(bool pictureUp, bool coversWindow, int framesLeft, double frameSeconds, bool loadHeld) =>
		pictureUp && coversWindow && !loadHeld && framesLeft * frameSeconds > LeadSeconds;
}
