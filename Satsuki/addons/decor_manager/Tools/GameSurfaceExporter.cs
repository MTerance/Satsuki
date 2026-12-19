using Godot;
using Satsuki.Models;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using File = System.IO.File;

namespace Satsuki.addons.decor_manager.Tools
{
#if TOOLS
    public static class GameSurfaceExporter
    {
        public static async Task<string> ExportAsync(Node host, string scenePath, string destination, string profileJson)
        {
            long uid = ResourceLoader.GetResourceUid(scenePath);
            if (uid < 0) throw new InvalidOperationException("Sauvegarder la scene pour obtenir son UID.");
            string stageId = ResourceUid.IdToText(uid);
            // Snapshot, independent of the live editor while the capture runs.
            var profile = GameSurfaceGeometry.Read(profileJson, stageId);
            if (profile == null || profile.Surfaces.Count == 0)
                throw new InvalidOperationException("Ajouter au moins une surface de jeu.");
            string folder = await StageMapExporter.ExportAsync(host, scenePath, destination);
            string zip = folder + "-surfaces.zip";
            string temporary = zip + ".partial";
            try
            {
                if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree() || !SceneManager.Instance.IsWorkspaceActive())
                    throw new InvalidOperationException("Export interrompu : revenir dans Decor Manager.");
                using var capture = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "stage.json")));
                var root = capture.RootElement;
                if (root.GetProperty("stageId").GetString() != stageId)
                    throw new InvalidOperationException("Le decor capture ne correspond pas au profil.");
                var map = root.GetProperty("map");
                var bounds = map.GetProperty("bounds");
                double xmin = bounds.GetProperty("minX").GetDouble(), xmax = bounds.GetProperty("maxX").GetDouble(),
                    zmin = bounds.GetProperty("minZ").GetDouble(), zmax = bounds.GetProperty("maxZ").GetDouble();
                foreach (var s in profile.Surfaces)
                    foreach (var corner in GameSurfaceGeometry.GetFrame(s).Corners)
                        if (corner.X < xmin-.001 || corner.X > xmax+.001 || corner.Z < zmin-.001 || corner.Z > zmax+.001)
                            throw new InvalidOperationException($"Surface hors du plan : {s.Name}. Corriger ses dimensions/position.");
                var payload = new
                {
                    schemaVersion = 2,
                    stageId,
                    captureRevision = root.GetProperty("captureRevision").GetString(),
                    imageSha256 = map.GetProperty("imageSha256").GetString(),
                    profileId = profile.ProfileId,
                    coordinateSystem = new { handedness = "right", up = "+Y", forward = "-Z", right = "+X", units = "godotWorldUnit", eulerOrder = "YXZ" },
                    spatialValidation = "authorDefinedPlanesAndLinks",
                    surfaces = profile.Surfaces.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s =>
                    {
                        var frame = GameSurfaceGeometry.GetFrame(s);
                        return new
                        {
                            id = s.Id, name = s.Name, level = s.Level, center = s.Center,
                            rotationDegrees = s.RotationDegrees, width = s.Width, depth = s.Depth,
                            placementAllowed = s.PlacementAllowed, traversalAllowed = s.TraversalAllowed,
                            axisU = frame.AxisU, axisV = frame.AxisV, normal = frame.Normal,
                            vertices = frame.Corners, triangleIndices = new[] { 0,1,2,0,2,3 }
                        };
                    }).ToArray(),
                    connections = profile.Connections.OrderBy(c => c.Id, StringComparer.Ordinal).Select(c =>
                    {
                        object Anchor(GameSurfaceAnchor a) => new
                        {
                            surfaceId = GameSurfaceConnections.FindSurface(profile, a.SurfaceId).Id,
                            u = a.U, v = a.V,
                            position = GameSurfaceConnections.Resolve(profile, a)
                        };
                        return new
                        {
                            id = c.Id, name = c.Name, kind = c.Kind, bidirectional = c.Bidirectional,
                            from = Anchor(c.From), to = Anchor(c.To)
                        };
                    }).ToArray()
                };
                var options = GameSurfaceGeometry.JsonOptions;
                string revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload, options))).ToLowerInvariant();
                var manifest = new
                {
                    payload.schemaVersion, payload.stageId, payload.captureRevision, payload.imageSha256, payload.profileId,
                    payload.coordinateSystem, payload.spatialValidation, payload.surfaces, payload.connections,
                    surfaceRevision = revision,
                    exportedAtUtc = DateTime.UtcNow.ToString("O")
                };
                File.WriteAllText(Path.Combine(folder, "stage-surfaces.json"),
                    JsonSerializer.Serialize(manifest, new JsonSerializerOptions(options) { WriteIndented = true }));
                using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
                    foreach (string name in new[] { "stage.json", "stage.png", "stage-surfaces.json" })
                        archive.CreateEntryFromFile(Path.Combine(folder, name), name, CompressionLevel.Optimal);
                File.Move(temporary, zip);
                return zip;
            }
            catch
            {
                if (File.Exists(temporary)) File.Delete(temporary);
                // Keep the valid F1 capture, in the newly created folder, for diagnosis.
                throw;
            }
        }
    }
#endif
}
