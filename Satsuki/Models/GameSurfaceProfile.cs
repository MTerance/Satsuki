using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Satsuki.Models
{
    // One finite rectangle in stage coordinates (+Y up, +X right, -Z forward).
    public sealed record SurfaceVector(double X, double Y, double Z)
    {
        public static SurfaceVector operator +(SurfaceVector a, SurfaceVector b) =>
            new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static SurfaceVector operator *(SurfaceVector a, double s) => new(a.X*s, a.Y*s, a.Z*s);
    }

    public sealed class GameSurfaceInfo
    {
        [JsonRequired] public string Id { get; set; } = Guid.NewGuid().ToString("D");
        [JsonRequired] public string Name { get; set; } = "Surface";
        [JsonRequired] public string Level { get; set; } = "RDC";
        [JsonRequired] public SurfaceVector Center { get; set; } = new(0, 0, 0);
        [JsonRequired] public SurfaceVector RotationDegrees { get; set; } = new(0, 0, 0);
        [JsonRequired] public double Width { get; set; } = 10;
        [JsonRequired] public double Depth { get; set; } = 10;
        [JsonRequired] public bool PlacementAllowed { get; set; } = true;
        [JsonRequired] public bool TraversalAllowed { get; set; } = true;
    }

    public sealed class GameSurfaceProfile
    {
        public const int Limit = 256;
        public const int JsonLengthLimit = 1_000_000;
        [JsonRequired] public int SchemaVersion { get; set; } = 2;
        [JsonRequired] public string ProfileId { get; set; } = Guid.NewGuid().ToString("D");
        [JsonRequired] public string StageId { get; set; } = "";
        [JsonRequired] public List<GameSurfaceInfo> Surfaces { get; set; } = new();
        public List<GameSurfaceConnection> Connections { get; set; } = new();
    }

    public sealed record SurfaceFrame(SurfaceVector AxisU, SurfaceVector Normal, SurfaceVector AxisV,
        SurfaceVector[] Corners);

    public static class GameSurfaceGeometry
    {
        public static JsonSerializerOptions JsonOptions { get; } = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };

        // Editor-only derivation; these four roles do not change the JSON contract.
        public static int Function(GameSurfaceInfo s) =>
            (s.PlacementAllowed ? 1 : 0) | (s.TraversalAllowed ? 2 : 0);

        public static bool TryIntersectRectangle(SurfaceVector origin, SurfaceVector direction,
            double width, double depth, out double t, out double u, out double v)
        {
            t = u = v = 0;
            if (!double.IsFinite(width) || !double.IsFinite(depth) || width <= 0 || depth <= 0 ||
                !double.IsFinite(direction.Y) || Math.Abs(direction.Y) < 1e-8) return false;
            t = -origin.Y / direction.Y;
            if (!double.IsFinite(t) || t < 0) return false;
            u = (origin.X + direction.X*t)/width + .5;
            v = (origin.Z + direction.Z*t)/depth + .5;
            const double tolerance = 1e-5;
            if (!double.IsFinite(u) || !double.IsFinite(v) ||
                u < -tolerance || u > 1+tolerance || v < -tolerance || v > 1+tolerance) return false;
            u = Math.Clamp(u,0,1);
            v = Math.Clamp(v,0,1);
            return true;
        }

        // Godot default Euler order YXZ: R_y * R_x * R_z.
        public static SurfaceFrame GetFrame(GameSurfaceInfo s)
        {
            var r = s.RotationDegrees;
            double rx = r.X * Math.PI / 180, ry = r.Y * Math.PI / 180, rz = r.Z * Math.PI / 180;
            double cx = Math.Cos(rx), sx = Math.Sin(rx), cy = Math.Cos(ry), sy = Math.Sin(ry),
                cz = Math.Cos(rz), sz = Math.Sin(rz);
            SurfaceVector Rotate(double x, double y, double z)
            {
                double x1 = cz*x-sz*y, y1 = sz*x+cz*y;
                double y2 = cx*y1-sx*z, z2 = sx*y1+cx*z;
                return new(cy*x1+sy*z2, y2, -sy*x1+cy*z2);
            }
            var u = Rotate(1,0,0);
            var n = Rotate(0,1,0);
            var v = Rotate(0,0,1);
            // Counter-clockwise viewed from the normal side, right-handed.
            var a = u*(s.Width/2);
            var b = v*(s.Depth/2);
            return new(u, n, v, new[] {
                s.Center + a*(-1) + b*(-1),
                s.Center + a*(-1) + b,
                s.Center + a + b,
                s.Center + a + b*(-1)
            });
        }

        // u and v are normalized local coordinates: center = (.5,.5).
        public static SurfaceVector PointAt(GameSurfaceInfo s, double u, double v)
        {
            if (!double.IsFinite(u) || !double.IsFinite(v) || u < 0 || u > 1 || v < 0 || v > 1)
                throw new ArgumentOutOfRangeException("u/v", "Local coordinates must be within [0,1].");
            var f = GetFrame(s);
            return s.Center + f.AxisU*((u-.5)*s.Width) + f.AxisV*((v-.5)*s.Depth);
        }

        public static void Validate(GameSurfaceProfile p, string stageId)
        {
            if (p == null || p.SchemaVersion != 2 || !Guid.TryParseExact(p.ProfileId, "D", out var pid) ||
                pid == Guid.Empty || string.IsNullOrEmpty(stageId) || !stageId.StartsWith("uid://", StringComparison.Ordinal)
                || p.StageId != stageId || p.Surfaces == null || p.Surfaces.Count > GameSurfaceProfile.Limit)
                throw new InvalidOperationException("Profil de surfaces invalide ou associe a un autre decor.");
            var ids = new HashSet<Guid>();
            foreach (var s in p.Surfaces)
            {
                if (s == null || !Guid.TryParseExact(s.Id, "D", out var id) || id == Guid.Empty || !ids.Add(id))
                    throw new InvalidOperationException("Identifiant de surface absent ou duplique.");
                if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 100 ||
                    string.IsNullOrWhiteSpace(s.Level) || s.Level.Length > 40 ||
                    !ValidVector(s.Center, 1_000_000) || !ValidVector(s.RotationDegrees, 360) ||
                    !double.IsFinite(s.Width) || !double.IsFinite(s.Depth) ||
                    s.Width < .05 || s.Depth < .05 || s.Width > 10000 || s.Depth > 10000)
                    throw new InvalidOperationException($"Surface invalide : {s.Name}.");
                var frame = GetFrame(s);
                if (frame.Normal.Y < .05)
                    throw new InvalidOperationException($"Surface {s.Name} : orienter la face vers le haut (pas de mur/plafond).");
            }
            GameSurfaceConnections.Validate(p);
        }

        private static bool ValidVector(SurfaceVector v, double max) =>
            v != null && double.IsFinite(v.X) && Math.Abs(v.X) <= max &&
            double.IsFinite(v.Y) && Math.Abs(v.Y) <= max &&
            double.IsFinite(v.Z) && Math.Abs(v.Z) <= max;

        public static GameSurfaceProfile Read(string json, string stageId)
        {
            if (string.IsNullOrEmpty(json)) return null; // Legacy profiles have no surface data.
            if (json.Length > GameSurfaceProfile.JsonLengthLimit) throw new InvalidOperationException("Profil de surfaces trop volumineux.");
            using var document = JsonDocument.Parse(json);
            var p = document.RootElement.Deserialize<GameSurfaceProfile>(JsonOptions);
            bool hasConnections = document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("connections", out _);
            // V1 stored exactly surfaces, with stable IDs. Upgrade in memory only.
            if (p != null && p.SchemaVersion == 1 && !hasConnections)
                p.SchemaVersion = 2;
            else if (!hasConnections || p?.SchemaVersion != 2)
                throw new InvalidOperationException("Version de profil ou liste de connexions invalide.");
            Validate(p, stageId);
            return p;
        }

        public static string Write(GameSurfaceProfile p, string stageId)
        {
            if (p == null) return "";
            Validate(p, stageId);
            string json = JsonSerializer.Serialize(p, JsonOptions);
            if (json.Length > GameSurfaceProfile.JsonLengthLimit)
                throw new InvalidOperationException("Profil de surfaces trop volumineux.");
            return json;
        }
    }
}
