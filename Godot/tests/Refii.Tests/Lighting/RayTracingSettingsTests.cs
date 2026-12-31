namespace Refii.Tests.Lighting;

using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Core;
using Refii.Game;
using Refii.Launcher.Core;
using Refii.Lighting;

/// <summary>The ray tracing menu's rules: what is asked for, what the card can do, what is drawn and which driver starts.</summary>
[TestSuite]
public class RayTracingSettingsTests
{
    private static readonly Engine_RayTracing.Availability Supported = new(Engine_RayTracing.Support.Supported, "Card");
    private static readonly Engine_RayTracing.Availability NoHardware = new(Engine_RayTracing.Support.NoHardware, "Card");
    private static readonly Engine_RayTracing.Availability Unknown = new(Engine_RayTracing.Support.Unknown, "Card");

    private static Dictionary<string, string> Config(params (string Key, string Value)[] pairs)
    {
        var config = new Dictionary<string, string>();
        foreach ((string key, string value) in pairs)
        {
            config[key] = value;
        }
        return config;
    }

    [TestCase]
    public void TestOffByDefaultAndDefaultsAreAmdAndOurOwnDenoiser()
    {
        Engine_RayTracing.Settings settings = Engine_RayTracing.Settings.FromValues(Config());
        AssertThat(settings.PathTracing).IsFalse();
        AssertThat(settings.Denoiser).IsEqual("standard");
        AssertThat(settings.Upscaler).IsEqual("fsr3");
        AssertThat(settings.ScalePercent).IsEqual(67);
        AssertThat(Engine_RayTracing.Resolve(settings, Supported, lookAllowed: true))
            .IsEqual(Engine_RayTracing.Effective.Raster);
    }

    [TestCase]
    public void TestPathTracingUsesOidnAndFsr3NeverDlss()
    {
        foreach (string denoiser in new[] { "standard", "temporal", "off", "dlss", "1" })
        {
            foreach (string upscaler in new[] { "fsr3", "off", "dlss", "6" })
            {
                Engine_RayTracing.Effective effective = Engine_RayTracing.Resolve(
                    Engine_RayTracing.Settings.FromValues(Config(
                        ("ray_tracing", "path"), ("rt_denoiser", denoiser), ("rt_upscaler", upscaler))),
                    Supported,
                    lookAllowed: true);
                AssertThat(effective.PathTracing).IsTrue();
                AssertThat(effective.Denoiser).IsNotEqual(1);
                AssertThat(effective.ScalingMode).IsNotEqual(6);
            }
        }
    }

    [TestCase]
    public void TestTemporalDenoiserAsksForFsr3AsItsScalingMode()
    {
        Engine_RayTracing.Effective effective = Engine_RayTracing.Resolve(
            Engine_RayTracing.Settings.FromValues(Config(
                ("ray_tracing", "path"), ("rt_denoiser", "temporal"), ("rt_upscaler", "off"), ("rt_render_scale", "50"))),
            Supported,
            lookAllowed: true);
        AssertThat(effective.Denoiser).IsEqual(Engine_RayTracing.DenoiserOidnTemporal);
        AssertThat(effective.ScalingMode).IsEqual(Engine_RayTracing.ScalingFsr3);
        AssertThat(effective.Scale).IsEqual(0.5f);
    }

    [TestCase]
    public void TestStandardDenoiserWithoutUpscalerScalesPlainly()
    {
        Engine_RayTracing.Effective effective = Engine_RayTracing.Resolve(
            Engine_RayTracing.Settings.FromValues(Config(("ray_tracing", "path"), ("rt_upscaler", "off"))),
            Supported,
            lookAllowed: true);
        AssertThat(effective.Denoiser).IsEqual(Engine_RayTracing.DenoiserOidn);
        AssertThat(effective.ScalingMode).IsEqual(Engine_RayTracing.ScalingBilinear);
    }

    [TestCase]
    public void TestScaleIsClamped()
    {
        AssertThat(Engine_RayTracing.Settings.FromValues(Config(("rt_render_scale", "5"))).ScalePercent).IsEqual(33);
        AssertThat(Engine_RayTracing.Settings.FromValues(Config(("rt_render_scale", "200"))).ScalePercent).IsEqual(100);
    }

