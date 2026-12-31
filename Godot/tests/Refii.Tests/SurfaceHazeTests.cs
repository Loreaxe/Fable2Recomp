namespace Refii.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using GdUnit4;
using Refii.Bnk;
using Refii.Launcher.Core;
using Refii.Level;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>
/// `surface_haze` (Engine_SurfaceHaze): the haze of the land in the game's own colours. The numbers are held against
/// the game's formula written out again here, and against the tables Classic Godot fills instruction by instruction,
/// with the themes of ten levels of each game read from the player's files. Without those files a made-up theme stands in.
/// </summary>
[TestSuite]
public sealed class SurfaceHazeTests
{
	private const string Atmosphere = "res://src/Engine/level/environment/fable_atmosphere.gdshaderinc";
	private const string Water = "res://src/Engine/level/water/water.gdshader";

	private static readonly string[] Fable2Levels =
	{
		"brightwood", "demondoors/deepwooddd", "demondoors/brightwooddd", "bowerlake", "bwsmarket",
		"westcliff", "wraithmarsh", "fairfaxcastlegardens", "dunecrestnew", "bloodstone",
	};

	private static readonly string[] Fable3Levels =
	{
		"albion/brightwallvillage", "albion/bwsmarket", "albion/bowerstoneindustrial", "albion/bowerstonecastle", "albion/mistpeakvalley",
		"albion/newmillfields", "albion/mangroves", "aurora/thedesert", "optional/driftwood", "demondoors/bw_demondoor",
	};

	private static readonly float[] Hours = { 0f, 6f, 9f, 12f, 18f, 21f };

	private static string Text(string path) => RepoSourceHelper.ReadGodotFile(path);

	private static string? Include(string path)
	{
		try
		{
			return Text(path);
		}
		catch (IOException)
		{
			return null;
		}
	}

	// ---- the setting ----

	[TestCase]
	public void TheModernHazeIsTheDefault()
	{
		RuntimeCVarDefinition definition = RuntimeCVarSet.All.Single(d => d.Name == Engine_SurfaceHaze.Key);
		AssertThat(definition.DefaultValue).IsEqual(Engine_SurfaceHaze.ModernValue);
		AssertThat(SettingMetadata.HasExplicit(Engine_SurfaceHaze.Key)).IsTrue();
		AssertThat(Engine_SkyEnvironmentNode.IsFogConfigKey(Engine_SurfaceHaze.Key)).IsTrue();

		AssertThat(Engine_SurfaceHaze.Wanted(new Dictionary<string, string>())).IsEqual(Engine_SurfaceHaze.Look.Modern);
		AssertThat(Engine_SurfaceHaze.Parse("anything")).IsEqual(Engine_SurfaceHaze.Look.Modern);
		AssertThat(Engine_SurfaceHaze.Parse(" \"game\" ")).IsEqual(Engine_SurfaceHaze.Look.Game);
		AssertThat(Engine_SurfaceHaze.Parse("game_daylight")).IsEqual(Engine_SurfaceHaze.Look.GameDaylight);
	}

