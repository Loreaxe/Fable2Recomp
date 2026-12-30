namespace Refii.Tests;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GdUnit4;
using Godot;
using Refii.Core;
using Refii.Gdb;
using Refii.Host;
using Refii.Level;
using Refii.Lighting;
using static GdUnit4.Assertions;

/// <summary>
/// Headless unit tests for P1.5A/B: ABI struct sizes, <see cref="InitialActive"/> == false
/// light placement retention in Modern vs Classic, active-vs-inactive clustering isolation,
/// <see cref="Engine_LevelLights.ClusterActiveState"/> multi-member toggles, and
/// <see cref="Engine_SnowPushes"/> push clock expiry math.
/// </summary>
[TestSuite]
public sealed class P1LightToggleAndSnowPushTests
{
    private static uint FloatBits(float v) => unchecked((uint)BitConverter.SingleToInt32Bits(v));

    [AfterTest]
    public void Cleanup()
    {
        Engine_RendererMode.ResetForTest();
        Engine_LevelLights.ResetRuntimeLightIndex();
        Engine_LevelLights.ForgetKeptLightStatesForTest();
        Engine_LevelFx.ClearCaches();
    }

    [TestCase]
    public void HostBridgeAbiAndStructLayouts_MatchNativeP15A()
    {
        AssertThat(HostBridge.ExpectedAbiVersion).IsGreaterEqual(251);
        AssertThat(Marshal.SizeOf<HostBridge.LightStateChangeEvent>()).IsEqual(28);
        AssertThat(Marshal.SizeOf<HostBridge.SnowPushEvent>()).IsEqual(292);
        var slots = new float[72];
        slots[3] = 10.0f;
        slots[7] = 14.5f;
        slots[11] = 12.0f;
        float maxEnd = Engine_SnowPushes.ComputeMaxPushEnd(slots);
        AssertThat(maxEnd).IsEqual(14.5f);
        float clock = 12.0f;
        AssertThat(Engine_SnowPushes.AdvanceClockAndCheckExpired(ref clock, maxEnd, 5.0)).IsFalse();
        AssertThat(clock).IsEqual(17.0f);
        AssertThat(Engine_SnowPushes.AdvanceClockAndCheckExpired(ref clock, maxEnd, 8.0)).IsTrue();
    }

