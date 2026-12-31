namespace Refii.Tests.Launcher;

using System;
using System.Linq;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.Game;
using Refii.Launcher.Core;
using Refii.Ui;

[TestSuite]
public class ControlsSettingsTests
{
    [TestCase]
    public void TestMouseSettingsExistInControlsCategory()
    {
        RuntimeCVarDefinition? mouseInput = RuntimeCVarSet.All.FirstOrDefault(d => d.Name == "mouse_input");
        AssertThat(mouseInput).IsNotNull();
        AssertThat(mouseInput!.Category).IsEqual(RuntimeCVarsGodot.ControlsCategory);
        AssertThat(mouseInput.Type).IsEqual(RuntimeCVarType.Bool);
        AssertThat(mouseInput.DefaultValue).IsEqual("true");

        RuntimeCVarDefinition? mouseLock = RuntimeCVarSet.All.FirstOrDefault(d => d.Name == "mouse_lock");
        AssertThat(mouseLock).IsNotNull();
        AssertThat(mouseLock!.Category).IsEqual(RuntimeCVarsGodot.ControlsCategory);
        AssertThat(mouseLock.Type).IsEqual(RuntimeCVarType.Bool);
        AssertThat(mouseLock.DefaultValue).IsEqual("true");
    }

    [TestCase]
    public void TestFormatDisplayNameForMouseSettings()
    {
        RuntimeCVarDefinition? mouseInput = RuntimeCVarSet.All.FirstOrDefault(d => d.Name == "mouse_input");
        AssertThat(mouseInput).IsNotNull();
        AssertThat(RuntimeSettingsModel.FormatDisplayName(mouseInput!)).IsEqual("Mouse input");

        RuntimeCVarDefinition? mouseLock = RuntimeCVarSet.All.FirstOrDefault(d => d.Name == "mouse_lock");
        AssertThat(mouseLock).IsNotNull();
        AssertThat(RuntimeSettingsModel.FormatDisplayName(mouseLock!)).IsEqual("Mouse lock");
    }

    [TestCase]
    public void TestStickDeadzoneIsOffUntilThePlayerAsksForOne()
    {
        foreach (string key in new[] { GameInput.LeftStickDeadzoneKey, GameInput.RightStickDeadzoneKey })
        {
            RuntimeCVarDefinition? cvar = RuntimeCVarSet.All.FirstOrDefault(d => d.Name == key);
            AssertThat(cvar).IsNotNull();
            AssertThat(cvar!.DefaultValue).IsEqual("0");
            var values = new System.Collections.Generic.Dictionary<string, string>();
            AssertThat(GameInput.ResolveStickDeadzone(values, key)).IsEqual(0f);
            values[key] = "20";
            AssertThat(GameInput.ResolveStickDeadzone(values, key)).IsEqual(0.2f);
            values[key] = "400";
            AssertThat(GameInput.ResolveStickDeadzone(values, key)).IsEqual(GameInput.MaxStickDeadzone / 100f);
        }

        // Off, every value reaches the game as the pad gave it, a corner included.
        AssertThat(GameInput.WithDeadzone(311, -52, 0f)).IsEqual((311, -52));
        AssertThat(GameInput.WithDeadzone(32767, 32767, 0f)).IsEqual((32767, 32767));
    }

    [TestCase]
    public void TestStickDeadzoneIsRoundAndLosesNothingOfTheWayPastIt()
    {
        AssertThat(GameInput.WithDeadzone(4500, 4500, 0.2f)).IsEqual((0, 0));
        AssertThat(GameInput.WithDeadzone(32767, 0, 0.2f)).IsEqual((32767, 0));
        AssertThat(GameInput.WithDeadzone(0, -32767, 0.2f)).IsEqual((0, -32767));
        AssertThat(GameInput.WithDeadzone(32767, -32767, 0.2f)).IsEqual((32767, -32767));

        // Just past the edge a push starts from zero, and the direction is kept.
        (int x, int _) = GameInput.WithDeadzone(6620, 0, 0.2f);
        AssertThat(x > 0 && x < 100).IsTrue();
        (int a, int b) = GameInput.WithDeadzone(12000, 6000, 0.2f);
        AssertThat(Math.Abs(a - (2 * b)) <= 2).IsTrue();
        AssertThat(a < 12000).IsTrue();

        int last = 0;
        for (int push = 0; push <= 32767; push += 97)
        {
            (int now, int _) = GameInput.WithDeadzone(push, 0, 0.35f);
            AssertThat(now >= last).IsTrue();
            last = now;
        }
    }

    [TestCase]
    public void TestMouseZoomSensitivityCVarAndScale()
    {
        RuntimeCVarDefinition? cvar = RuntimeCVarSet.All.FirstOrDefault(d => d.Name == "mouse_zoom_sensitivity");
        AssertThat(cvar).IsNotNull();
        AssertThat(cvar!.Category).IsEqual(RuntimeCVarsGodot.ControlsCategory);
        AssertThat(cvar.Type).IsEqual(RuntimeCVarType.Bool);
        AssertThat(cvar.DefaultValue).IsEqual("true");

        AssertThat(Refii.Game.GameInput.ZoomSensitivityScale(11.278f, enabled: false)).IsEqual(1f);
        float zoomed = Refii.Game.GameInput.ZoomSensitivityScale(11.278f, enabled: true);
        float wide = Refii.Game.GameInput.ZoomSensitivityScale(60f, enabled: true);
        AssertThat(zoomed).IsGreater(0f);
        AssertThat(zoomed).IsLess(wide);
    }
}