    [TestCase]
    public void TestAskedForWithoutHardwareDrawsRasterAndSaysWhy()
    {
        Engine_RayTracing.Effective effective = Engine_RayTracing.Resolve(
            Engine_RayTracing.Settings.FromValues(Config(("ray_tracing", "path"))), NoHardware, lookAllowed: true);
        AssertThat(effective.PathTracing).IsFalse();
        AssertThat(effective.WhyNot).Contains("no ray tracing");
    }

    [TestCase]
    public void TestClassicLookDrawsRaster()
    {
        Engine_RayTracing.Effective effective = Engine_RayTracing.Resolve(
            Engine_RayTracing.Settings.FromValues(Config(("ray_tracing", "path"))), Supported, lookAllowed: false);
        AssertThat(effective.PathTracing).IsFalse();
        AssertThat(effective.WhyNot).IsEqual(Engine_RayTracing.ClassicReason);
    }

    [TestCase]
    public void TestRowsAreLockedWithAReason()
    {
        Dictionary<string, string> off = Config();
        Dictionary<string, string> on = Config(("ray_tracing", "path"));
        Dictionary<string, string> temporal = Config(("ray_tracing", "path"), ("rt_denoiser", "temporal"));

        // No ray tracing on the card: every row, with the card's name.
        foreach (string key in Engine_RayTracing.Keys)
        {
            AssertThat(Engine_RayTracing.LockReason(key, on, NoHardware, true)).Contains("Card");
        }

        // Supported, off: the switch is free, its three rows wait for it.
        AssertThat(Engine_RayTracing.LockReason("ray_tracing", off, Supported, true)).IsNull();
        AssertThat(Engine_RayTracing.LockReason("rt_denoiser", off, Supported, true)).IsEqual("Turn on ray tracing first.");

        // On: all free, but the temporal denoiser replaces the upscaler.
        AssertThat(Engine_RayTracing.LockReason("rt_denoiser", on, Supported, true)).IsNull();
        AssertThat(Engine_RayTracing.LockReason("rt_upscaler", on, Supported, true)).IsNull();
        AssertThat(Engine_RayTracing.LockReason("rt_upscaler", temporal, Supported, true)).IsNotNull();
        AssertThat(Engine_RayTracing.LockReason("rt_render_scale", temporal, Supported, true)).IsNull();

        // Not checked yet (Direct3D 12 launcher): the switch may be turned on.
        AssertThat(Engine_RayTracing.LockReason("ray_tracing", off, Unknown, true)).IsNull();
        AssertThat(Engine_RayTracing.LockReason("ray_tracing", off, Supported, false)).IsEqual(Engine_RayTracing.ClassicReason);
        AssertThat(Engine_RayTracing.LockReason("max_fps", off, NoHardware, true)).IsNull();
    }

