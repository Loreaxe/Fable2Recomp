namespace Refii.Tests.Material;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>Fable 3's material rows: PS c24..c28 and c57..c58 (Engine_ClassicBlockFable3).</summary>
[TestSuite]
public class ClassicBlockFable3Tests
{
    [TestCase]
    public void AnUnstatedMaterialKeepsTheConstructorsValues()
    {
        Vector4[] rows = Engine_ClassicBlockFable3.Standard(new MdlMaterial());
        AssertThat(rows.Length).IsEqual(5);
        // White and opaque: with Fable 2's rows here the texture was multiplied by zero.
        AssertThat(rows[0]).IsEqual(Vector4.One);
        AssertThat(rows[1]).IsEqual(new Vector4(0f, 0f, 0f, 50f));
        AssertThat(rows[2]).IsEqual(Vector4.One);
        AssertThat(rows[3]).IsEqual(Vector4.Zero);
        AssertThat(rows[4]).IsEqual(Vector4.One);
        AssertThat(Engine_ClassicBlockFable3.Fresnel(new MdlMaterial())[0]).IsEqual(new Vector4(10f, 0f, 0f, 2f));
    }

    [TestCase]
    public void StatedFieldsLandInTheirRows()
    {
        var material = new MdlMaterial
        {
            StatedProperties = new Dictionary<string, float[]>
            {
                ["DiffuseColour"] = new[] { 0.5f, 0.25f, 0.75f, 0.1f },
                ["SpecularColour"] = new[] { 0.5f, 1f, 0.25f, 1f },
                ["SpecularColourFactor"] = new[] { 2f },
                ["SpecularPower"] = new[] { 12f },
                ["EnvironmentMapColour"] = new[] { 0.1f, 0.2f, 0.3f, 1f },
                ["SelfIlluminationFactor"] = new[] { 3f },
                ["FresnelLightMaxValue"] = new[] { 0.5f },
                ["FresnelLightMinValue"] = new[] { 0.25f },
                ["FresnelLightStrength"] = new[] { 4f },
                ["FresnelLightShininess"] = new[] { 8f },
                ["FresnelMaterialColour"] = new[] { 0f, 0.5f, 1f, 1f },
            },
        };
        Vector4[] rows = Engine_ClassicBlockFable3.Standard(material);
        // An opaque draw's opacity is 1 whatever the stated alpha.
        AssertThat(rows[0]).IsEqual(new Vector4(0.5f, 0.25f, 0.75f, 1f));
        AssertThat(rows[1]).IsEqual(new Vector4(1f, 2f, 0.5f, 12f));
        AssertThat(rows[2]).IsEqual(new Vector4(0.1f, 0.2f, 0.3f, 1f));
        AssertThat(rows[3]).IsEqual(new Vector4(3f, 3f, 3f, 0f));
        Vector4[] fresnel = Engine_ClassicBlockFable3.Fresnel(material);
        AssertThat(fresnel[0]).IsEqual(new Vector4(2f, 0.25f, 4f, 8f));
        AssertThat(fresnel[1]).IsEqual(new Vector4(0f, 0.5f, 1f, 1f));
    }

    [TestCase]
    public void TheRepeatedFamilyDeclaresFewerRows()
    {
        AssertThat(Engine_ClassicBlockFable3.DeclaredRows(Engine_ClassicTokensFable3.Standard, false)).IsEqual(5);
        AssertThat(Engine_ClassicBlockFable3.DeclaredRows(Engine_ClassicTokensFable3.Tree, false)).IsEqual(5);
        AssertThat(Engine_ClassicBlockFable3.DeclaredRows(Engine_ClassicTokensFable3.Repeated, false)).IsEqual(2);
        AssertThat(Engine_ClassicBlockFable3.DeclaredRows(Engine_ClassicTokensFable3.Repeated, true)).IsEqual(1);
    }
}
