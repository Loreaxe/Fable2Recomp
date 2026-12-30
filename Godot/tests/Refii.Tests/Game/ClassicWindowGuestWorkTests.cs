using System;
using GdUnit4;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>
/// Work the game does only for its own picture is skipped where Godot draws in its place. In the
/// Classic window the game draws, whatever Godot's own renderer is, so none of it may be skipped there:
/// every such skip asks for a graphics system too.
/// </summary>
[TestSuite]
public sealed class ClassicWindowGuestWorkTests
{
	[TestCase("src/payload/src/core/cloth_hooks.cpp", "REX_EXTERN(rex_lhClothSim_FrameDispatch)")]
	[TestCase("Fable2/src/vfs/src/hooks/render_lodding_read.cpp", "void RefiiRenderLoddingRead(")]
	[TestCase("Fable2/src/vfs/src/hooks/anim_cloth_hooks.cpp", "REX_EXTERN(rex_lhSkinning_BuildGpuPalette)")]
	[TestCase("Fable2/src/vfs/src/hooks/anim_cloth_hooks.cpp", "REX_EXTERN(rex_lhSkeleton_FoldAndPublishPose)")]
	[TestCase("Fable2/src/vfs/src/hooks/fx_event_hooks.cpp", "REX_EXTERN(rex_CSplineParticleEmitter_vf26)")]
	[TestCase("Fable2/src/vfs/src/hooks/fx_event_hooks.cpp", "REX_EXTERN(rex_CParticleEmitter_SimulateAndWriteVB)")]
	[TestCase("Fable2/src/vfs/src/hooks/fx_event_hooks.cpp", "void RefiiEmitterLiveCount(")]
	[TestCase("Fable2/src/vfs/src/hooks/fx_event_hooks.cpp", "REX_EXTERN(rex_ParticleSubEmitter_Step)")]
	[TestCase("Fable3/src/hooks/src/render_pass_hooks.cpp", "REX_EXTERN(rex_Scene_UpdateTag34Fades) {")]
	[TestCase("Fable3/src/hooks/src/render_pass_hooks.cpp", "REX_EXTERN(rex_Scene_CollectLightsAndVis) {")]
	[TestCase("Fable3/src/hooks/src/render_pass_hooks.cpp", "REX_EXTERN(rex_Scene_PrepareWorldPasses) {")]
	[TestCase("Fable3/src/hooks/src/render_pass_hooks.cpp", "REX_EXTERN(rex_Scene_ShadowAtlas16) {")]
	[TestCase("Fable3/src/hooks/src/render_pass_hooks.cpp", "REX_EXTERN(rex_Scene_EvalAtmosphere) {")]
	[TestCase("Fable3/src/hooks/src/anim_cloth_hooks.cpp", "REX_EXTERN(rex_lhSkinning_BuildGpuPalette) {")]
	[TestCase("Fable3/src/hooks/src/anim_cloth_hooks.cpp", "REX_EXTERN(rex_lhSkeleton_PublishPose) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_ParticleQuads_WriteStream) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_ParticleTrail_WriteStream) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_ParticleDoubleTrail_WriteStream) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_ParticleEmitter_WriteStream) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_ParticleEmitter_Submit) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_CParticleEmitterInstance_vf9) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_CStandardParticleEmitterInstance_vf9) {")]
	[TestCase("Fable3/src/hooks/src/classic_particle_hooks.cpp", "REX_EXTERN(rex_CSplineParticleEmitterInstance_vf9) {")]
	[TestCase("Fable3/src/hooks/src/view_feed.cpp", "void PublishEntityStep(")]
	public void TheGamesOwnPictureKeepsItsWork(string file, string hook)
	{
		string source = RepoSourceHelper.ReadRepoFile(file);
		int at = source.IndexOf(hook, StringComparison.Ordinal);
		AssertThat(at).OverrideFailureMessage($"{hook} is not in {file}").IsGreaterEqual(0);
		int end = source.IndexOf("\n}", at, StringComparison.Ordinal);
		string body = source.Substring(at, end - at);
		AssertThat(body.Contains("refii_bridge_is_classic_renderer() == 0", StringComparison.Ordinal)).IsTrue();
		AssertThat(body.Contains("refii_bridge_guest_gpu_present() == 0", StringComparison.Ordinal))
			.OverrideFailureMessage($"{hook} is skipped while the game draws its own picture").IsTrue();
	}