    [TestCase]
    public void TestWindowsKeepsDirect3D12UntilRayTracingIsOn()
    {
        AssertThat(GameChildProcess.ResolveRenderingDriver(Config(), isWindows: true, rayTracing: Unknown)).IsEqual("d3d12");
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path")), isWindows: true, rayTracing: Unknown)).IsEqual("vulkan");
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path")), isWindows: true,
            rayTracing: new Engine_RayTracing.Availability(Engine_RayTracing.Support.NeedsVulkan, "Card"))).IsEqual("vulkan");
    }

    [TestCase]
    public void TestWindowsStaysOnDirect3D12WithClassicOrNoHardware()
    {
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path"), ("lighting_model", "classic")), isWindows: true, rayTracing: Unknown)).IsEqual("d3d12");
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path")), isWindows: true, rayTracing: NoHardware)).IsEqual("d3d12");
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path")), isWindows: false, isMacOS: true, rayTracing: Unknown)).IsEqual("metal");
    }

    [TestCase]
    public void TestCheckRecordCountsOnlyForTheSameCard()
    {
        string record = Engine_RayTracing.FormatRecord(Supported);
        AssertThat(Engine_RayTracing.ParseRecord(record, "Card").State).IsEqual(Engine_RayTracing.Support.NeedsVulkan);
        AssertThat(Engine_RayTracing.ParseRecord(record, "Other card").State).IsEqual(Engine_RayTracing.Support.Unknown);
        AssertThat(Engine_RayTracing.ParseRecord(Engine_RayTracing.FormatRecord(NoHardware), "Card").State)
            .IsEqual(Engine_RayTracing.Support.NoHardware);
        AssertThat(Engine_RayTracing.ParseRecord(null, "Card").State).IsEqual(Engine_RayTracing.Support.Unknown);
        AssertThat(Engine_RayTracing.ParseRecord("garbage", "Card").State).IsEqual(Engine_RayTracing.Support.Unknown);
    }

    [TestCase]
    public void TestTheFourSettingsAreDefinedAndPlaced()
    {
        foreach (string key in Engine_RayTracing.Keys)
        {
            AssertThat(RuntimeCVarSet.TryGet(key, out RuntimeCVarDefinition? definition)).IsTrue();
            AssertThat(SettingMetadata.HasExplicit(key)).IsTrue();
            SettingPresentation meta = SettingMetadata.Classify(definition!);
            AssertThat(meta.Tab).IsEqual(SettingsTab.Graphics);
            AssertThat(meta.Section).IsEqual(SettingMetadata.RayTracingSection);
            AssertThat((definition!.AllowedValues ?? string.Empty).Contains("dlss", System.StringComparison.OrdinalIgnoreCase)).IsFalse();
        }
    }

    /// <summary>4.8-refii1 has no shade fill: a switch that does nothing is not shown. The key keeps its value in the file.</summary>
    [TestCase]
    public void TestShadeFillIsShownOnlyOnAnEngineThatHasIt()
    {
        SettingCapabilities? before = SettingMetadata.CapabilitiesOverride;
        SettingMetadata.CapabilitiesOverride = SettingMetadata.DesktopForwardPlus;
        try
        {
            AssertThat(RuntimeCVarSet.TryGet(Engine_RayTracing.ShadeFillKey, out RuntimeCVarDefinition? fill)).IsTrue();
            AssertThat(RuntimeCVarSet.TryGet(Engine_RayTracing.ScaleKey, out RuntimeCVarDefinition? scale)).IsTrue();
            foreach (bool has in new[] { true, false })
            {
                Engine_RayTracing.SetEngineHasShadeFillForTests(has);
                AssertThat(RuntimeConfig.ShouldShowCVar(fill!)).IsEqual(has);
                AssertThat(RuntimeConfig.ShouldWriteCVar(fill!)).IsTrue();
                AssertThat(RuntimeConfig.ShouldShowCVar(scale!)).IsTrue();
            }
        }
        finally
        {
            Engine_RayTracing.SetEngineHasShadeFillForTests(null);
            SettingMetadata.CapabilitiesOverride = before;
        }
    }

    /// <summary>
    /// project.godot states settings that only a newer engine has, and HasSetting is true for them on every
    /// engine: what counts is whether the engine itself defines one.
    /// </summary>
    [TestCase]
    [RequireGodotRuntime]
    public void TestASettingOnlyTheProjectStatesIsNotTheEngines()
    {
        const string Foreign = "rendering/pathtracing/refii_test_only";
        Godot.ProjectSettings.SetSetting(Foreign, true);
        try
        {
            AssertThat(Godot.ProjectSettings.HasSetting(Foreign)).IsTrue();
            AssertThat(Refii.Core.Engine_EngineSettings.Has(Foreign)).IsFalse();
            AssertThat(Refii.Core.Engine_EngineSettings.Has("rendering/viewport/hdr_2d")).IsTrue();
            AssertThat(Refii.Core.Engine_EngineSettings.Has("rendering/viewport/refii_no_such_setting")).IsFalse();
        }
        finally
        {
            Godot.ProjectSettings.SetSetting(Foreign, default);
        }
    }

    [TestCase]
    public void TestShadeFillIsOnByDefaultAndOnlyWhileTracing()
    {
        Engine_RayTracing.Settings byDefault = Engine_RayTracing.Settings.FromValues(Config(("ray_tracing", "path")));
        AssertThat(byDefault.ShadeFill).IsTrue();
        AssertThat(Engine_RayTracing.Resolve(byDefault, Supported, lookAllowed: true).ShadeFill).IsTrue();
        Engine_RayTracing.Settings off = Engine_RayTracing.Settings.FromValues(
            Config(("ray_tracing", "path"), ("rt_shade_fill", "false")));
        AssertThat(off.ShadeFill).IsFalse();
        AssertThat(Engine_RayTracing.Resolve(off, Supported, lookAllowed: true).ShadeFill).IsFalse();
        AssertThat(Engine_RayTracing.Resolve(off, Supported, lookAllowed: true).PathTracing).IsTrue();

        // Raster never carries it, whatever the key says.
        AssertThat(Engine_RayTracing.Effective.Raster.ShadeFill).IsFalse();
        AssertThat(Engine_RayTracing.Resolve(byDefault, NoHardware, lookAllowed: true).ShadeFill).IsFalse();

        // The engine settings: the game's values while tracing with the fill, the engine's defaults otherwise.
        AssertThat(Engine_RayTracing.ShadeFillValues(traces: true, shadeFill: true))
            .IsEqual((true, Engine_RayTracing.ShadeFillReachMetres, true));
        AssertThat(Engine_RayTracing.ShadeFillValues(traces: true, shadeFill: false)).IsEqual((false, 0f, false));
        AssertThat(Engine_RayTracing.ShadeFillValues(traces: false, shadeFill: true)).IsEqual((false, 0f, false));
        AssertThat(Engine_RayTracing.ShadeFillReachMetres).IsGreater(0f);

        // The row waits for the switch like the others.
        AssertThat(Engine_RayTracing.LockReason("rt_shade_fill", Config(), Supported, true)).IsEqual("Turn on ray tracing first.");
        AssertThat(Engine_RayTracing.LockReason("rt_shade_fill", Config(("ray_tracing", "path")), Supported, true)).IsNull();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void TestTracedPicturesRunTheShadersLightFunctions()
    {
        // Without it lamps shine through walls: their static shadows are only looked up in light().
        AssertThat(Godot.ProjectSettings.GetSetting("rendering/pathtracing/use_light_functions").AsBool()).IsTrue();
    }

    [TestCase]
    public void TestFsr3CountsAsTemporalForTheMipBias()
    {
        float bias = GameWindowSettings.ResolveTextureMipmapBias(
            0f, 0.5f, (Godot.Viewport.Scaling3DModeEnum)Engine_RayTracing.ScalingFsr3, useTaa: false);
        AssertThat(bias).IsEqual(0f);
    }

    [TestCase]
    public void TestTheParkedExperimentsKeysAreNotRead()
    {
        // One set of names: path_tracing and its bounces and samples never shipped.
        Engine_RayTracing.Settings settings = Engine_RayTracing.Settings.FromValues(Config(
            ("path_tracing", "true"), ("path_tracing_bounces", "8"), ("path_tracing_samples", "4")));
        AssertThat(settings.PathTracing).IsFalse();
        foreach (string key in new[] { "path_tracing", "path_tracing_bounces", "path_tracing_samples" })
        {
            AssertThat(Engine_RayTracing.IsKey(key)).IsFalse();
            AssertThat(RuntimeCVarSet.TryGet(key, out _)).IsFalse();
        }
    }

    [TestCase]
    public void TestAnAnswerReadFromTheRecordIsAskedForAgain()
    {
        // The Windows launcher: "not checked yet" before the game's first Vulkan start, and what
        // that start wrote afterwards, without restarting the launcher.
        var memory = new Engine_RayTracing.ProbeMemory();
        int looks = 0;
        string? record = null;
        Engine_RayTracing.ProbeAnswer Look()
        {
            looks++;
            return new Engine_RayTracing.ProbeAnswer(Engine_RayTracing.ParseRecord(record, "Card"), FromRecord: true);
        }

        AssertThat(memory.Ask(Look).State).IsEqual(Engine_RayTracing.Support.Unknown);
        AssertThat(memory.ReadsRecord).IsTrue();
        record = Engine_RayTracing.FormatRecord(NoHardware);
        Engine_RayTracing.Availability after = memory.Ask(Look);
        AssertThat(after.State).IsEqual(Engine_RayTracing.Support.NoHardware);
        AssertThat(looks).IsEqual(2);

        // So the rows grey out and the next start is Direct3D 12 again.
        AssertThat(after.CanTurnOn).IsFalse();
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path")), isWindows: true, rayTracing: after)).IsEqual("d3d12");
    }

    [TestCase]
    public void TestAnAnswerFromTheDeviceIsKept()
    {
        var memory = new Engine_RayTracing.ProbeMemory();
        int looks = 0;
        Engine_RayTracing.ProbeAnswer Look()
        {
            looks++;
            return new Engine_RayTracing.ProbeAnswer(Supported, FromRecord: false);
        }

        AssertThat(memory.Ask(Look)).IsEqual(Supported);
        AssertThat(memory.Ask(Look)).IsEqual(Supported);
        AssertThat(looks).IsEqual(1);
        AssertThat(memory.ReadsRecord).IsFalse();
    }

    [TestCase]
    public void TestCheckRecordIgnoresCaseAndOuterSpacesOfTheCardName()
    {
        string record = Engine_RayTracing.FormatRecord(
            new Engine_RayTracing.Availability(Engine_RayTracing.Support.NoHardware, "NVIDIA GeForce GTX 1060 "));
        AssertThat(Engine_RayTracing.ParseRecord(record, " nvidia geforce gtx 1060").State)
            .IsEqual(Engine_RayTracing.Support.NoHardware);
    }

    [TestCase]
    public void TestNothingIsTracedBehindTheLoadCover()
    {
        Engine_RayTracing.Effective traced = Engine_RayTracing.Resolve(
            Engine_RayTracing.Settings.FromValues(Config(("ray_tracing", "path"))), Supported, lookAllowed: true);
        AssertThat(traced.PathTracing).IsTrue();

        // The viewport's scale and the environment follow one rule: the world is shown.
        foreach (bool settled in new[] { false, true })
        {
            bool worldShown = GameWorld.ShouldEnableWorldQualityAndEffects(
                hasActiveWorld: true, coverHeld: true, readyForWarmupAndSettle: settled);
            AssertThat(Engine_RayTracing.TracesNow(traced, worldShown)).IsEqual(settled);
        }

        AssertThat(Engine_RayTracing.TracesNow(traced, GameWorld.ShouldEnableWorldQualityAndEffects(true, false, false))).IsTrue();
        AssertThat(Engine_RayTracing.TracesNow(traced, GameWorld.ShouldEnableWorldQualityAndEffects(false, false, false))).IsFalse();
        AssertThat(Engine_RayTracing.TracesNow(Engine_RayTracing.Effective.Raster, worldShown: true)).IsFalse();
    }

    [TestCase]
    public void TestTheLookIsAskedOfTheRendererModeAsTheGameDecidesIt()
    {
        AssertThat(Engine_RendererMode.RayTracingAllowedFor(Config(), Engine_Title.Fable2)).IsTrue();
        AssertThat(Engine_RendererMode.RayTracingAllowedFor(Config(("lighting_model", "classic")), Engine_Title.Fable2)).IsFalse();
        AssertThat(Engine_RendererMode.RayTracingAllowedFor(Config(("lighting_model", "\"fable\"")), Engine_Title.Fable2)).IsFalse();

        // A title without Classic shaders draws Modern whatever is asked, so it may be traced and starts on Vulkan.
        Dictionary<string, string> classicAsked = Config(("ray_tracing", "path"), ("lighting_model", "classic"));
        AssertThat(Engine_RendererMode.RayTracingAllowedFor(classicAsked, Engine_Title.Fable3)).IsTrue();
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            classicAsked, isWindows: true, rayTracing: Unknown, title: Engine_Title.Fable3)).IsEqual("vulkan");
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            classicAsked, isWindows: true, rayTracing: Unknown, title: Engine_Title.Fable2)).IsEqual("d3d12");
    }

    // ==================== HDR WHILE TRACING ====================

    [TestCase]
    public void TestRayTracingAndHdrMayBothBeOn()
    {
        // Set in the panel: Windows starts with Vulkan as with ray tracing alone, whatever the player's driver.
        Dictionary<string, string> both = Config(("ray_tracing", "path"), ("hdr_output", "true"));
        foreach (Engine_RayTracing.Availability availability in new[]
        {
            Unknown, new Engine_RayTracing.Availability(Engine_RayTracing.Support.NeedsVulkan, "Card"),
        })
        {
            AssertThat(Engine_RayTracing.WantsVulkanOnWindows(both, availability, lookAllowed: true)).IsTrue();
            AssertThat(GameChildProcess.ResolveRenderingDriver(both, isWindows: true, rayTracing: availability)).IsEqual("vulkan");
        }

        // The game window still asks for HDR, and the picture is traced.
        AssertThat(GameWindowSettings.FromValues(both, "refii.toml").Hdr).IsTrue();
        AssertThat(Engine_RayTracing.Resolve(Engine_RayTracing.Settings.FromValues(both), Supported, lookAllowed: true).PathTracing)
            .IsTrue();

        // Where Vulkan has HDR output the HDR row says nothing; before the first Vulkan start it says a check is coming.
        AssertThat(Engine_RayTracing.HdrNote(both, Unknown, true, isWindows: true, vulkanHdr: true)).IsNull();
        AssertThat(Engine_RayTracing.HdrNote(both, Unknown, true, isWindows: true, vulkanHdr: null))
            .IsEqual(Engine_RayTracing.HdrNotCheckedReason);
    }

    [TestCase]
    public void TestAVulkanStartWithoutHdrIsStillTracedAndKeepsTheSavedSetting()
    {
        Dictionary<string, string> both = Config(("ray_tracing", "path"), ("hdr_output", "true"));
        var needsVulkan = new Engine_RayTracing.Availability(Engine_RayTracing.Support.NeedsVulkan, "Card");

        // The driver without HDR output is a no whatever the screen; an SDR screen alone says nothing about Vulkan.
        AssertThat(Engine_RayTracing.HdrFromDevice(driverHasHdrOutput: false, windowSupportsHdr: false)).IsEqual(false);
        AssertThat(Engine_RayTracing.HdrFromDevice(driverHasHdrOutput: true, windowSupportsHdr: true)).IsEqual(true);
        AssertThat(Engine_RayTracing.HdrFromDevice(driverHasHdrOutput: true, windowSupportsHdr: false)).IsNull();

        // HDR is not a reason to leave Vulkan or to stop tracing, also at the next start.
        AssertThat(GameChildProcess.ResolveRenderingDriver(both, isWindows: true, rayTracing: needsVulkan)).IsEqual("vulkan");
        AssertThat(Engine_RayTracing.Resolve(Engine_RayTracing.Settings.FromValues(both), Supported, lookAllowed: true).PathTracing)
            .IsTrue();

        // The HDR row gives the reason, and nothing was written to the config for it.
        string? note = Engine_RayTracing.HdrNote(both, needsVulkan, true, isWindows: true, vulkanHdr: false);
        AssertThat(note).IsEqual(Engine_RayTracing.HdrNotAvailableReason);
        AssertThat(note!).Contains("not available with Vulkan");
        AssertThat(both["hdr_output"]).IsEqual("true");
        AssertThat(both.Count).IsEqual(2);

        // No note where the rule does not apply: other systems, HDR off, ray tracing off, or a card that keeps Direct3D 12.
        AssertThat(Engine_RayTracing.HdrNote(both, needsVulkan, true, isWindows: false, vulkanHdr: false)).IsNull();
        AssertThat(Engine_RayTracing.HdrNote(Config(("ray_tracing", "path")), needsVulkan, true, true, false)).IsNull();
        AssertThat(Engine_RayTracing.HdrNote(Config(("hdr_output", "true")), needsVulkan, true, true, false)).IsNull();
        AssertThat(Engine_RayTracing.HdrNote(both, NoHardware, true, true, false)).IsNull();
        AssertThat(Engine_RayTracing.HdrNote(both, needsVulkan, lookAllowed: false, true, false)).IsNull();
    }

    [TestCase]
    public void TestAHandEditedFileWithBothOnIsTraced()
    {
        // Written by hand, with every spelling the file allows and the player's driver either way.
        foreach (string driver in new[] { "d3d12", "vulkan" })
        {
            foreach (string hdr in new[] { "true", "\"true\"", "1" })
            {
                Dictionary<string, string> edited = Config(
                    ("ray_tracing", "path"), ("hdr_output", hdr), ("rendering_driver", driver));
                AssertThat(GameChildProcess.ResolveRenderingDriver(edited, isWindows: true, rayTracing: Unknown))
                    .IsEqual("vulkan");
                AssertThat(Engine_RayTracing.Resolve(
                    Engine_RayTracing.Settings.FromValues(edited), Supported, lookAllowed: true).PathTracing).IsTrue();
                AssertThat(edited["hdr_output"]).IsEqual(hdr);
            }
        }

        // Without ray tracing, or on a card without it, the older rule stands: HDR on Windows is Direct3D 12.
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("hdr_output", "true"), ("rendering_driver", "vulkan")), isWindows: true, rayTracing: Unknown)).IsEqual("d3d12");
        AssertThat(GameChildProcess.ResolveRenderingDriver(
            Config(("ray_tracing", "path"), ("hdr_output", "true"), ("rendering_driver", "vulkan")),
            isWindows: true, rayTracing: NoHardware)).IsEqual("d3d12");
    }

    [TestCase]
    public void TestTheHdrFindingIsRecordedAndReadBackByTheLauncher()
    {
        // The record: a third line when the Vulkan start could tell, none when it could not.
        AssertThat(Engine_RayTracing.FormatRecord(Supported, hdr: false)).IsEqual("adapter=Card\nsupported=true\nhdr=false\n");
        AssertThat(Engine_RayTracing.FormatRecord(Supported)).IsEqual("adapter=Card\nsupported=true\n");
        AssertThat(Engine_RayTracing.ParseRecordHdr(Engine_RayTracing.FormatRecord(Supported, false), "Card")).IsEqual(false);
        AssertThat(Engine_RayTracing.ParseRecordHdr(Engine_RayTracing.FormatRecord(Supported, true), " card ")).IsEqual(true);
        AssertThat(Engine_RayTracing.ParseRecordHdr(Engine_RayTracing.FormatRecord(Supported), "Card")).IsNull();
        AssertThat(Engine_RayTracing.ParseRecordHdr(Engine_RayTracing.FormatRecord(Supported, false), "Other card")).IsNull();
        AssertThat(Engine_RayTracing.ParseRecordHdr(null, "Card")).IsNull();
        // The HDR line does not disturb the ray tracing answer, and a record from before it still reads.
        AssertThat(Engine_RayTracing.ParseRecord(Engine_RayTracing.FormatRecord(Supported, false), "Card").State)
            .IsEqual(Engine_RayTracing.Support.NeedsVulkan);
        AssertThat(Engine_RayTracing.ParseRecord("adapter=Card\nsupported=false\n", "Card").State)
            .IsEqual(Engine_RayTracing.Support.NoHardware);

        // The Windows launcher, open while the game it started on Vulkan writes the record.
        Dictionary<string, string> both = Config(("ray_tracing", "path"), ("hdr_output", "true"));
        var memory = new Engine_RayTracing.ProbeMemory();
        string? record = null;
        Engine_RayTracing.ProbeAnswer Look() => new(
            Engine_RayTracing.ParseRecord(record, "Card"), FromRecord: true, Engine_RayTracing.ParseRecordHdr(record, "Card"));

        Engine_RayTracing.Availability before = memory.Ask(Look);
        AssertThat(memory.Hdr).IsNull();
        AssertThat(Engine_RayTracing.HdrNote(both, before, true, isWindows: true, memory.Hdr))
            .IsEqual(Engine_RayTracing.HdrNotCheckedReason);

        record = Engine_RayTracing.FormatRecord(Supported, Engine_RayTracing.HdrFromDevice(false, false));
        Engine_RayTracing.Availability after = memory.Ask(Look);
        AssertThat(after.State).IsEqual(Engine_RayTracing.Support.NeedsVulkan);
        AssertThat(memory.Hdr).IsEqual(false);
        AssertThat(Engine_RayTracing.HdrNote(both, after, true, isWindows: true, memory.Hdr))
            .IsEqual(Engine_RayTracing.HdrNotAvailableReason);
        // The next start is Vulkan again and traced: ray tracing is honoured, HDR is what is withheld.
        AssertThat(GameChildProcess.ResolveRenderingDriver(both, isWindows: true, rayTracing: after)).IsEqual("vulkan");

        // A Vulkan process keeps what its own device said.
        var own = new Engine_RayTracing.ProbeMemory();
        own.Ask(() => new Engine_RayTracing.ProbeAnswer(Supported, FromRecord: false, Hdr: true));
        AssertThat(own.Hdr).IsEqual(true);
        own.Ask(() => new Engine_RayTracing.ProbeAnswer(Supported, FromRecord: false, Hdr: false));
        AssertThat(own.Hdr).IsEqual(true);
    }

    [TestCase]
    public void TestNoNvidiaModeIsWrittenWithHdrOnEither()
    {
        foreach (string hdr in new[] { "true", "false" })
        {
            foreach (string denoiser in new[] { "standard", "temporal", "off", "dlss", "1" })
            {
                foreach (string upscaler in new[] { "fsr3", "off", "dlss", "6" })
                {
                    Engine_RayTracing.Effective effective = Engine_RayTracing.Resolve(
                        Engine_RayTracing.Settings.FromValues(Config(
                            ("ray_tracing", "path"), ("hdr_output", hdr), ("rt_denoiser", denoiser), ("rt_upscaler", upscaler))),
                        Supported,
                        lookAllowed: true);
                    AssertThat(effective.Denoiser).IsNotEqual(1);
                    AssertThat(effective.ScalingMode).IsNotEqual(6);
                }
            }
        }
    }
}
