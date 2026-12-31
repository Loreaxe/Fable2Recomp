using System;
using System.Collections.Generic;
using Godot;
using Refii.Core;

namespace Refii.Lighting;

/// <summary>
/// THE RAY TRACING SETTINGS: what the config file asks for, what this graphics card can do, and
/// what the open window therefore draws.
///
/// Five keys, written by the launcher's settings panel like every other setting:
/// <c>ray_tracing</c> (off, path), <c>rt_denoiser</c> (standard, temporal, off),
/// <c>rt_upscaler</c> (fsr3, off), <c>rt_render_scale</c> (33..100 percent) and
/// <c>rt_shade_fill</c> (true, false; see <see cref="ShadeFillReachMetres"/>). They are separate
/// from the raster upscaler keys on purpose: path tracing costs far more per pixel, so a player who
/// runs raster at 100% wants about 67% traced, and switching one must not undo the other.
///
/// NO NVIDIA SOFTWARE: the denoiser is always Open Image Denoise in the engine's own shaders (2 for
/// "standard", 3 for "temporal") and the upscaler is always AMD FSR 3.1. DLSS is never selected.
///
/// ONE SET OF NAMES. The parked RTX experiment (branch <c>rtx</c>) called its switch
/// <c>path_tracing</c>, with <c>path_tracing_bounces</c> and <c>path_tracing_samples</c>. It was
/// never merged or released, so no shipped config file holds those keys and they are not read here.
/// <c>ray_tracing</c> is a list instead of an on/off so "hybrid" can join it later.
///
/// The engine's names are written as strings and numbers: Android compiles these files against the
/// stock 4.7.1 bindings, which have none of them.
/// </summary>
public static class Engine_RayTracing
{
	public const string ModeKey = "ray_tracing";
	public const string DenoiserKey = "rt_denoiser";
	public const string UpscalerKey = "rt_upscaler";
	public const string ScaleKey = "rt_render_scale";
	public const string ShadeFillKey = "rt_shade_fill";

	/// <summary>
	/// THE GAME'S FILL LIGHT WHILE TRACING. The Modern look lights shade with one ambient colour
	/// (<c>Engine_LevelLighting.ConfigureEnvironment</c>: the original's baked sky fill, handed to
	/// Godot's ambient light with the source Color). The rasterizer adds it to every surface, under
	/// trees and in alleys too. The path tracer left to itself traces the sky dome instead, which is
	/// several times brighter and bluer in the open and does not reach under a canopy at all.
	///
	/// With the shade fill on, the engine's bounce rays take the environment's ambient light in place
	/// of the sky (<c>rendering/pathtracing/use_environment_ambient_light</c>), and only surfaces
	/// within this many metres shade it (<c>rendering/pathtracing/ambient_light_reach</c>): fully up
	/// to half the distance, fading out up to the whole. Contact shadows and corners stay; a canopy
	/// ten metres up no longer turns the ground under it black. Mirrors keep the real sky.
	///
	/// The third engine setting (<c>rendering/pathtracing/use_material_ambient_occlusion</c>) makes
	/// the materials' <c>AO</c> and <c>AO_LIGHT_AFFECT</c> count while tracing as they do without:
	/// the rasterizer multiplies the fill by the material's occlusion (about a quarter of it in
	/// grass) and the sun by a share of it, and the tracer ignored both, so its fill and its sunlit
	/// ground came out brighter than the game's.
	/// </summary>
	public const float ShadeFillReachMetres = 0.5f;

	/// <summary>The engine's three project settings for the shade fill. Engines without them are left alone.</summary>
	public const string EngineAmbientSetting = "rendering/pathtracing/use_environment_ambient_light";
	public const string EngineReachSetting = "rendering/pathtracing/ambient_light_reach";
	public const string EngineMaterialOcclusionSetting = "rendering/pathtracing/use_material_ambient_occlusion";

	private static bool? _engineHasShadeFill;

