using System.Globalization;
using System.IO;
using Godot;

namespace Refii.Game;

/// <summary>
/// Every character near the camera, frame by frame, to a text file: where the guest states the body
/// and which way it faces beside where it was drawn, and the pose with the clip that made it. It
/// answers which side a shaking or popping person comes from.
/// </summary>
/// <remarks>Debug channel: <c>{"op":"entity","record":"path.csv","frames":900,"metres":15}</c>.</remarks>
public partial class GameEntities
{
    private StreamWriter? _motionFile;

    private int _motionFrames;

    private float _motionMetres;

    /// <summary>The last recorded local rotations per rig, for the largest turn of one bone in a frame.</summary>
    private readonly System.Collections.Generic.Dictionary<uint, Quaternion[]> _motionPose = new();

    /// <summary>Records the characters within <paramref name="metres"/> of the camera for the next frames.</summary>
    public string BeginMotionRecord(string path, int frames, float metres)
    {
        EndMotionRecord();
        try
        {
            _motionFile = new StreamWriter(path, append: false);
        }
        catch (System.Exception error) when (error is IOException or System.UnauthorizedAccessException)
        {
            return error.Message;
        }

        _motionFile.WriteLine("usec,frame,tick,drawTick,shot,entity,statedX,statedY,statedZ,statedYaw," +
            "drawnX,drawnY,drawnZ,drawnYaw,hipX,hipY,hipZ,bone,boneTurn,clip,clipTime,share,channels,restBones,wrote,fallback,deltaLayers");
        _motionFrames = frames;
        _motionMetres = metres;
        return string.Empty;
    }

    private void EndMotionRecord()
    {
        _motionFile?.Dispose();
        _motionFile = null;
        _motionFrames = 0;
        _motionPose.Clear();
    }

    private void RecordMotion()
    {
        if (_motionFile is not { } file)
        {
            return;
        }

        if (--_motionFrames < 0)
        {
            EndMotionRecord();
            return;
        }

        if (GetViewport()?.GetCamera3D() is not { } camera)
        {
            return;
        }

        Vector3 eye = camera.GlobalPosition;
        bool shot = Refii.Camera.Engine_CutsceneShot.Holds(Refii.Host.HostBridge.IsInGame);
        uint tick = Refii.Core.Engine_TickClock.GuestGameTick;
        double drawTick = Refii.Entities.Engine_DrawnFrame.DrawTick;
        ulong usec = Godot.Time.GetTicksUsec();
        ulong frame = Engine.GetProcessFrames();
        foreach (DynamicEntityRecord rec in _rigged)
        {
            if (rec.Animator is not { IsCharacterRig: true } animator || rec.Skeleton is not { } rig ||
                rec.Node is not { } node || !IsInstanceValid(node) || !node.IsVisibleInTree() ||
                node.GlobalPosition.DistanceSquaredTo(eye) > _motionMetres * _motionMetres)
            {
                continue;
            }

            Transform3D drawn = node.Transform;
            Transform3D stated = StatedOf(rec.Address, drawn);
            Vector3 hip = rig.TryBone(Refii.Animations.Engine_TitleRig.RigRole.Hip, out int hipBone)
                ? (drawn * rig.Node.GetBoneGlobalPose(hipBone)).Origin
                : drawn.Origin;
            int count = rig.BoneCount;
            if (!_motionPose.TryGetValue(rec.Address, out Quaternion[]? last) || last.Length != count)
            {
                last = new Quaternion[count];
                _motionPose[rec.Address] = last;
            }

            int turnedBone = -1;
            float turned = 0f;
            for (int b = 0; b < count; ++b)
            {
                Quaternion now = rig.Node.GetBonePoseRotation(b).Normalized();
                if (last[b].LengthSquared() > 0.5f && last[b].AngleTo(now) is var turn && turn > turned)
                {
                    turned = turn;
                    turnedBone = b;
                }

                last[b] = now;
            }

            string clip = Refii.Animations.Engine_AnimCatalog.Find(animator.LastTopKey)?.Name ?? $"{animator.LastTopKey:X8}";
            file.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{usec},{frame},{tick},{drawTick:F4},{(shot ? 1 : 0)},{rec.Address:X8}," +
                $"{stated.Origin.X:F4},{stated.Origin.Y:F4},{stated.Origin.Z:F4},{Mathf.RadToDeg(stated.Basis.GetEuler().Y):F3}," +
                $"{drawn.Origin.X:F4},{drawn.Origin.Y:F4},{drawn.Origin.Z:F4},{Mathf.RadToDeg(drawn.Basis.GetEuler().Y):F3}," +
                $"{hip.X:F4},{hip.Y:F4},{hip.Z:F4},{(turnedBone < 0 ? string.Empty : rig.Node.GetBoneName(turnedBone))},{Mathf.RadToDeg(turned):F2}," +
                $"{clip},{animator.LastTopTime:F4},{animator.LastTopShare:F3},{animator.LastChannels},{animator.LastRestBones}," +
                $"{(animator.WroteThisFrame ? 1 : 0)},{animator.LastFallback},{animator.LastDeltaLayers}"));
        }
    }
}
