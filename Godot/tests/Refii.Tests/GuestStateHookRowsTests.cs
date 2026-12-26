namespace Refii.Tests;

using System;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// The Fable 2 hooks that take world state at the game's own functions: each is named once in the
/// title update's config and once in the disc's, at the address proven for that build, and its
/// hook source defines it. A row missing from one build leaves that build silently unhooked.
/// </summary>
[TestSuite]
public sealed class GuestStateHookRowsTests
{
    private static void AssertHooked(string hook, string tu1Address, string discAddress, string source)
    {
        string row = " = { name = \"" + hook + "\" }\n";
        string tu1 = RepoSourceHelper.ReadRepoFile("Fable2/versions/Fable2TU1/refii_config.toml");
        string disc = RepoSourceHelper.ReadRepoFile("Fable2/versions/Fable2/refii_config.toml");
        AssertThat(CountOf(tu1, "\"" + hook + "\"")).OverrideFailureMessage($"TU1 rows for {hook}").IsEqual(1);
        AssertThat(CountOf(disc, "\"" + hook + "\"")).OverrideFailureMessage($"disc rows for {hook}").IsEqual(1);
        AssertThat(tu1.Contains("\n" + tu1Address + row, StringComparison.Ordinal))
            .OverrideFailureMessage($"TU1 {hook} is not at {tu1Address}").IsTrue();
        AssertThat(disc.Contains("\n" + discAddress + row, StringComparison.Ordinal))
            .OverrideFailureMessage($"disc {hook} is not at {discAddress}").IsTrue();
        AssertThat(CountOf(tu1, "\n" + tu1Address + " = ")).OverrideFailureMessage($"TU1 rows at {tu1Address}").IsEqual(1);
        AssertThat(CountOf(disc, "\n" + discAddress + " = ")).OverrideFailureMessage($"disc rows at {discAddress}").IsEqual(1);
        AssertThat(RepoSourceHelper.ReadRepoFile(source).Contains("\nREX_EXTERN(" + hook + ") {", StringComparison.Ordinal))
            .OverrideFailureMessage($"{source} does not define {hook}").IsTrue();
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [TestCase]
    public void AnimatedMeshSetter_IsHookedInBothBuilds()
    {
        AssertHooked("rex_CECGraphicAppearanceAnimatedMesh_SetMesh", "0x8257E828", "0x82550450",
            "Fable2/src/vfs/src/hooks/animated_mesh_stated.cpp");
        AssertThat(RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/CMakeLists.txt")
            .Contains("/src/hooks/animated_mesh_stated.cpp\n", StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    public void AppearanceChangedNotice_IsHookedInBothBuilds()
    {
        AssertHooked("rex_CECGraphicAppearance_NotifyChanged", "0x825728E8", "0x82547590",
            "Fable2/src/vfs/src/hooks/entity_appearance.cpp");
    }

    [TestCase]
    public void LayerWorkers_AreHookedInBothBuilds()
    {
        AssertHooked("rex_lhWorld_ActivateLayer", "0x8231D8F0", "0x823401B0",
            "Fable2/src/vfs/src/hooks/layer_state_stated.cpp");
        AssertHooked("rex_lhWorld_DeactivateLayer", "0x8231DBE0", "0x823404A0",
            "Fable2/src/vfs/src/hooks/layer_state_stated.cpp");
        AssertThat(RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/CMakeLists.txt")
            .Contains("/src/hooks/layer_state_stated.cpp\n", StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    public void LightActiveWriters_AreHookedInBothBuilds()
    {
        const string source = "Fable2/src/vfs/src/hooks/lighting_world_hooks.cpp";
        AssertHooked("rex_CECGraphicAppearanceLight_SendActivePacket", "0x825C1DC0", "0x8255EF98", source);
        AssertHooked("rex_CECGraphicAppearanceLight_ApplyDefinition", "0x825C0CC0", "0x8255DD40", source);
        AssertHooked("rex_CECGraphicAppearanceLight_Serialize", "0x825C14B8", "0x8255E538", source);
    }

    /// <summary>
    /// Light.SetAsActive calls the packet function on its way, and both are hooked: the switch
    /// holds its scope around the game's function and states the light after it, and the packet
    /// hook states a light only outside that scope (the end of a fade out). One switch, one event;
    /// the rule itself is run by tools/tests/light_switch_scope_test.cpp.
    /// </summary>
    [TestCase]
    public void LightSwitch_IsStatedOnceNotByThePacketHookToo()
    {
        string source = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/src/hooks/lighting_world_hooks.cpp");
        string Body(string hook)
        {
            int from = source.IndexOf("\nREX_EXTERN(" + hook + ") {", StringComparison.Ordinal);
            AssertThat(from).OverrideFailureMessage($"{hook} is not defined").IsGreaterEqual(0);
            int to = source.IndexOf("\n}\n", from, StringComparison.Ordinal);
            return source.Substring(from, to - from);
        }

        string switchHook = Body("rex_CECGraphicAppearanceLight_SetAsActive");
        int scope = switchHook.IndexOf("const refii::lighting::LightSwitchScope in_switch;", StringComparison.Ordinal);
        int call = switchHook.IndexOf("__imp__rex_CECGraphicAppearanceLight_SetAsActive(ctx, base);", StringComparison.Ordinal);
        int closed = switchHook.IndexOf("\n  }\n", StringComparison.Ordinal);
        int stated = switchHook.IndexOf("EmitF2LightState(base, light, false);", StringComparison.Ordinal);
        AssertThat(scope).OverrideFailureMessage("the switch hook holds no scope").IsGreaterEqual(0);
        AssertThat(scope < call && call < closed && closed < stated)
            .OverrideFailureMessage("the switch hook must hold its scope around the game's function only, and state the light after it")
            .IsTrue();

        string packetHook = Body("rex_CECGraphicAppearanceLight_SendActivePacket");
        AssertThat(packetHook.Contains("if (refii::lighting::PacketStatesLight() &&", StringComparison.Ordinal))
            .OverrideFailureMessage("the packet hook states a light inside a switch too").IsTrue();
        AssertThat(CountOf(packetHook, "EmitF2LightState(")).IsEqual(1);

        string rule = RepoSourceHelper.ReadRepoFile("Fable2/src/vfs/include/core/light_switch_scope.h");
        AssertThat(rule.Contains("thread_local int depth = 0;", StringComparison.Ordinal)).IsTrue();
        AssertThat(rule.Contains("inline bool PacketStatesLight() { return !LightSwitchScope::Inside(); }", StringComparison.Ordinal))
            .IsTrue();
    }
}