	[TestCase]
	public void TheLevelIsZeroWhereverTheModernHazeStands()
	{
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.Modern, true, true, 0.8f)).IsEqual(0f);
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.Game, false, true, 0.8f)).IsEqual(0f);
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.Game, true, true, 0.8f)).IsEqual(1f);
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.Game, true, false, 0.8f)).IsEqual(1f);
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.GameDaylight, true, true, 0.8f))
			.IsEqual(Refii.Lighting.Engine_LevelLighting.ModernBaseDaylightSunBoost);
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.GameDaylight, true, true, -0.3f)).IsEqual(1f);
		AssertThat(Engine_SurfaceHaze.LevelFor(Engine_SurfaceHaze.Look.GameDaylight, true, false, 0.8f)).IsEqual(1f);
	}

	// ---- the shaders ----

	private static string Code(string path) =>
		string.Join('\n', Engine_ShaderCeilingSource.Preprocess(Text(path), path, Include).Split('\n').Select(line => line.Split("//")[0]));

	/// <summary>The water keeps the sky's haze: neither the switch nor the second table reaches its code.</summary>
	[TestCase]
	public void TheWaterTheSkyAndTheGlassNeverReadTheSecondTable()
	{
		string water = Code(Water);
		AssertThat(water).Contains("bool fable_atmosphere_terms_ex(");
		AssertThat(water).NotContains(Engine_SurfaceHaze.LevelGlobal);
		AssertThat(water).NotContains(Engine_SurfaceHaze.TableGlobal);

		foreach (string path in new[]
		{
			"res://src/Engine/level/environment/sky.gdshader",
			"res://src/Engine/level/environment/sky_dome.gdshaderinc",
			"res://src/Engine/level/environment/dynamic/dynamic_sky.gdshader",
			"res://src/Engine/material/fable_glass.gdshaderinc",
		})
		{
			AssertThat(Text(path)).OverrideFailureMessage(path).NotContains(Engine_SurfaceHaze.TableGlobal);
		}

		// What the glass reflects is handed the sky's own table.
		string body = Text("res://src/Engine/material/standard_material_body.gdshaderinc");
		AssertThat(body).Contains("glass_smooth, atmos_inscatter)");
		AssertThat(body).NotContains(Engine_SurfaceHaze.TableGlobal);
	}

	/// <summary>Surfaces read the switch only behind a test for more than 0, and every Modern rule is still there.</summary>
	[TestCase]
	public void TheModernRulesStayWhole()
	{
		string surface = Code(Engine_ShaderFamily.StandardCulledPath);
		int tests = Regex.Matches(surface, Regex.Escape(Engine_SurfaceHaze.LevelGlobal + " > 0.0")).Count;
		int uses = Regex.Matches(surface, @"\b" + Engine_SurfaceHaze.LevelGlobal + @"\b").Count;
		AssertThat(tests).IsEqual(3);
		AssertThat(uses).IsEqual(tests + 2); // the declaration, and the one factor behind its test

		foreach (string rule in new[]
		{
			"sky *= (vec3(1.0) - exp2(-sky_tau * 1.442695));", "float veil_scale = mix(1.0, target_veil, far_t);",
			"float surface_atten = mix(1.0, target_surf, far_t);", "smoothstep(0.32, 0.78, atm_depth) * 0.72 * atmos_range.w",
		})
		{
			AssertThat(surface).Contains(rule);
			AssertThat(Code(Water)).Contains(rule);
		}
	}

	[TestCase]
	public void BothGlobalsAreDeclared()
	{
		string project = Text("res://project.godot");
		AssertThat(project).Contains("\n" + Engine_SurfaceHaze.TableGlobal + "={\n\"type\": \"sampler2D\",");
		AssertThat(project).Contains("\n" + Engine_SurfaceHaze.LevelGlobal + "={\n\"type\": \"float\",\n\"value\": 0.0\n}");
		AssertThat(Text(Water)).Contains("#define " + Engine_SurfaceHaze.SkyHazeDefine + "\n#include \"" + Atmosphere + "\"");
	}

	// ---- the numbers ----

	/// <summary>One theme at one hour, and what the game's formula takes from it.</summary>
	private sealed record Case(string Name, AtmosphereInputs In, AtmosphereState State);

	private static Case Of(string name, SkyTheme theme, float hour)
	{
		SkyFrame frame = Engine_SkyFrame.Evaluate(theme, hour / 24f);
		AtmosphereInputs inputs = Engine_SkyAtmosphere.FromFrame(frame, theme);
		return new Case($"{name} {hour:0}:00", inputs, Engine_SkyAtmosphere.Compute(inputs));
	}

	/// <summary>The game's two betas, red to blue.</summary>
	private static (double Rayleigh, double Mie) Beta(AtmosphereInputs theme, int c)
	{
		double[] rayleigh = { 0.007337032921211229, 0.009459203185216139, 0.025727610716641394 };
		double[] mie = { 0.0056148912, 0.0063754139, 0.010514311 };
		return (0.000580084099999878 * 0.000580084099999878 * 248.05023415027725 * rayleigh[c] * 500.0 * theme.BetaRayleighMultiplier,
			mie[c] * theme.BetaMieMultiplier);
	}

	/// <summary>The game's in-scatter at a cosine to the sun: the colour a surface fades into.</summary>
	private static double Sky(AtmosphereInputs theme, double t, int c)
	{
		(double rayleigh, double mie) = Beta(theme, c);
		double up = theme.SunDirection[2];
		double flat = Math.Sqrt((theme.SunDirection[0] * theme.SunDirection[0]) + (theme.SunDirection[1] * theme.SunDirection[1]));
		double elevation = Math.Atan2(Math.Abs(up), flat);
		double g = 0.5 * ((0.1 - (0.0318 * elevation)) + (0.444 - (0.05984 * elevation)));
		double lobe = (1 - (g * g)) / Math.Pow(1 + (g * g) - (2 * g * t), 1.5);
		double phase = ((rayleigh * 3 / (16 * Math.PI) * (1 + (t * t))) + (mie / (4 * Math.PI) * lobe)) / (rayleigh + mie);
		double redden = 1 - ((c == 0 ? 0.0 : c == 1 ? 0.7 : 0.9) * t * Math.Cos(elevation));
		double share = Math.Clamp((0.5 * t) + 0.5 + theme.ComplementaryBias, 0, 1);
		double colour = theme.ComplementaryColour[c] + ((theme.SkyColour[c] - theme.ComplementaryColour[c]) * share);
		return redden * theme.SunIntensity * phase * colour;
	}

	/// <summary>The game's transmittance table: 256 steps of 7.8125 m past the start of the haze.</summary>
	private static double Through(AtmosphereInputs theme, int texel, int c)
	{
		double near = Math.Max(theme.NearDistance - theme.FoggingStart, 1), far = Math.Max(theme.FarDistance - theme.FoggingStart, near + 9);
		double nearDepth = Math.Max(theme.NearDensity, 0.01) * near, farDepth = nearDepth + (Math.Max(theme.FarDensity, 0.01) * (far - near));
		double k = Math.Log(nearDepth / farDepth) / Math.Log(near / far);
		(double rayleigh, double mie) = Beta(theme, c);
		return Math.Exp(-(rayleigh + mie) * farDepth * Math.Pow(texel * 7.8125 / far, k));
	}

	/// <summary>The game's haze over a surface: what is left of it, and the colour added.</summary>
	private static (double Left, double Added) GameHaze(AtmosphereInputs theme, double distance, double cosine, int c)
	{
		double past = distance - theme.FoggingStart;
		if (past <= 0)
		{
			return (1, 0);
		}

		double Read(double at, int width, Func<int, double> texel)
		{
			at = Math.Clamp((at * width) - 0.5, 0, width - 1);
			int low = Math.Min((int)at, width - 2);
			return texel(low) + ((texel(low + 1) - texel(low)) * (at - low));
		}

		double left = Read(past * 0.0005, 256, i => Through(theme, i, c));
		double sky = Read(Math.Clamp(cosine, 0, 1), 64, i => Sky(theme, i / 64.0, c));
		double close = theme.CloseFogColour[c];
		double fade = Math.Clamp(past * (theme.CloseFogMaxDistance > 0 ? 1 / theme.CloseFogMaxDistance : 1), 0, 1);
		return (left, (1 - left) * (close + ((sky - close) * fade)));
	}

	/// <summary>
	/// fable_atmosphere's haze with the game's table on (`fable_surface_haze` = level), term for term as the shader has it.
	/// </summary>
	private static (float Left, float Added) OurHaze(AtmosphereState state, float[] table, float level, float distance, float cosine, int c)
	{
		float past = distance - state.ScatteringMisc[0];
		if (past <= 0f)
		{
			return (1f, 0f);
		}

		const float half = 0.5f / 64f, knot = 7.8125f;
		float at = (Math.Clamp(cosine, half, 1f - half) * 64f) - 0.5f;
		int low = Math.Min((int)at, 62);
		float sky = table[(low * 4) + c] + ((table[(low * 4) + 4 + c] - table[(low * 4) + c]) * (at - low));

		float beta = state.BetaRayleigh[c] + state.BetaMie[c];
		float T(float d) => MathF.Exp(-beta * state.FogOpticalDepthAtFar * MathF.Pow(MathF.Min(d, 2000f) * state.FogRecipFarRange, state.FogExponent));
		float dl = MathF.Max(past - (0.5f * knot), 0f);
		float left = T(dl);
		if (dl < knot * 4f)
		{
			float below = MathF.Floor(dl / knot) * knot;
			left = T(below) + ((T(below + knot) - T(below)) * ((dl - below) / knot));
		}

		float close = state.FogCloseColour[c];
		float colour = close + ((sky - close) * Math.Clamp(past * state.ScatteringMisc[2], 0f, 1f));
		return (left, (1f - left) * colour * level);
	}

	private static void HoldsTheGamesFormula(Case at)
	{
		float[] table = Engine_SurfaceHaze.Table(at.State);
		AssertThat(at.State.HasFog).OverrideFailureMessage(at.Name).IsTrue();
		foreach (float distance in new[] { 5f, 20f, 40f, 75f, 150f, 300f, 600f, 1200f, 3000f })
		{
			foreach (float cosine in new[] { -0.7f, 0f, 0.35f, 0.8f, 1f })
			{
				for (int c = 0; c < 3; c++)
				{
					(double left, double added) = GameHaze(at.In, distance, cosine, c);
					(float ourLeft, float ourAdded) = OurHaze(at.State, table, 1f, distance, cosine, c);
					string where = $"{at.Name}, {distance} m, cosine {cosine}, channel {c}: the game {left:0.0000}/{added:0.0000}, ours {ourLeft:0.0000}/{ourAdded:0.0000}";

					// Past the first four steps the shader reads the curve itself, not the table's straight pieces: under half of one of its 255 steps.
					AssertThat(Math.Abs(left - ourLeft) < 0.002).OverrideFailureMessage(where).IsTrue();
					AssertThat(Math.Abs(added - ourAdded) < 0.002 + (0.004 * added)).OverrideFailureMessage(where).IsTrue();
				}
			}
		}
	}

	/// <summary>The same against Classic Godot's two tables, which follow the game's code step by step.</summary>
	private static void HoldsClassicsTables(Case at)
	{
		var frame = new float[256];
		for (int c = 0; c < 3; c++)
		{
			frame[16 + c] = at.State.BetaRayleigh[c];
			frame[20 + c] = at.State.BetaMie[c];
			frame[24 + c] = at.In.SunDirection[c];
			frame[36 + 40 + c] = at.In.SkyColour[c];
			frame[36 + 44 + c] = at.In.ComplementaryColour[c];
		}

		frame[36 + 28] = at.In.SunIntensity;
		frame[36 + 48] = at.In.ComplementaryBias;
		frame[36 + 56] = at.In.FoggingStart;
		frame[36 + 60] = at.In.NearDistance;
		frame[36 + 64] = at.In.NearDensity;
		frame[36 + 68] = at.In.FarDistance;
		frame[36 + 72] = at.In.FarDensity;

		byte[] Filled(string fill, string into)
		{
			const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
			Type classic = typeof(Engine_ClassicAtmosphere);
			classic.GetMethod(fill, Hidden)!.Invoke(null, new object[] { frame });
			return (byte[])classic.GetField(into, Hidden)!.GetValue(null)!;
		}

		float[] table = Engine_SurfaceHaze.Table(at.State);
		byte[] sky = Filled("FillInScattering", "_inScattering"), through = Filled("FillExtinction", "_extinction");
		for (int i = 0; i < 64; i++)
		{
			for (int c = 0; c < 3; c++)
			{
				float classic = (float)BitConverter.ToHalf(sky, (i * 8) + (c * 2));
				AssertThat(Math.Abs(classic - table[(i * 4) + c]) <= 1e-5f + (0.002f * classic))
					.OverrideFailureMessage($"{at.Name}, sky texel {i}, channel {c}: Classic {classic}, ours {table[(i * 4) + c]}").IsTrue();
			}
		}

		for (int i = 0; i < 256; i++)
		{
			for (int c = 0; c < 3; c++)
			{
				double step = Through(at.In, i, c) * 255.0;
				AssertThat(step - through[(i * 4) + c] is > -0.02 and < 1.02)
					.OverrideFailureMessage($"{at.Name}, distance texel {i}, channel {c}: Classic {through[(i * 4) + c]}, the formula {step:0.00}").IsTrue();
			}
		}
	}

	[TestCase]
	public void AMadeUpThemeGivesTheGamesHaze()
	{
		var theme = new SkyTheme
		{
			SunIntensity = 12f, Rayleigh = 1.3f, Mie = 0.7f, ComplementaryBias = 0.1f,
			HasFoggingStart = true, FoggingStart = 12f, HasCloseFogMaxDistance = true, CloseFogMaxDistance = 90f,
			HasNearDistance = true, NearDistance = 30f, HasNearDensity = true, NearDensity = 0.4f,
			HasFarDistance = true, FarDistance = 700f, HasFarDensity = true, FarDensity = 0.25f, HasFogColour = true,
		};
		new[] { 0.3f, 0.5f, 0.9f }.CopyTo(theme.SkyColour, 0);
		new[] { 0.6f, 0.5f, 0.3f }.CopyTo(theme.ComplementaryColour, 0);
		new[] { 0.2f, 0.25f, 0.2f }.CopyTo(theme.FogColour, 0);
		foreach (float hour in Hours)
		{
			Case at = Of("made-up", theme, hour);
			HoldsTheGamesFormula(at);
			HoldsClassicsTables(at);
		}
	}

	[TestCase]
	[RequireGodotRuntime] // Engine_SkyEnvironment holds StringNames
	public void TenLevelsOfFable2GiveTheGamesHaze() => TenLevels("Fable2", "worlds/albion/", Fable2Levels, Refii.Core.Engine_Title.Fable2);

	[TestCase]
	[RequireGodotRuntime] // Engine_SkyEnvironment holds StringNames
	public void TenLevelsOfFable3GiveTheGamesHaze() => TenLevels("Fable3", "worlds/fable3/", Fable3Levels, Refii.Core.Engine_Title.Fable3);

	private static void TenLevels(string game, string worlds, string[] levels, Refii.Core.Engine_Title title)
	{
		if (DataFolder(game) is not { } data)
		{
			Console.WriteLine($"[haze] no {game} files beside this tree: its levels were not checked");
			return;
		}

		using BnkFileSystem files = BnkFileSystem.Mount(data);
		byte[]? Read(string path) => files.TryGetFile(path, out BnkFile file) ? file.ReadAllBytes() : null;
		int held = 0;
		foreach (string level in levels)
		{
			List<byte[]> themes = Engine_SkyEnvironment.BuildGdbChain($"{worlds}{level}/defaultscenario/defaultscenario.gdb", Read, title);
			foreach (float hour in Hours)
			{
				AssertThat(Engine_ThemeTimeline.TryExtractSkyBlended(themes, hour / 24f, out SkyTheme theme))
					.OverrideFailureMessage($"{game} {level} has no sky theme").IsTrue();
				Case at = Of($"{game} {level}", theme, hour);
				HoldsTheGamesFormula(at);
				HoldsClassicsTables(at);
			}

			held++;
		}

		AssertThat(held).IsEqual(10);
	}

	/// <summary>The game's data folder beside this tree or in its package; null without one.</summary>
	private static string? DataFolder(string game)
	{
		string data = Path.Combine("assets", game, "game", "data");
		string root = RepoSourceHelper.RepoRoot, packages = Path.Combine(root, "out", "package");
		return new[] { root }.Concat(Directory.Exists(packages) ? Directory.GetDirectories(packages) : Array.Empty<string>())
			.Select(at => Path.Combine(at, data)).FirstOrDefault(at => File.Exists(Path.Combine(at, "levels.bnk")));
	}
}