	/// <summary>
	/// Whether the running engine has the three settings above (4.8-refii2 does, 4.8-refii1 does not).
	/// Without them the picture is traced as it always was, and the launcher shows no switch for it.
	/// </summary>
	public static bool EngineHasShadeFill => _engineHasShadeFill ??=
		Engine_EngineSettings.Has(EngineAmbientSetting) && Engine_EngineSettings.Has(EngineReachSetting) &&
		Engine_EngineSettings.Has(EngineMaterialOcclusionSetting);

	/// <summary>States the engine for a test; null asks it again.</summary>
	internal static void SetEngineHasShadeFillForTests(bool? has) => _engineHasShadeFill = has;

	/// <summary>What the three engine settings are set to. Pure. Off and zero are the engine's own defaults.</summary>
	public static (bool UseAmbient, float Reach, bool MaterialOcclusion) ShadeFillValues(bool traces, bool shadeFill) =>
		traces && shadeFill ? (true, ShadeFillReachMetres, true) : (false, 0f, false);

	public const string ModeOff = "off";
	public const string ModePath = "path";

	public const int DefaultScalePercent = 67;
	public const int MinScalePercent = 33;
	public const int MaxScalePercent = 100;

	/// <summary>The engine's <c>RenderingServer.PathtracingDenoiser</c> values this game uses. 1 is DLSS and is never written.</summary>
	public const int DenoiserNone = 0;
	public const int DenoiserOidn = 2;
	public const int DenoiserOidnTemporal = 3;

	/// <summary>The engine's <c>Viewport.Scaling3DMode</c> values this game uses. 6 is DLSS and is never written.</summary>
	public const int ScalingBilinear = 0;
	public const int ScalingFsr3 = 7;

	/// <summary>Every key of the menu, for change filters.</summary>
	public static readonly string[] Keys = { ModeKey, DenoiserKey, UpscalerKey, ScaleKey, ShadeFillKey };

