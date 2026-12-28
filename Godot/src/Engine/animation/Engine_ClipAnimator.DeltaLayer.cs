using Godot;
using Refii.Host;

namespace Refii.Animations;

/// <summary>
/// THE DIFFERENCE LAYER. A type-5 node of the guest's blend tree is not a pose: it is one pose less
/// another (`sub_822DC980` case 5, 0x822DD404: pose at +28, reference at +24, `sub_82B72F50` per bone),
/// and the layer combiner ADDS it to the body (`sub_8220CB18`, the branch at 0x8220CB48 for its fourth
/// argument, the additive flag the node set):
///
///     rotation:    slerp(1, pose · reference⁻¹, w) · body       (`sub_829F0668`, `sub_822ADF78`)
///     translation: body + (pose − reference) · w                (0x8220CBB8)
///     scale:       body + (pose − reference) · w                (0x8220CBD0)
///
/// That branch reads no mask byte and leaves the hip's children alone. The guest states such a layer for
/// a body that aims a ranged weapon (`CEntityModeCarryRangedWeapon`, 0x8285CEE4): the aiming clip at the
/// aim's height less the same clip looking straight ahead, over whatever else the body plays. Drawn as an
/// ordinary layer that one still pose took the whole body: the recoil of a shot was lost while aiming, and
/// with it whatever else plays under an aim, such as the reaction to a hit.
/// </summary>
public sealed partial class Engine_ClipAnimator
{
	private Quaternion[] _referenceRotation = System.Array.Empty<Quaternion>();
	private float[] _referenceRotationWeight = System.Array.Empty<float>();
	private Vector3[] _referencePosition = System.Array.Empty<Vector3>();
	private float[] _referencePositionWeight = System.Array.Empty<float>();
	private Vector3[] _referenceScale = System.Array.Empty<Vector3>();
	private float[] _referenceScaleWeight = System.Array.Empty<float>();

	/// <summary>Difference layers in the last fold; for the debug channel.</summary>
	public int LastDeltaLayers { get; private set; }

	private static bool IsDelta(in HostBridge.GuestAnimLeaf leaf) => leaf.DeltaPose || leaf.DeltaReference;

	/// <summary>
	/// Adds the difference stated by the leaves <paramref name="from"/>..<paramref name="to"/> of the overlay
	/// list, all of one record, to the pose. Nothing without both sides: half a difference is a whole body
	/// (its other clip may still be decoding).
	/// </summary>
	private void AddDeltaLayer(int from, int to, int bones)
	{
		float poseSum = 0f;
		float referenceSum = 0f;
		for (int k = from; k < to; ++k)
		{
			Channel c = _overlays[k];
			poseSum += c.Leaf.DeltaPose ? c.Weight * c.OverlayFade : 0f;
			referenceSum += c.Leaf.DeltaReference ? c.Weight * c.OverlayFade : 0f;
		}

		if (poseSum <= 1e-5f || referenceSum <= 1e-5f)
		{
			return;
		}

		if (_referenceRotation.Length < bones)
		{
			_referenceRotation = new Quaternion[bones];
			_referenceRotationWeight = new float[bones];
			_referencePosition = new Vector3[bones];
			_referencePositionWeight = new float[bones];
			_referenceScale = new Vector3[bones];
			_referenceScaleWeight = new float[bones];
		}

		System.Array.Clear(_layerRotationWeight, 0, bones);
		System.Array.Clear(_layerPositionWeight, 0, bones);
		System.Array.Clear(_layerScaleWeight, 0, bones);
		System.Array.Clear(_referenceRotationWeight, 0, bones);
		System.Array.Clear(_referencePositionWeight, 0, bones);
		System.Array.Clear(_referenceScaleWeight, 0, bones);
		for (int k = from; k < to; ++k)
		{
			Channel c = _overlays[k];
			float weight = c.Weight * c.OverlayFade;
			if (weight <= 1e-5f)
			{
				continue;
			}

			if (c.Leaf.DeltaPose)
			{
				Sample(c.Built, c.Time, weight / poseSum, false, _layerRotation, _layerRotationWeight,
					_layerPosition, _layerPositionWeight, bones, _layerScale, _layerScaleWeight);
			}
			else if (c.Leaf.DeltaReference)
			{
				Sample(c.Built, c.Time, weight / referenceSum, false, _referenceRotation, _referenceRotationWeight,
					_referencePosition, _referencePositionWeight, bones, _referenceScale, _referenceScaleWeight);
			}
		}

		float w = Mathf.Clamp(poseSum, 0f, 1f);
		for (int b = 0; b < bones; ++b)
		{
			// A side whose clip has no track for the bone holds its rest pose, as the guest samples it.
			if (_layerRotationWeight[b] > 0f || _referenceRotationWeight[b] > 0f)
			{
				_rotation[b] = AddRotationDifference(
					_rotationWeight[b] > 0f ? _rotation[b].Normalized() : _restRotation[b],
					_layerRotationWeight[b] > 0f ? _layerRotation[b].Normalized() : _restRotation[b],
					_referenceRotationWeight[b] > 0f ? _referenceRotation[b].Normalized() : _restRotation[b], w);
				_rotationWeight[b] = 1f;
			}

			if (_parents![b] < 0)
			{
				continue;
			}

			if (_layerPositionWeight[b] > 1e-5f || _referencePositionWeight[b] > 1e-5f)
			{
				Vector3 pose = _layerPositionWeight[b] > 1e-5f ? _layerPosition[b] / _layerPositionWeight[b] : _restPosition[b];
				Vector3 reference = _referencePositionWeight[b] > 1e-5f
					? _referencePosition[b] / _referencePositionWeight[b]
					: _restPosition[b];
				Vector3 body = _positionWeight[b] > 1e-5f ? _position[b] / _positionWeight[b] : _restPosition[b];
				_position[b] = body + ((pose - reference) * w);
				_positionWeight[b] = 1f;
			}

			if (_layerScaleWeight[b] > 1e-5f || _referenceScaleWeight[b] > 1e-5f)
			{
				Vector3 pose = _layerScaleWeight[b] > 1e-5f ? _layerScale[b] / _layerScaleWeight[b] : Vector3.One;
				Vector3 reference = _referenceScaleWeight[b] > 1e-5f ? _referenceScale[b] / _referenceScaleWeight[b] : Vector3.One;
				Vector3 body = _scaleWeight[b] > 1e-5f ? _scale[b] / _scaleWeight[b] : Vector3.One;
				_scale[b] = body + ((pose - reference) * w);
				_scaleWeight[b] = 1f;
			}
		}

		++LastDeltaLayers;
	}

	/// <summary>The body's rotation with the turn from <paramref name="reference"/> to <paramref name="pose"/> added at <paramref name="weight"/>. Pure.</summary>
	public static Quaternion AddRotationDifference(Quaternion body, Quaternion pose, Quaternion reference, float weight)
	{
		Quaternion turn = (pose * reference.Inverse()).Normalized();
		return (Quaternion.Identity.Slerp(turn, weight) * body).Normalized();
	}
}
