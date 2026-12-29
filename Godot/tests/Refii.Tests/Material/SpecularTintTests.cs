namespace Refii.Tests.Material;

using System.Collections.Generic;
using GdUnit4;
using Refii.Models;
using static GdUnit4.Assertions;

/// <summary>What a Fable 3 material lets the lights' highlight take of its specular map.</summary>
[TestSuite]
public class SpecularTintTests
{
	private static Dictionary<string, float[]> Stated(float r, float g, float b, float? factor)
	{
		var stated = new Dictionary<string, float[]> { ["SpecularColour"] = new[] { r, g, b, 0f } };
		if (factor is { } f)
		{
			stated["SpecularColourFactor"] = new[] { f };
		}
		return stated;
	}

	[TestCase]
	public void TheTintIsTheColourTimesItsFactor()
	{
		(float r, float g, float b) = Engine_MdlEngine47.SpecularTintOf(Stated(1f, 0.5f, 0.25f, 0.1f));
		AssertThat(r).IsEqualApprox(0.1f, 1e-6f);
		AssertThat(g).IsEqualApprox(0.05f, 1e-6f);
		AssertThat(b).IsEqualApprox(0.025f, 1e-6f);
		AssertThat(Engine_MdlEngine47.SpecularTintOf(Stated(1f, 1f, 1f, null)) == (1f, 1f, 1f)).IsTrue();
	}

	/// <summary>The collie: a bright map, a black colour, factor 1. The game draws it without a highlight.</summary>
	[TestCase]
	public void ABlackOrMissingColourIsNoHighlight()
	{
		AssertThat(Engine_MdlEngine47.SpecularTintOf(Stated(0f, 0f, 0f, 1f)) == (0f, 0f, 0f)).IsTrue();
		AssertThat(Engine_MdlEngine47.SpecularTintOf(Stated(0.004f, 0.004f, 0.004f, 1f)) == (0f, 0f, 0f)).IsTrue();
		AssertThat(Engine_MdlEngine47.SpecularTintOf(null) == (0f, 0f, 0f)).IsTrue();
		AssertThat(Engine_MdlEngine47.SpecularTintOf(new Dictionary<string, float[]>()) == (0f, 0f, 0f)).IsTrue();
	}

	/// <summary>Fable 2's record has no such field: its map counts in full, and its shared key is untouched by it.</summary>
	[TestCase]
	public void AMaterialThatStatesNothingTakesTheMapInFull()
	{
		var plain = new MdlMaterial();
		AssertThat(plain.SpecularTint == (1f, 1f, 1f)).IsTrue();
		var dull = new MdlMaterial { SpecularTint = (0f, 0f, 0f) };
		var info = new MdlInfo();
		AssertThat(Engine_MdlMaterial.BuildSharedKey(plain, info, true))
			.IsNotEqual(Engine_MdlMaterial.BuildSharedKey(dull, info, true));
	}
}