	public static bool IsKey(string key) =>
		Array.Exists(Keys, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

	/// <summary>What is known about ray tracing on this machine.</summary>
	public enum Support
	{
		/// <summary>Not checked yet: the process draws with Direct3D 12 and no earlier Vulkan start left a result.</summary>
		Unknown,

		/// <summary>The card and driver trace rays, and this process draws with Vulkan.</summary>
		Supported,

		/// <summary>An earlier Vulkan start found ray tracing, but this process draws with Direct3D 12.</summary>
		NeedsVulkan,

		/// <summary>The card or its driver has no ray tracing.</summary>
		NoHardware,

		/// <summary>The engine this game runs on was built without path tracing.</summary>
		NoEngineSupport,

		/// <summary>Phones and the Mobile renderer.</summary>
		MobileRenderer,

		/// <summary>macOS: the engine's Metal driver traces no rays.</summary>
		Metal,
	}

	/// <summary>The check's answer and the graphics card it was made on.</summary>
	public readonly record struct Availability(Support State, string Adapter)
	{
		/// <summary>Whether the switch may be turned on in the settings panel.</summary>
		public bool CanTurnOn => State is Support.Supported or Support.NeedsVulkan or Support.Unknown;

		/// <summary>Whether path tracing can run in THIS process.</summary>
		public bool CanRunNow => State == Support.Supported;
	}

	/// <summary>The keys as the config file states them, normalised.</summary>
	public readonly record struct Settings(bool PathTracing, string Denoiser, string Upscaler, int ScalePercent, bool ShadeFill = true)
	{
		public static Settings FromValues(IReadOnlyDictionary<string, string> values)
		{
			ArgumentNullException.ThrowIfNull(values);
			string mode = Engine_RefiiConfig.String(values, ModeKey, ModeOff).Trim().ToLowerInvariant();
			string denoiser = Engine_RefiiConfig.String(values, DenoiserKey, "standard").Trim().ToLowerInvariant();
			string upscaler = Engine_RefiiConfig.String(values, UpscalerKey, "fsr3").Trim().ToLowerInvariant();
			return new Settings(
				mode == ModePath,
				denoiser is "temporal" or "off" ? denoiser : "standard",
				upscaler == "off" ? "off" : "fsr3",
				Math.Clamp(Engine_RefiiConfig.Int(values, ScaleKey, DefaultScalePercent), MinScalePercent, MaxScalePercent),
				Engine_RefiiConfig.Bool(values, ShadeFillKey, true));
		}
	}

	/// <summary>What the window draws: the engine values to write, or raster and why.</summary>
	public readonly record struct Effective(bool PathTracing, int Denoiser, int ScalingMode, float Scale, string WhyNot, bool ShadeFill = false)
	{
		public static readonly Effective Raster = new(false, DenoiserNone, ScalingBilinear, 1f, string.Empty);
	}

	/// <summary>
	/// The engine values for <paramref name="settings"/>. Pure.
	/// The temporal denoiser (Open Image Denoise 3) denoises and upscales in one step and takes the
	/// place of the temporal upscaler, which the engine still wants selected, so it always asks for
	/// FSR 3.1 as the scaling mode whatever <c>rt_upscaler</c> says.
	/// </summary>
	/// <param name="lookAllowed">Whether the look may be ray traced: <see cref="Engine_RendererMode.RayTracingAllowed"/>.</param>
	public static Effective Resolve(Settings settings, Availability availability, bool lookAllowed)
	{
		if (!settings.PathTracing)
		{
			return Effective.Raster;
		}

		if (!availability.CanRunNow)
		{
			return Effective.Raster with { WhyNot = Reason(availability) };
		}

		if (!lookAllowed)
		{
			return Effective.Raster with { WhyNot = ClassicReason };
		}

		int denoiser = settings.Denoiser switch
		{
			"temporal" => DenoiserOidnTemporal,
			"off" => DenoiserNone,
			_ => DenoiserOidn,
		};
		bool temporalScaler = denoiser == DenoiserOidnTemporal || settings.Upscaler == "fsr3";
		return new Effective(
			true,
			denoiser,
			temporalScaler ? ScalingFsr3 : ScalingBilinear,
			settings.ScalePercent / 100f,
			string.Empty,
			settings.ShadeFill);
	}

	/// <summary>Under the traced picture's upscaler and scale while ray tracing is off: where the ordinary ones are.</summary>
	public const string RasterUpscalerNote =
		"For ray tracing only. Without it, choose the upscaler on the Display tab.";

	public const string ClassicReason = "Ray tracing needs the Modern look. The Classic Godot look draws with the original game's own shaders.";

	/// <summary>The sentence shown beside a greyed-out switch, or under one that needs a restart. Empty when nothing is to be said.</summary>
	public static string Reason(Availability availability) => availability.State switch
	{
		Support.Supported => string.Empty,
		Support.Unknown =>
			"Ray tracing needs Vulkan. The game will start with Vulkan instead of Direct3D 12 and check your graphics card then.",
		Support.NeedsVulkan =>
			"Ray tracing needs Vulkan. The game will start with Vulkan instead of Direct3D 12.",
		Support.NoHardware => availability.Adapter.Length == 0
			? "This graphics card or its driver has no ray tracing."
			: $"{availability.Adapter} or its driver has no ray tracing.",
		Support.NoEngineSupport => "This build of the game's engine has no ray tracing.",
		Support.MobileRenderer => "Ray tracing is not available on phones or with the Mobile renderer.",
		Support.Metal => "Ray tracing is not available on macOS.",
		_ => string.Empty,
	};

	/// <summary>
	/// Why a row of the menu cannot be changed right now, or null when it can. Pure: the settings
	/// panel greys the row out and shows the sentence.
	/// </summary>
	public static string? LockReason(
		string key, IReadOnlyDictionary<string, string> values, Availability availability, bool lookAllowed)
	{
		if (!IsKey(key))
		{
			return null;
		}

		if (!availability.CanTurnOn)
		{
			return Reason(availability);
		}

		if (!lookAllowed)
		{
			return ClassicReason;
		}

		if (string.Equals(key, ModeKey, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}

		Settings settings = Settings.FromValues(values);
		if (!settings.PathTracing)
		{
			return string.Equals(key, UpscalerKey, StringComparison.OrdinalIgnoreCase)
				|| string.Equals(key, ScaleKey, StringComparison.OrdinalIgnoreCase)
				? RasterUpscalerNote
				: "Turn on ray tracing first.";
		}

		return string.Equals(key, UpscalerKey, StringComparison.OrdinalIgnoreCase) && settings.Denoiser == "temporal"
			? "The temporal denoiser upscales the picture itself."
			: null;
	}

	/// <summary>
	/// Whether the launcher starts the game with Vulkan on Windows because ray tracing is on. A
	/// card already found without ray tracing keeps the player's own driver. HDR output does not
	/// hold the start back: see <see cref="HdrNote"/>. Pure.
	/// </summary>
	/// <param name="lookAllowed">Whether that title's look may be ray traced: <see cref="Engine_RendererMode.RayTracingAllowedFor"/>.</param>
	public static bool WantsVulkanOnWindows(
		IReadOnlyDictionary<string, string> config, Availability availability, bool lookAllowed) =>
		Settings.FromValues(config).PathTracing &&
		availability.CanTurnOn &&
		lookAllowed;

	// ==================== HDR WHILE TRACING ====================

	public const string HdrNotAvailableReason =
		"HDR is not available with Vulkan on this card or driver while ray tracing is on. The picture is traced without HDR; your HDR setting is kept.";

	public const string HdrNotCheckedReason =
		"With ray tracing on, the game starts with Vulkan instead of Direct3D 12. Whether HDR works there is checked at that start.";

	/// <summary>
	/// RAY TRACING AND HDR MAY BOTH BE ON. On Windows HDR output is Direct3D 12's and ray tracing
	/// is Vulkan's, so with both asked for the game starts with Vulkan and still asks for HDR. Only
	/// when that start finds no HDR output with Vulkan is the picture SDR, and still traced. The
	/// saved <c>hdr_output</c> is never changed for it: this is the sentence the HDR row shows
	/// instead, or null when there is nothing to say. Pure.
	/// </summary>
	/// <param name="vulkanHdr">What a Vulkan start found (<see cref="VulkanHdr"/>); null when none has looked yet.</param>
	public static string? HdrNote(
		IReadOnlyDictionary<string, string> config, Availability availability, bool lookAllowed,
		bool isWindows, bool? vulkanHdr)
	{
		if (!isWindows ||
			!Engine_RefiiConfig.Bool(config, "hdr_output", false) ||
			!WantsVulkanOnWindows(config, availability, lookAllowed))
		{
			return null;
		}

		return vulkanHdr switch
		{
			true => null,
			false => HdrNotAvailableReason,
			null => HdrNotCheckedReason,
		};
	}

	/// <summary>
	/// What a Vulkan process may say about HDR output on its window. Pure. Without the rendering
	/// driver's HDR support the answer is no, whatever the screen. With it, a window that reports
	/// HDR support is yes; one that does not may just be on an SDR screen, which says nothing
	/// about Vulkan, so that is left open (null).
	/// </summary>
	public static bool? HdrFromDevice(bool driverHasHdrOutput, bool windowSupportsHdr) =>
		!driverHasHdrOutput ? false : windowSupportsHdr ? true : null;

	// ==================== THE CHECK, AND ITS RECORD ====================

	/// <summary>File name of the last Vulkan check's result, in the user data folder.</summary>
	public const string RecordFileName = "ray_tracing_check.txt";

	/// <summary>One look at the machine: the answer, and whether it came from the record file.</summary>
	/// <param name="Hdr">HDR output with Vulkan, when a Vulkan process could tell: <see cref="HdrFromDevice"/>.</param>
	internal readonly record struct ProbeAnswer(Availability Availability, bool FromRecord, bool? Hdr = null);

	/// <summary>
	/// WHAT IS REMEMBERED OF THE CHECK. An answer the rendering device gave holds for the life of
	/// the process and is kept. An answer read from the record file is NOT kept: the Windows
	/// launcher stays open while the game it started on Vulkan writes that file, so the next
	/// question must read it again, or the launcher would hold "not checked yet" until it is
	/// restarted and keep starting a card without ray tracing on Vulkan.
	/// </summary>
	internal sealed class ProbeMemory
	{
		private Availability? _kept;

		/// <summary>Whether this process cannot ask the device itself and reads the record instead. Such a process never traces.</summary>
		public bool ReadsRecord { get; private set; }

		/// <summary>HDR output with Vulkan as of the last <see cref="Ask"/>; null when not known.</summary>
		public bool? Hdr { get; private set; }

		public Availability Ask(Func<ProbeAnswer> look)
		{
			if (_kept is { } known)
			{
				return known;
			}

			ProbeAnswer answer = look();
			ReadsRecord = answer.FromRecord;
			Hdr = answer.Hdr;
			if (!answer.FromRecord)
			{
				_kept = answer.Availability;
			}

			return answer.Availability;
		}
	}

	private static readonly ProbeMemory Memory = new();

	/// <summary>Test and tooling override for <see cref="Probe"/>.</summary>
	public static Availability? AvailabilityOverride { get; set; }

	/// <summary>
	/// What is known about ray tracing here. A process drawing with Vulkan asks the rendering
	/// device once and writes what it found for the Direct3D 12 launcher to read. A Direct3D 12
	/// process reads that record on every call (two short lines), so it sees what a game started
	/// in the meantime found; the record counts only for the same graphics card.
	/// </summary>
	public static Availability Probe()
	{
		if (AvailabilityOverride is { } stated)
		{
			return stated;
		}

		return Memory.Ask(static () =>
		{
			try
			{
				return ProbeCore();
			}
			catch (Exception exception)
			{
				GD.PushWarning($"[ray-tracing] check failed: {exception.Message}");
				return new ProbeAnswer(new Availability(Support.NoHardware, string.Empty), false);
			}
		});
	}

	/// <summary>Test and tooling override for <see cref="VulkanHdr"/>, used while <see cref="AvailabilityOverride"/> is set.</summary>
	public static bool? VulkanHdrOverride { get; set; }

	/// <summary>
	/// Whether HDR output works with Vulkan on this machine: asked of the device by a process that
	/// draws with Vulkan, read from that process's record by one on Direct3D 12 (the Windows
	/// launcher). Null when no Vulkan start has looked yet, or it could not tell.
	/// </summary>
	public static bool? VulkanHdr()
	{
		if (AvailabilityOverride is not null)
		{
			return VulkanHdrOverride;
		}

		Probe();
		return Memory.Hdr;
	}

	/// <summary>
	/// Whether path tracing can run in THIS process, for callers that ask often (once per plant
	/// batch). A process that reads the record never can, and is not made to read it again.
	/// </summary>
	public static bool CanRunHere =>
		AvailabilityOverride is { } stated
			? stated.CanRunNow
			: !Memory.ReadsRecord && Probe().CanRunNow;

	private static ProbeAnswer ProbeCore()
	{
		if (Engine_AppRoot.IsTestHost)
		{
			return new ProbeAnswer(new Availability(Support.Unknown, string.Empty), false);
		}

		if (Engine_Platform.IsMobileOs || Engine_Platform.IsMobileRenderer)
		{
			return new ProbeAnswer(new Availability(Support.MobileRenderer, string.Empty), false);
		}

		if (OperatingSystem.IsMacOS())
		{
			return new ProbeAnswer(new Availability(Support.Metal, string.Empty), false);
		}

		string adapter = RenderingServer.GetVideoAdapterName() ?? string.Empty;
		if (!ClassDB.ClassHasMethod("Environment", "set_pathtracing_enabled"))
		{
			return new ProbeAnswer(new Availability(Support.NoEngineSupport, adapter), false);
		}

		string driver = RenderingServer.GetCurrentRenderingDriverName() ?? string.Empty;
		if (!driver.Contains("vulkan", StringComparison.OrdinalIgnoreCase))
		{
			string? record = ReadRecord();
			return new ProbeAnswer(ParseRecord(record, adapter), true, ParseRecordHdr(record, adapter));
		}

		bool traces = false;
		if (RenderingServer.GetRenderingDevice() is { } device &&
			ClassDB.ClassHasIntegerConstant("RenderingDevice", "SUPPORTS_RAYTRACING_PIPELINE"))
		{
			long feature = ClassDB.ClassGetIntegerConstant("RenderingDevice", "SUPPORTS_RAYTRACING_PIPELINE");
			traces = device.HasFeature((RenderingDevice.Features)feature);
		}

		// HDR OUTPUT WITH VULKAN, for the launcher's HDR row: Direct3D 12 is the Windows driver
		// with HDR, so a player with both on needs to know whether this start could keep it.
		bool driverHdr = false;
		if (RenderingServer.GetRenderingDevice() is { } hdrDevice &&
			ClassDB.ClassHasIntegerConstant("RenderingDevice", "SUPPORTS_HDR_OUTPUT"))
		{
			long feature = ClassDB.ClassGetIntegerConstant("RenderingDevice", "SUPPORTS_HDR_OUTPUT");
			driverHdr = hdrDevice.HasFeature((RenderingDevice.Features)feature);
		}

		bool windowHdr = driverHdr &&
			DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput) &&
			DisplayServer.WindowIsHdrOutputSupported((int)DisplayServer.MainWindowId);
		bool? hdr = HdrFromDevice(driverHdr, windowHdr);

		var found = new Availability(traces ? Support.Supported : Support.NoHardware, adapter);
		WriteRecord(FormatRecord(found, hdr));
		GD.Print($"[ray-tracing] {adapter}: {(traces ? "supported" : "not supported")} ({driver}); " +
			$"HDR output with this driver: {(hdr is null ? "not determined (the screen is not in HDR)" : hdr.Value ? "available" : "not available")}");
		return new ProbeAnswer(found, false, hdr);
	}

	/// <summary>
	/// The record's text: the card, the answer, and a third line for HDR output with Vulkan when
	/// that start could tell (<paramref name="hdr"/>). Pure.
	/// </summary>
	public static string FormatRecord(Availability availability, bool? hdr = null) =>
		$"adapter={availability.Adapter}\nsupported={(availability.State == Support.Supported ? "true" : "false")}\n" +
		(hdr is { } known ? $"hdr={(known ? "true" : "false")}\n" : string.Empty);

	/// <summary>
	/// What a Direct3D 12 process may conclude from a Vulkan process's record. Pure. No record, or a
	/// record for another graphics card, is <see cref="Support.Unknown"/>. The name is compared
	/// without case and outer spaces: the record's is Vulkan's spelling, the reader's Direct3D 12's.
	/// </summary>
	public static Availability ParseRecord(string? record, string adapter)
	{
		if (!ReadRecordLines(record, adapter, out bool? supported, out _) || supported is null)
		{
			return new Availability(Support.Unknown, adapter);
		}

		return new Availability(supported.Value ? Support.NeedsVulkan : Support.NoHardware, adapter);
	}

	/// <summary>
	/// The record's HDR line, by the same rule as <see cref="ParseRecord"/>: null without a record,
	/// for another graphics card, or when the Vulkan start could not tell. Pure.
	/// </summary>
	public static bool? ParseRecordHdr(string? record, string adapter) =>
		ReadRecordLines(record, adapter, out _, out bool? hdr) ? hdr : null;

	/// <summary>The record's lines; false when it is empty or for another graphics card.</summary>
	private static bool ReadRecordLines(string? record, string adapter, out bool? supported, out bool? hdr)
	{
		supported = null;
		hdr = null;
		if (string.IsNullOrWhiteSpace(record))
		{
			return false;
		}

		string recordedAdapter = string.Empty;
		foreach (string line in record.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (line.StartsWith("adapter=", StringComparison.Ordinal))
			{
				recordedAdapter = line["adapter=".Length..];
			}
			else if (line.StartsWith("supported=", StringComparison.Ordinal))
			{
				supported = line["supported=".Length..] == "true";
			}
			else if (line.StartsWith("hdr=", StringComparison.Ordinal))
			{
				hdr = line["hdr=".Length..] == "true";
			}
		}

		if (!string.Equals(recordedAdapter.Trim(), adapter.Trim(), StringComparison.OrdinalIgnoreCase))
		{
			supported = null;
			hdr = null;
			return false;
		}

		return true;
	}

	private static string RecordPath() => System.IO.Path.Combine(OS.GetUserDataDir(), RecordFileName);

	private static string? ReadRecord()
	{
		try
		{
			string path = RecordPath();
			return System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null;
		}
		catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static void WriteRecord(string text)
	{
		try
		{
			System.IO.File.WriteAllText(RecordPath(), text);
		}
		catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
		{
			GD.PushWarning($"[ray-tracing] check result not saved: {exception.Message}");
		}
	}

	// ==================== THE OPEN WINDOW ====================

	/// <summary>What the game window draws now. Raster until <see cref="Refresh"/> says otherwise.</summary>
	public static Effective Current { get; private set; } = Effective.Raster;

	/// <summary>Whether path tracing is on for this window: the setting, the card and the look agree.</summary>
	public static bool PathTracingActive => Current.PathTracing;

	/// <summary>
	/// Whether the environment traces NOW. Pure. Path tracing waits for the world to be shown: while
	/// a level streams in behind the load cover the window draws it (so raster shaders warm up) at
	/// plain full resolution, and tracing that would cost several times a normal frame per frame,
	/// rebuild the ray tracing scene as every region arrives, and leave the temporal denoiser
	/// without the temporal scaling mode it needs. <paramref name="worldShown"/> is the rule the
	/// viewport's scale follows (<c>GameWorld.ShouldEnableWorldQualityAndEffects</c>), so the
	/// environment and the viewport always switch in the same frame.
	/// </summary>
	public static bool TracesNow(Effective current, bool worldShown) => current.PathTracing && worldShown;

	/// <summary>Whether the engine still compiles ray tracing shaders or builds its scene: the view is raster until it is done.</summary>
	public static bool Preparing { get; private set; }

	private static ulong _appliedEnvironment;
	private static Effective _appliedToEnvironment = Effective.Raster;
	private static bool _appliedWorldShown;
	private static bool _tracesNow;
	private static long _lastPollTick = long.MinValue;
	private static string _loggedWhyNot = string.Empty;

	/// <summary>
	/// Reads the config and settles <see cref="Current"/>. True when it changed, so the caller
	/// applies the viewport's scale again (<see cref="Refii.Game.GameWindow"/>).
	/// </summary>
	public static bool Refresh()
	{
		Settings asked = Settings.FromValues(Engine_RefiiConfig.Read(out _));
		// The card is only asked about when ray tracing is asked for: a Direct3D 12 game would
		// otherwise read the record file twice a second for nothing.
		Effective next = asked.PathTracing
			? Resolve(asked, Probe(), Engine_RendererMode.RayTracingAllowed)
			: Effective.Raster;
		if (next.WhyNot != _loggedWhyNot)
		{
			_loggedWhyNot = next.WhyNot;
			if (next.WhyNot.Length != 0)
			{
				GD.Print($"[ray-tracing] asked for, drawing raster: {next.WhyNot}");
			}
		}

		if (next == Current)
		{
			return false;
		}

		GD.Print(next.PathTracing
			? $"[ray-tracing] path tracing on: denoiser {next.Denoiser}, scaling mode {next.ScalingMode}, scale {next.Scale:0.##}"
			: "[ray-tracing] off");
		bool tracingChanged = next.PathTracing != Current.PathTracing;
		Current = next;
		if (tracingChanged)
		{
			// PLANTS: rays cannot follow the graphics card's own plant culling, so while tracing
			// no batch uses it and the ones that do go back to their plain form.
			Refii.Level.Engine_GpuIndirectFoliage.SetRayTraced(next.PathTracing);
		}

		return true;
	}

	/// <summary>
	/// Once a frame from the game window: picks up a config change within half a second, writes
	/// the level's environment when it or the setting changed, and follows shader compilation.
	/// True when the viewport's scale has to be applied again.
	/// </summary>
	/// <param name="worldShown">See <see cref="TracesNow"/>.</param>
	public static bool Tick(Godot.Environment? environment, bool worldShown)
	{
		bool changed = false;
		long now = System.Environment.TickCount64;
		if (_lastPollTick == long.MinValue || now - _lastPollTick >= 500)
		{
			_lastPollTick = now;
			changed = Refresh();
			UpdatePreparing();
		}

		ApplyEnvironment(environment, worldShown);
		return changed;
	}

	/// <summary>
	/// Writes the path tracing properties of a level's environment: once for a new level's
	/// environment, and again when the setting or <paramref name="worldShown"/> changes.
	/// </summary>
	public static void ApplyEnvironment(Godot.Environment? environment, bool worldShown)
	{
		if (environment is null || !GodotObject.IsInstanceValid(environment))
		{
			_appliedEnvironment = 0;
			_tracesNow = false;
			return;
		}

		ulong id = environment.GetInstanceId();
		Effective want = Current;
		if (id == _appliedEnvironment && want == _appliedToEnvironment && worldShown == _appliedWorldShown)
		{
			return;
		}

		_appliedEnvironment = id;
		_appliedToEnvironment = want;
		_appliedWorldShown = worldShown;
		_tracesNow = false;
		if (!CanRunHere)
		{
			// A machine that cannot trace never touches the properties: stock engines have none.
			return;
		}

		bool traces = TracesNow(want, worldShown);
		if (traces)
		{
			environment.Set("pathtracing_denoiser", want.Denoiser);
			// The game's sky is a shader with clouds, sun and moon; the prefiltered map loses them.
			environment.Set("pathtracing_sky_shader_enabled", true);
		}

		environment.Set("pathtracing_enabled", traces);
		_tracesNow = traces;
		ApplyShadeFill(traces, want.ShadeFill);
	}

	/// <summary>Writes the engine's three shade fill settings; they are read by the renderer every frame.</summary>
	private static void ApplyShadeFill(bool traces, bool shadeFill)
	{
		if (!EngineHasShadeFill)
		{
			// An engine build from before the shade fill: the picture is traced as it was.
			return;
		}

		(bool useAmbient, float reach, bool materialOcclusion) = ShadeFillValues(traces, shadeFill);
		if (ProjectSettings.GetSetting(EngineMaterialOcclusionSetting).AsBool() != materialOcclusion)
		{
			ProjectSettings.SetSetting(EngineMaterialOcclusionSetting, materialOcclusion);
		}

		if (ProjectSettings.GetSetting(EngineAmbientSetting).AsBool() != useAmbient)
		{
			ProjectSettings.SetSetting(EngineAmbientSetting, useAmbient);
		}

		if (ProjectSettings.GetSetting(EngineReachSetting).AsSingle() != reach)
		{
			ProjectSettings.SetSetting(EngineReachSetting, reach);
		}
	}

	private static void UpdatePreparing()
	{
		bool preparing = false;
		if (_tracesNow && ClassDB.ClassHasMethod("RenderingServer", "get_rendering_not_ready_reasons"))
		{
			preparing = RenderingServer.Singleton.Call("get_rendering_not_ready_reasons").AsInt64() != 0;
		}

		if (preparing != Preparing)
		{
			Preparing = preparing;
			GD.Print(preparing
				? "[ray-tracing] preparing (shaders or scene); the view is raster until it is ready"
				: "[ray-tracing] ready");
		}
	}

	/// <summary>The menu's scale choices, as stored value and caption. AMD's names for the same ratios.</summary>
	public const string ScaleChoices =
		"100|Native (100%),77|Ultra Quality (77%),67|Quality (67%),59|Balanced (59%),50|Performance (50%),33|Ultra Performance (33%)";
}
