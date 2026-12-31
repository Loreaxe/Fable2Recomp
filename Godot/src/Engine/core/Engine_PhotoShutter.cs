namespace Refii.Core;

/// <summary>
/// Photo mode's shutter from the press until the picture is saved. In Classic Emulated on a small card it first
/// waits for the scene's textures (<see cref="Refii.Textures.Engine_SceneTextureRest"/>); the photo is of what the
/// player saw at the press, so the camera and the settings stand still meanwhile, and leaving ends the wait
/// without a photo.
/// </summary>
public sealed class Engine_PhotoShutter
{
    /// <summary>The longest the shutter waits for the scene's textures; then the photo is taken as the scene is.</summary>
    public const double LongestTextureWait = 8.0;

    /// <summary>The longest it then waits for their enhanced versions, which may take minutes the first time.</summary>
    public const double LongestEnhanceWait = 3.0;

    /// <summary>What to do now.</summary>
    public enum Step
    {
        Wait,
        Take,
        Cancelled,
    }

    private bool _waiting;
    private bool _cancelled;
    private double _texturesBack;

    /// <summary>From the press to the end of the photo: nothing that is in the picture may change.</summary>
    public bool Holds { get; private set; }

    /// <summary>Presses the shutter; false while the last photo is not done.</summary>
    public bool Press()
    {
        if (Holds) return false;
        Holds = _waiting = true;
        _cancelled = false;
        _texturesBack = -1;
        return true;
    }

    /// <summary>Ends the wait without a photo; false when nothing waits, or the picture is being taken already.</summary>
    public bool Cancel()
    {
        if (!_waiting || _cancelled) return false;
        return _cancelled = true;
    }

    /// <summary>One frame of the wait.</summary>
    /// <param name="settled">The scene's textures are back, as far as the card has room.</param>
    /// <param name="enhancing">Enhanced versions of them are still being made.</param>
    /// <param name="seconds">Since the press.</param>
    public Step Next(bool settled, bool enhancing, double seconds)
    {
        if (_cancelled) return Step.Cancelled;
        if (settled && _texturesBack < 0) _texturesBack = seconds;
        bool wait = seconds < LongestTextureWait &&
            (!settled || (enhancing && seconds - _texturesBack < LongestEnhanceWait));
        _waiting = wait;
        return wait ? Step.Wait : Step.Take;
    }

    /// <summary>The photo is saved, or will not be.</summary>
    public void End() => Holds = _waiting = false;
}
