using System;
using System.Threading;
using Godot;
using Refii.Core;

namespace Refii.ClassicWindow;

/// <summary>
/// The one texture the game's own pictures go into, filled on Godot's render thread straight from the
/// picture's bytes.
/// </summary>
/// <remarks>
/// No <see cref="Image"/> per picture, on purpose. With a separate render thread the engine lets go of an
/// image there while the main thread disposes of its wrapper, and the two free the same handle: "Handle is
/// not initialized", then a corrupted heap (28 December 2026, 1 run in 4).
/// </remarks>
public sealed class Engine_ClassicWindowTexture
{
	/// <summary>Copies a picture not had yet, R8 G8 B8 X8 with its rows packed; false when there is none.</summary>
	public delegate bool Source(ref byte[] pixels, out int width, out int height);

	private readonly Source _source;
	private readonly Callable _step;
	private int _queued;
	private int _pictures;
	private volatile bool _closed;
	private volatile bool _boxUp;

	// The render thread's own.
	private byte[] _pixels = Array.Empty<byte>();
	private double _brightness; // of the last picture without a box
	private Rid _target;
	private int _width;
	private int _height;

	// Handed from the render thread to the main thread.
	private readonly object _gate = new();
	private Rid _made;

	// The main thread's own.
	private Texture2Drd? _coming;

	public Engine_ClassicWindowTexture(Source source)
	{
		_source = source;
		_step = Callable.From(Step);
	}

	/// <summary>Main thread: whether a box is up, or was a moment ago (<see cref="Engine_ClassicWindow.PassesOver"/>).</summary>
	public bool BoxUp
	{
		get => _boxUp;
		set => _boxUp = value;
	}

	/// <summary>Pictures that came so far, put into the texture or passed over under a box (wraps).</summary>
	public int Pictures => Volatile.Read(ref _pictures);

	/// <summary>Main thread, once a frame: has the render thread look for a newer picture.</summary>
	public void Ask()
	{
		if (!_closed && Interlocked.Exchange(ref _queued, 1) == 0)
		{
			RenderingServer.CallOnRenderThread(_step);
		}
	}

	/// <summary>Main thread: a texture to show from now on, when the picture's size made a new one; else null.</summary>
	public Texture2Drd? TakeNewTexture()
	{
		lock (_gate)
		{
			if (_made.IsValid)
			{
				// Never a texture already on show: one that is re-pointed tells its users so on the render thread.
				_coming = new Texture2Drd { TextureRdRid = _made };
				_made = default;
			}
		}

		// Its size is there once the render thread has taken the new texture in.
		if (_coming is null || _coming.GetWidth() <= 0)
		{
			return null;
		}

		Texture2Drd ready = _coming;
		_coming = null;
		return ready;
	}

	/// <summary>Main thread, once nothing shows the texture any more.</summary>
	public void Close()
	{
		_closed = true;
		Engine_RdHealth.ClearTextureRdRidSafely(_coming);
		_coming = null;
		Engine_RdRetire.OnRenderThread(() =>
		{
			Engine_RdRetire.Retire(_target);
			_target = default;
		});
	}

	private void Step()
	{
		Interlocked.Exchange(ref _queued, 0);
		if (_closed || Engine_RdHealth.IsDeviceLost || !_source(ref _pixels, out int width, out int height) ||
			RenderingServer.GetRenderingDevice() is not { } device)
		{
			return;
		}

		bool boxUp = _boxUp;
		double brightness = Engine_ClassicWindow.Brightness(_pixels);
		if (_target.IsValid && Engine_ClassicWindow.PassesOver(boxUp, brightness, _brightness))
		{
			Interlocked.Increment(ref _pictures);
			return;
		}
		_brightness = boxUp ? _brightness : brightness;

		if ((!_target.IsValid || width != _width || height != _height) && !Make(device, width, height))
		{
			return;
		}
		if (device.TextureUpdate(_target, 0, _pixels) == Error.Ok)
		{
			Interlocked.Increment(ref _pictures);
		}
	}

	private bool Make(RenderingDevice device, int width, int height)
	{
		// Both ways of reading it: the 2D pass takes the sRGB one when it works in linear light (hdr_2d).
		var format = new RDTextureFormat
		{
			Width = (uint)width,
			Height = (uint)height,
			Format = RenderingDevice.DataFormat.R8G8B8A8Unorm,
			TextureType = RenderingDevice.TextureType.Type2D,
			UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
		};
		format.AddShareableFormat(RenderingDevice.DataFormat.R8G8B8A8Unorm);
		format.AddShareableFormat(RenderingDevice.DataFormat.R8G8B8A8Srgb);
		Rid made = device.TextureCreate(format, new RDTextureView());
		if (!Engine_RdHealth.CheckRdValid(made, "Engine_ClassicWindowTexture"))
		{
			return false;
		}

		Engine_RdRetire.Retire(_target);
		_target = made;
		_width = width;
		_height = height;
		lock (_gate)
		{
			_made = made;
		}
		GD.Print($"[classic-window] the game's picture is {width}x{height}");
		return true;
	}
}
