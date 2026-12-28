namespace Refii.Tests;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using Refii.Animations;
using Refii.Host;
using static GdUnit4.Assertions;

/// <summary>
/// The guest's difference layer (`sub_822DC980` case 5 into `sub_8220CB18`'s additive branch): the stance
/// of a character that aims a ranged weapon is added to what the body plays, never drawn over it.
/// </summary>
[TestSuite]
public class DeltaLayerTests
{
	private static readonly Quaternion Body = new(new Vector3(1f, 0.2f, 0f).Normalized(), 0.9f);
	private static readonly Quaternion Pose = new(new Vector3(0f, 1f, 0.3f).Normalized(), 0.5f);
	private static readonly Quaternion Reference = new(new Vector3(0.4f, 0f, 1f).Normalized(), -0.3f);

	[TestCase]
	public void APoseThatEqualsItsReferenceLeavesTheBodyAlone()
	{
		Quaternion drawn = Engine_ClipAnimator.AddRotationDifference(Body, Pose, Pose, 1f);
		AssertThat(drawn.AngleTo(Body)).IsLess(1e-3f);
	}

	[TestCase]
	public void OverItsOwnReferenceTheLayerIsThePose()
	{
		Quaternion drawn = Engine_ClipAnimator.AddRotationDifference(Reference, Pose, Reference, 1f);
		AssertThat(drawn.AngleTo(Pose)).IsLess(1e-3f);
	}

	[TestCase]
	public void TheTurnIsAppliedInTheParentsFrame()
	{
		// result = pose · reference⁻¹ · body, the operand order of `sub_82B72F50` and `sub_822ADF78`.
		Quaternion drawn = Engine_ClipAnimator.AddRotationDifference(Body, Pose, Reference, 1f);
		AssertThat(drawn.AngleTo(Pose * Reference.Inverse() * Body)).IsLess(1e-3f);
		AssertThat(drawn.AngleTo(Body * Reference.Inverse() * Pose)).IsGreater(0.05f);
		AssertThat(drawn.AngleTo(Pose)).IsGreater(0.05f);
	}

	[TestCase]
	public void TheWeightScalesTheTurn()
	{
		float whole = Pose.AngleTo(Reference);
		AssertThat(Engine_ClipAnimator.AddRotationDifference(Body, Pose, Reference, 0f).AngleTo(Body)).IsLess(1e-3f);
		AssertThat(Engine_ClipAnimator.AddRotationDifference(Body, Pose, Reference, 0.5f).AngleTo(Body))
			.IsEqualApprox(whole * 0.5f, 2e-3f);
	}

	[TestCase]
	public void TheHostReadsBothSidesOfADifference()
	{
		uint[] words = new uint[36];
		words[4] = 1u | 2u | 4u | 64u;
		words[12 + 4] = 1u | 2u | 4u | 128u;
		words[24 + 4] = 1u | 2u | 4u;
		var leaves = new List<HostBridge.GuestAnimLeaf>();
		AssertThat(HostBridge.DecodeAnimLeaves(words, 3, leaves)).IsEqual(3);
		AssertThat(leaves[0].DeltaPose && !leaves[0].DeltaReference).IsTrue();
		AssertThat(leaves[1].DeltaReference && !leaves[1].DeltaPose).IsTrue();
		AssertThat(leaves[2].DeltaPose || leaves[2].DeltaReference).IsFalse();
	}
}
