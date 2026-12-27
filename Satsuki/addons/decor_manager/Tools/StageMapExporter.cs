using Godot;
using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using File = System.IO.File;

namespace Satsuki.addons.decor_manager.Tools
{
#if TOOLS
    /// <summary>
    /// Offline stage map export for AQW MVP-F. Owns the cartographic projection
    /// and unchanged v1 manifest; delegates isolated rendering to StageCaptureService.
    /// </summary>
    public static class StageMapExporter
    {
        private const int LongestImageSide = 2048;
        private const int MinimumImageSide = 64;
        private const float PaddingFactor = 1.10f;

        public static Task<string> ExportAsync(Node host, string scenePath, string destination) =>
            ExportCoreAsync(host, scenePath, destination, null);

        internal static Task<string> ExportConfiguredAsync(Node host, string scenePath, string destination, StageMapSettings settings) =>
            ExportCoreAsync(host, scenePath, destination, settings ?? throw new ArgumentNullException(nameof(settings)));

        internal static async Task<byte[]> PreviewAsync(Node host, string scenePath, StageMapSettings settings)
        {
            var normalized = StageMapSettings.Create(settings.ReferenceY, settings.ExcludedMeshPaths, settings.MaxVisibleY);
            var capture = await StageCaptureService.CaptureAsync<MapCaptureView>(host, scenePath,
                bounds => MapCaptureView.Create(bounds, normalized.MaxVisibleY), normalized.ExcludedMeshPaths);
            return capture.Png;
        }

        private static async Task<string> ExportCoreAsync(Node host, string scenePath, string destination, StageMapSettings settings)
        {
            if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree())
                throw new InvalidOperationException("The export host is no longer available.");
            if (string.IsNullOrWhiteSpace(scenePath) || !scenePath.StartsWith("res://", StringComparison.Ordinal))
                throw new ArgumentException("Select a saved Godot stage scene first.", nameof(scenePath));
            if (!Directory.Exists(destination))
                throw new DirectoryNotFoundException(destination);

            long uid = ResourceLoader.GetResourceUid(scenePath);
            if (uid < 0)
                throw new InvalidOperationException("The stage has no Godot resource UID. Save the scene in Godot first.");
            string stageId = ResourceUid.IdToText(uid);
            var normalized = settings == null ? null : StageMapSettings.Create(settings.ReferenceY, settings.ExcludedMeshPaths, settings.MaxVisibleY);
            var capture = await StageCaptureService.CaptureAsync<MapCaptureView>(host, scenePath, bounds => MapCaptureView.Create(bounds, normalized?.MaxVisibleY),
                normalized?.ExcludedMeshPaths);
            var view = capture.View;
            var bounds = capture.Bounds;
            var center = view.Center;
            float worldWidth = view.WorldWidth, worldDepth = view.WorldDepth;
            int width = view.Size.X, height = view.Size.Y;
            byte[] png = capture.Png;

