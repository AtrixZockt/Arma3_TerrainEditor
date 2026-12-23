using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Finds a place for the camera from which an object can be seen.</summary>
public static class ObjectView
{
    private const int Sides = 12;

    /// <summary>
    /// Points the camera at an object, from the side nearest to the one it looks from now where the least stands in the
    /// way (other objects by their boxes, and the ground) and where it shows its face: a sign is nothing seen from its edge.
    /// </summary>
    public static void LookAt(Camera camera, TerrainWorld world, ObjectIndex index, int target)
    {
        var o = world.Objects[target];
        var m = world.Models[o.ModelIndex];
        float scale = (float)ObjectRotation.Angles(o.Transform).Scale;
        float size = m.HasBounds ? (m.BoundsMax!.Value - m.BoundsMin!.Value).Length() * scale : 2;
        float distance = MathF.Max(10, size * 1.8f);

        // The faces of its box, each as long as it is large.
        var extent = m.HasBounds ? m.BoundsMax!.Value - m.BoundsMin!.Value : Vector3.One;
        Vector3 faceX = new Vector3(o.Transform.M11, o.Transform.M12, o.Transform.M13) * (extent.Y * extent.Z),
            faceY = new Vector3(o.Transform.M21, o.Transform.M22, o.Transform.M23) * (extent.X * extent.Z),
            faceZ = new Vector3(o.Transform.M31, o.Transform.M32, o.Transform.M33) * (extent.X * extent.Y);
        float whole = MathF.Sqrt(faceX.LengthSquared() + faceY.LengthSquared() + faceZ.LengthSquared());

        var near = new List<int>();
        index.Near(o.Position.X, o.Position.Z, distance, k => { near.Add(k); return true; });
        var trial = new Camera { FieldOfView = camera.FieldOfView };
        float best = float.NegativeInfinity, yaw = camera.Yaw, pitch = -0.5f, step = size / 8 / distance;
        foreach (float down in new[] { -0.5f, -0.9f })
            for (int side = 0; side < Sides; side++)
            {
                float turn = (side + 1) / 2 * (side % 2 == 0 ? -1 : 1) * MathF.Tau / Sides; // to both sides in turn
                trial.LookAt(o.Position, camera.Yaw + turn, down, distance);
                float score = -MathF.Abs(turn) * 0.3f + (down < -0.8f ? -1.5f : 0);
                var f = trial.Forward;
                if (whole > 0) score += 2.5f * (MathF.Abs(Vector3.Dot(f, faceX)) + MathF.Abs(Vector3.Dot(f, faceY)) + MathF.Abs(Vector3.Dot(f, faceZ))) / whole; // how much of it is seen
                for (int ray = 0; ray < 9; ray++)
                {
                    var direction = Vector3.Normalize(trial.Forward + trial.Right * ((ray % 3 - 1) * step) + trial.Up * ((ray / 3 - 1) * step));
                    if (ObjectPicker.Pick(world, trial.Position, direction, distance * 1.5f, near) is { } hit && hit.Index == target) score++;
                }
                for (int i = 0; i < 4; i++)
                {
                    var p = Vector3.Lerp(trial.Position, o.Position, i * 0.22f);
                    if (p.Y < world.Heights.Sample(p.X, p.Z) + 0.5f) score -= 3;
                }
                if (score > best) (best, yaw, pitch) = (score, trial.Yaw, down);
            }
        camera.LookAt(o.Position, yaw, pitch, distance);
    }
}