    [TestCase]
    public void ResolvePlacements_RetainsInactiveLightsInModern_OmitsInClassic_AndSplitsClustering()
    {
        var db = new GdbPatchDatabase();

        const uint activeComp = 0x51000001u;
        var activeCompRec = new GdbPatchEntry(activeComp, 0x01);
        activeCompRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.LightType, GdbFieldType.Int, Engine_LevelLights.LightTypePoint));
        activeCompRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.Range, GdbFieldType.Float, FloatBits(8.0f)));
        activeCompRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.InitialActive, GdbFieldType.Bool, 1u));
        db.Entries.Add(activeCompRec);

        const uint inactiveComp = 0x51000002u;
        var inactiveCompRec = new GdbPatchEntry(inactiveComp, 0x01);
        inactiveCompRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.LightType, GdbFieldType.Int, Engine_LevelLights.LightTypePoint));
        inactiveCompRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.Range, GdbFieldType.Float, FloatBits(8.0f)));
        inactiveCompRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.InitialActive, GdbFieldType.Bool, 0u));
        db.Entries.Add(inactiveCompRec);

        const uint onHash1 = 0x51000010u;
        const uint onHash2 = 0x51000011u;
        const uint offHash = 0x51000012u;

        var onRec1 = new GdbPatchEntry(onHash1, 0x01);
        onRec1.Properties.Add(new GdbPatchProperty(Engine_LevelLights.GraphicAppearanceLightComponent, GdbFieldType.Reference, activeComp));
        db.Entries.Add(onRec1);

        var onRec2 = new GdbPatchEntry(onHash2, 0x01);
        onRec2.Properties.Add(new GdbPatchProperty(Engine_LevelLights.GraphicAppearanceLightComponent, GdbFieldType.Reference, activeComp));
        db.Entries.Add(onRec2);

        var offRec = new GdbPatchEntry(offHash, 0x01);
        offRec.Properties.Add(new GdbPatchProperty(Engine_LevelLights.GraphicAppearanceLightComponent, GdbFieldType.Reference, inactiveComp));
        db.Entries.Add(offRec);

        byte[] bytes = GdbWriter.Serialize(db);
        AssertThat(GdbView.TryParse(bytes, out GdbView view, out _)).IsTrue();

        var placements = new List<GdbPlacement>
        {
            new() { Hash = onHash1, EntityName = "Torch_A", X = 10.0f, Y = 20.0f, Z = 1.0f },
            new() { Hash = onHash2, EntityName = "Torch_B", X = 10.3f, Y = 20.0f, Z = 1.0f },
            new() { Hash = offHash, EntityName = "Torch_Off", X = 10.15f, Y = 20.0f, Z = 1.0f },
        };

        // 1. Modern mode retains offHash separately and preserves clustered MemberEntities on onHash1+onHash2.
        Engine_RendererMode.ForceLatchForTest(modernModel: true, classicActive: false);
        var hosts = new HashSet<uint>();
        List<Engine_LevelLights.ResolvedLightInstance> modernResolved = Engine_LevelLights.ResolvePlacements(
            view, new List<GdbView>(), placements, modelPaths: null, hosts, out _, out _);

        AssertThat(modernResolved.Count).IsEqual(2);
        Engine_LevelLights.ResolvedLightInstance clusteredOn = modernResolved.Find(r => r.Light.Active);
        Engine_LevelLights.ResolvedLightInstance retainedOff = modernResolved.Find(r => !r.Light.Active);
        AssertThat(retainedOff.Entity).IsEqual(offHash);
        AssertThat(clusteredOn.MemberEntities).IsNotNull();
        AssertThat(clusteredOn.MemberEntities!.Length).IsEqual(2);
        AssertThat(Array.IndexOf(clusteredOn.MemberEntities, onHash1) >= 0).IsTrue();
        AssertThat(Array.IndexOf(clusteredOn.MemberEntities, onHash2) >= 0).IsTrue();

        // 2. Active vs inactive lights are never cluster-compatible.
        AssertThat(Engine_LevelLights.AreLightsClusterCompatible(
            clusteredOn.Light, "Torch_A", null, retainedOff.Light, "Torch_Off", null)).IsFalse();

        // 3. Classic mode omits InitialActive == false placements.
        Engine_RendererMode.ForceLatchForTest(modernModel: false, classicActive: true);
        List<Engine_LevelLights.ResolvedLightInstance> classicResolved = Engine_LevelLights.ResolvePlacements(
            view, new List<GdbView>(), placements, modelPaths: null, new HashSet<uint>(), out _, out _);

        AssertThat(classicResolved.Count).IsEqual(1);
        AssertThat(classicResolved[0].Light.Active).IsTrue();
    }

    [TestCase]
    public void ClusterActiveState_RemainsActiveUntilAllMembersTurnOff()
    {
        var cluster = new Engine_LevelLights.ClusterActiveState();
        cluster.MemberActive[0xAAA00001u] = true;
        cluster.MemberActive[0xAAA00002u] = true;

        // Turning off one member leaves cluster active.
        AssertThat(cluster.SetMemberActive(0xAAA00001u, false)).IsTrue();
        // Turning off remaining member deactivates cluster.
        AssertThat(cluster.SetMemberActive(0xAAA00002u, false)).IsFalse();
        // Turning first member back on reactivates cluster.
        AssertThat(cluster.SetMemberActive(0xAAA00001u, true)).IsTrue();
    }

    private static HostBridge.LightStateChangeEvent Stated(uint record, bool on, byte flags = 0, float red = 0f, uint address = 0x42990000u) =>
        new() { RecordHash = record, EntityAddress = address, Active = on ? (byte)1 : (byte)0, Flags = flags, ColorR = red, ColorG = red, ColorB = red };

    private static bool LitByGuest(Light3D node) => node.GetMeta(Engine_LevelLights.RuntimeActiveMeta).AsBool();

    [TestCase]
    [RequireGodotRuntime]
    public void LightBuiltLate_GetsTheOffAndTheColourStatedBefore()
    {
        const uint record = 0x52000001u;
        Engine_LevelLights.TakeLightState(Stated(record, true, HostBridge.LightStateChangeEvent.HasColorFlag, 1.0f));
        Engine_LevelLights.TakeLightState(Stated(record, false));

        Light3D node = AutoFree(new OmniLight3D { LightColor = Colors.Black })!;
        Engine_LevelLights.RegisterRuntimeLightForTest(record, node, initialActive: true);
        AssertThat(LitByGuest(node)).IsTrue();
        Engine_LevelLights.ApplyStatesOfNewLights();
        AssertThat(LitByGuest(node)).IsFalse();
        AssertThat(node.Visible).IsFalse();
        AssertThat(node.LightColor.R).IsEqualApprox(1.0f, 0.001f);

        // Given once: a later change of the light is not undone by the kept one.
        Engine_LevelLights.TakeLightState(Stated(record, true));
        Engine_LevelLights.RegisterRuntimeLightForTest(0x52000002u, AutoFree(new OmniLight3D())!, initialActive: true);
        Engine_LevelLights.ApplyStatesOfNewLights();
        AssertThat(LitByGuest(node)).IsTrue();
    }

    [TestCase]
    [RequireGodotRuntime]
    public void LevelDown_ForgetsWhatWasStatedForLightsNeverBuilt()
    {
        const uint oldRecord = 0x52000011u;
        const uint newRecord = 0x52000012u;
        Engine_LevelLights.TakeLightState(Stated(oldRecord, false));
        Engine_LevelLights.TakeLightState(new HostBridge.LightStateChangeEvent { Flags = HostBridge.LightStateChangeEvent.LevelDownFlag });

        // The next level's light stands at the same guest address and says nothing; the old record comes back with a new region.
        Light3D next = AutoFree(new OmniLight3D())!;
        Light3D again = AutoFree(new OmniLight3D())!;
        Engine_LevelLights.RegisterRuntimeLightForTest(newRecord, next, initialActive: true);
        Engine_LevelLights.RegisterRuntimeLightForTest(oldRecord, again, initialActive: true);
        Engine_LevelLights.ApplyStatesOfNewLights();
        AssertThat(LitByGuest(next)).IsTrue();
        AssertThat(LitByGuest(again)).IsTrue();
    }
}
