using System.Collections.Generic;
using Godot;

namespace Refii.Lighting;

/// <summary>
/// Who last changed a sun, for the debug read. Each known writer notes the light when it is done;
/// a value that moved between two notes was changed by code that does not note it, and says so.
/// </summary>
public static class Engine_SunTrace
{
	public const string Unknown = "unnoted code";

	private readonly record struct State(bool Visible, float Energy, Color Colour, bool Shadow, uint CullMask);

	private struct Trace
	{
		public State Seen;
		public string VisibleBy, EnergyBy, ColourBy, ShadowBy, CullBy;
		public ulong VisibleAt, EnergyAt, ColourAt, ShadowAt, CullAt;
	}

	private static readonly Dictionary<ulong, Trace> Traces = new();

	/// <summary>Before a noted writer starts: whatever differs from the last note was changed by someone else.</summary>
	public static void Begin(DirectionalLight3D sun) => Note(sun, Unknown);

	/// <summary>Records <paramref name="who"/> for each value that differs from the last note.</summary>
	public static void Note(DirectionalLight3D sun, string who)
	{
		var now = new State(sun.Visible, sun.LightEnergy, sun.LightColor, sun.ShadowEnabled, sun.LightCullMask);
		ulong id = sun.GetInstanceId();
		ulong frame = Engine.GetProcessFrames();
		lock (Traces)
		{
			if (!Traces.TryGetValue(id, out Trace trace))
			{
				DropFreed();
				trace.VisibleBy = trace.EnergyBy = trace.ColourBy = trace.ShadowBy = trace.CullBy = "built";
				trace.VisibleAt = trace.EnergyAt = trace.ColourAt = trace.ShadowAt = trace.CullAt = frame;
				trace.Seen = now;
				Traces[id] = trace;
				return;
			}

			State was = trace.Seen;
			if (was == now)
			{
				return;
			}

			if (was.Visible != now.Visible) (trace.VisibleBy, trace.VisibleAt) = (who, frame);
			if (was.Energy != now.Energy) (trace.EnergyBy, trace.EnergyAt) = (who, frame);
			if (was.Colour != now.Colour) (trace.ColourBy, trace.ColourAt) = (who, frame);
			if (was.Shadow != now.Shadow) (trace.ShadowBy, trace.ShadowAt) = (who, frame);
			if (was.CullMask != now.CullMask) (trace.CullBy, trace.CullAt) = (who, frame);
			trace.Seen = now;
			Traces[id] = trace;
		}
	}

	/// <summary>Who last changed each value of <paramref name="sun"/>, and in which frame.</summary>
	public static string Describe(DirectionalLight3D sun)
	{
		Begin(sun);
		lock (Traces)
		{
			Trace t = Traces[sun.GetInstanceId()];
			return $"visible={t.VisibleBy}@{t.VisibleAt} energy={t.EnergyBy}@{t.EnergyAt} colour={t.ColourBy}@{t.ColourAt} " +
				$"shadow={t.ShadowBy}@{t.ShadowAt} cull={t.CullBy}@{t.CullAt}";
		}
	}

	private static void DropFreed()
	{
		List<ulong>? gone = null;
		foreach (ulong id in Traces.Keys)
		{
			if (!GodotObject.IsInstanceIdValid(id)) (gone ??= new List<ulong>()).Add(id);
		}

		if (gone is null) return;
		foreach (ulong id in gone) Traces.Remove(id);
	}
}