            // Stage identity is the saved RESOURCE UID (not a local SQLite row ID).
            // AQW assigns published versions; this capture has a content hash, not a published version.
            string sceneName = Path.GetFileNameWithoutExtension(scenePath);
            var map = new
            {
                imageFile = "stage.png",
                widthPx = width,
                heightPx = height,
                imageSha256 = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant(),
                bounds = new
                {
                    minX = center.X - worldWidth * 0.5f,
                    maxX = center.X + worldWidth * 0.5f,
                    minZ = center.Z - worldDepth * 0.5f,
                    maxZ = center.Z + worldDepth * 0.5f
                },
                geometryHeightRange = new { minY = bounds.Min.Y, maxY = bounds.Max.Y },
                projection = "orthographic",
                imageXAxis = "+X",
                imageYAxis = "+Z"
            };
            string json;
            if (normalized == null)
            {
                var payload = new { schemaVersion = 1, stageId, name = sceneName, scenePath, map };
                string captureRevision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload))).ToLowerInvariant();
                json = JsonSerializer.Serialize(new
                {
                    payload.schemaVersion, payload.stageId, payload.name, payload.scenePath,
                    captureRevision, exportedAtUtc = DateTime.UtcNow.ToString("O"), payload.map
                }, new JsonSerializerOptions { WriteIndented = true });
            }
            else
            {
                // A separate draft stage-map contract, not the existing stage-surfaces v2 DTO.
                // Legacy v1 consumers still receive exactly the previous schema.
                // The height range describes retained mesh AABBs BEFORE camera clipping.
                // Do not claim that it measures the visible fragments of clipped triangles.
                var captureMetadata = new Dictionary<string, object>
                {
                    ["mode"] = normalized.MaxVisibleY.HasValue
                        ? (normalized.ExcludedMeshPaths.Length == 0 ? "horizontalSection" : "horizontalSectionWithExclusions")
                        : (normalized.ExcludedMeshPaths.Length == 0 ? "standard" : "selectiveExclusion"),
                    ["excludedMeshPaths"] = normalized.ExcludedMeshPaths,
                    ["renderedGeometryHeightRange"] = new { minY = capture.RenderedBounds.Min.Y, maxY = capture.RenderedBounds.Max.Y }
                };
                if (normalized.MaxVisibleY.HasValue) captureMetadata["maxVisibleY"] = normalized.MaxVisibleY.Value;
                var advancedMap = new
                {
                    map.imageFile, map.widthPx, map.heightPx, map.imageSha256, map.bounds,
                    map.geometryHeightRange, map.projection, map.imageXAxis, map.imageYAxis,
                    floor = new { mode = "uniform", referenceY = normalized.ReferenceY },
                    capture = captureMetadata
                };
                var payload = new { schemaVersion = 2, stageId, name = sceneName, scenePath, map = advancedMap };
                string captureRevision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload))).ToLowerInvariant();
                json = JsonSerializer.Serialize(new
                {
                    payload.schemaVersion, payload.stageId, payload.name, payload.scenePath,
                    captureRevision, exportedAtUtc = DateTime.UtcNow.ToString("O"), payload.map
                }, new JsonSerializerOptions { WriteIndented = true });
            }

            // New folder on every export: old JSON/PNG pairs remain intact.
            string folder = Path.Combine(destination, $"{sceneName}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllBytes(Path.Combine(folder, "stage.png"), png);
                File.WriteAllText(Path.Combine(folder, "stage.json"), json);
            }
            catch
            {
                // Only delete this newly created export folder, never a user's previous export.
                Directory.Delete(folder, true);
                throw;
            }
            return folder;
        }

        /// <summary>The original map framing and pixel-to-world convention.</summary>
        private sealed record MapCaptureView(Vector2I Size, Vector3 Center, float WorldWidth,
            float WorldDepth, float CameraY, float Near, float Far) : IStageCaptureView
        {
            public static MapCaptureView Create(StageCaptureBounds bounds, float? maxVisibleY)
            {
                float requestedWidth = Mathf.Max(1f, (bounds.Max.X - bounds.Min.X) * PaddingFactor);
                float requestedDepth = Mathf.Max(1f, (bounds.Max.Z - bounds.Min.Z) * PaddingFactor);
                float pixelsPerUnit = LongestImageSide / Mathf.Max(requestedWidth, requestedDepth);
                int width = Mathf.Clamp(Mathf.RoundToInt(requestedWidth * pixelsPerUnit), MinimumImageSide, LongestImageSide);
                int height = Mathf.Clamp(Mathf.RoundToInt(requestedDepth * pixelsPerUnit), MinimumImageSide, LongestImageSide);
                float aspect = (float)width / height;
                float worldDepth = Mathf.Max(requestedDepth, requestedWidth / aspect);
                float worldWidth = worldDepth * aspect;
                Vector3 center = (bounds.Min + bounds.Max) * 0.5f;
                float cameraY = bounds.Max.Y + Mathf.Max(10f, (bounds.Max.Y - bounds.Min.Y) * 0.1f);
                float far = cameraY - bounds.Min.Y + 10f;
                if (!float.IsFinite(worldWidth) || !float.IsFinite(worldDepth) || !float.IsFinite(far))
                    throw new InvalidOperationException("The stage has invalid spatial bounds.");

                float near = 0.05f;
                if (maxVisibleY is float cut)
                {
                    if (!float.IsFinite(cut) || cut <= bounds.Min.Y)
                        throw new InvalidOperationException("Clipping Y must be above the minimum source geometry Y.");
                    // The camera looks straight down -Y. Orthographic size is independent of near.
                    // A cutoff above all geometry is a no-op; avoid a negative near distance.
                    near = Mathf.Max(near, cameraY - cut);
                    if (!float.IsFinite(near) || near >= far)
                        throw new InvalidOperationException("Invalid clipping plane for this stage.");
                }
                return new MapCaptureView(new Vector2I(width, height), center, worldWidth, worldDepth, cameraY, near, far);
            }

            public void ConfigureCamera(Camera3D camera)
            {
                camera.KeepAspect = Camera3D.KeepAspectEnum.Height;
                camera.Position = new Vector3(Center.X, CameraY, Center.Z);
                // The top edge is -Z; right is +X; the image's down direction is +Z.
                camera.LookAt(Center, Vector3.Forward);
                camera.SetOrthogonal(WorldDepth, Near, Far);
            }
        }
    }
#endif
}