	/// <summary>Fable 3's hooks that answer for its renderer, or take its work whole, leave it alone while a graphics system draws.</summary>
	[TestCase("Fable3/src/hooks/src/render_frame_hooks.cpp", "REX_EXTERN(rex_DrawScene) {", "__imp__rex_DrawScene(ctx, base);")]
	[TestCase("Fable3/src/hooks/src/world_hooks.cpp", "REX_EXTERN(rex_Decal_ExecuteRenderCommand) {", "__imp__rex_Decal_ExecuteRenderCommand(ctx, base);")]
	[TestCase("Fable3/src/hooks/src/preload_hooks.cpp", "REX_EXTERN(rex_PreloadInstance_Apply) {", "return;")]
	[TestCase("Fable3/src/hooks/src/preload_hooks.cpp", "REX_EXTERN(rex_PreloadInstance_Traverse) {", "return;")]
	public void Fable3AsksWhetherTheGameDraws(string file, string hook, string own)
	{
		string source = RepoSourceHelper.ReadRepoFile(file);
		int at = source.IndexOf(hook, StringComparison.Ordinal);
		AssertThat(at).OverrideFailureMessage($"{hook} is not in {file}").IsGreaterEqual(0);
		string body = source.Substring(at, source.IndexOf("\n}", at, StringComparison.Ordinal) - at);
		int asked = body.IndexOf("refii_bridge_guest_gpu_present() != 0) {", StringComparison.Ordinal);
		AssertThat(asked).OverrideFailureMessage($"{hook} does not ask whether the game draws").IsGreater(0);
		AssertThat(body.IndexOf(own, asked, StringComparison.Ordinal)).IsGreater(asked);
	}

	/// <summary>
	/// What the game's CPU reads of its own picture is stated to the driver before the game goes on, or it
	/// reads nothing: the brightness in every version of both games.
	/// </summary>
	[TestCase]
	public void TheGameMeasuresItsOwnPicture()
	{
		string source = RepoSourceHelper.ReadRepoFile("src/payload/src/core/exposure_hooks.cpp");
		int hook = source.IndexOf("REX_EXTERN(rex_lhPostFx_LuminanceHistogram) {", StringComparison.Ordinal);
		int asked = source.IndexOf("refii_bridge_guest_gpu_present() != 0", hook, StringComparison.Ordinal);
		int stated = source.IndexOf("refii_bridge_guest_cpu_reads_last_resolve(", hook, StringComparison.Ordinal);
		int own = source.IndexOf("__imp__rex_lhPostFx_LuminanceHistogram(ctx, base);", hook, StringComparison.Ordinal);
		AssertThat(hook).IsGreater(0);
		AssertThat(asked).IsGreater(hook);
		AssertThat(stated).IsGreater(asked);
		AssertThat(own).IsGreater(stated);
		AssertThat(RepoSourceHelper.ReadRepoFile("src/payload/CMakeLists.txt")).Contains("src/core/exposure_hooks.cpp\n");
		foreach ((string file, string at) in new[]
		{
			("Fable2/versions/Fable2/refii_config.toml", "0x822AA628"),
			("Fable2/versions/Fable2TU1/refii_config.toml", "0x822AA9A0"),
			("Fable3/versions/Fable3/refiii_config.toml", "0x82CE1F18"),
			("Fable3/versions/Fable3TU3/refiii_config.toml", "0x82D14880"),
		})
		{
			AssertThat(RepoSourceHelper.ReadRepoFile(file)).Contains(at + " = { name = \"rex_lhPostFx_LuminanceHistogram\" }");
		}
	}

	/// <summary>
	/// A driver that is missing, or finds no device it can use, never ends the start: the runtime goes on without
	/// one, and what is left is stated before the game's first thread runs. Until then the host is told neither.
	/// </summary>
	[TestCase]
	public void ADriverThatCannotStartNeverEndsTheGame()
	{
		string host = RepoSourceHelper.ReadRepoFile("src/host/refii_app.h");
		AssertThat(host).Contains("needs.graphics_optional = true;");
		int unknown = host.IndexOf("RefiiVfsSetGuestGpuPresent(-1);", StringComparison.Ordinal);
		AssertThat(unknown).IsGreater(0);
		AssertThat(host.IndexOf("LaunchTitle()", unknown, StringComparison.Ordinal)).IsGreater(unknown);
		AssertThat(RepoSourceHelper.ReadRepoFile("src/host/guest_gpu.h")).Contains("RefiiVfsSetGuestGpuPresent(present ? 1 : 0);");
	}
}
