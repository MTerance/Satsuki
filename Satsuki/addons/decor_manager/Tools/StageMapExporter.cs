using Godot;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Environment = Godot.Environment;
using File = System.IO.File;

namespace Satsuki.addons.decor_manager.Tools
{
#if TOOLS
    /// <summary>
    /// Minimal offline stage export for AQW MVP-F. Only the saved scene's static
    /// geometry is rendered, in a separate world; the edited scene is never modified.
    /// </summary>
    public static class StageMapExporter
    {
        private const int LongestImageSide = 2048;
        private const int MinimumImageSide = 64;
        private const float PaddingFactor = 1.10f;

        public static async Task<string> ExportAsync(Node host, string scenePath, string destination)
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
            var packed = ResourceLoader.Load<PackedScene>(scenePath, "", ResourceLoader.CacheMode.IgnoreDeep)
                ?? throw new InvalidOperationException($"Unable to load {scenePath}.");

            var viewport = new SubViewport
            {
                Name = "StageMapCapture",
                OwnWorld3D = true,
                Disable3D = false,
                TransparentBg = false,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
            };
            Node source = null;
            try
            {
                // The source is never inserted in a SceneTree. No _Ready, runtime
                // managers, cameras, overlays or existing Decor Manager gizmos run in the capture.
                source = packed.Instantiate();
                if (source is not Node3D)
                    throw new InvalidOperationException("A stage must have a Node3D root.");
                var geometry = new Node3D { Name = "StaticGeometry" };
                viewport.AddChild(geometry);
                var bounds = new GeometryBounds();
                CopyStaticGeometry(source, geometry, Transform3D.Identity, true, bounds);
                if (!bounds.HasGeometry)
                    throw new InvalidOperationException("No visible static MeshInstance3D or MultiMeshInstance3D found.");
                source.Free();
                source = null;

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

                viewport.Size = new Vector2I(width, height);
                // Lighting is deterministic and independent of the runtime environment.
                viewport.AddChild(new WorldEnvironment
                {
                    Environment = new Environment
                    {
                        BackgroundMode = Environment.BGMode.Color,
                        BackgroundColor = new Color(0.18f, 0.20f, 0.23f),
                        AmbientLightSource = Environment.AmbientSource.Color,
                        AmbientLightColor = Colors.White,
                        AmbientLightEnergy = 0.8f
                    }
                });
                viewport.AddChild(new DirectionalLight3D
                {
                    RotationDegrees = new Vector3(-60f, -35f, 0f),
                    LightEnergy = 0.8f,
                    ShadowEnabled = false
                });
                var camera = new Camera3D { KeepAspect = Camera3D.KeepAspectEnum.KeepHeight };
                viewport.AddChild(camera);
                host.AddChild(viewport);
                camera.Position = new Vector3(center.X, cameraY, center.Z);
                // The top edge is -Z; right is +X; the image's down direction is +Z.
                camera.LookAt(center, Vector3.Forward);
                camera.SetOrthogonal(worldDepth, 0.05f, far);
                camera.MakeCurrent();
                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
                await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree())
                    throw new InvalidOperationException("The stage export was interrupted.");
                await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!GodotObject.IsInstanceValid(viewport) || !GodotObject.IsInstanceValid(host) || !host.IsInsideTree())
                    throw new InvalidOperationException("The stage export was interrupted.");
                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
                using var image = viewport.GetTexture().GetImage();
                if (image == null || image.IsEmpty() || image.GetWidth() != width || image.GetHeight() != height)
                    throw new InvalidOperationException("Godot did not produce the expected map image.");
                byte[] png = image.SavePngToBuffer();
                if (png.Length == 0)
                    throw new InvalidOperationException("PNG encoding failed.");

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
                var payload = new { schemaVersion = 1, stageId, name = sceneName, scenePath, map };
                string captureRevision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload))).ToLowerInvariant();
                string json = JsonSerializer.Serialize(new
                {
                    payload.schemaVersion, payload.stageId, payload.name, payload.scenePath,
                    captureRevision, exportedAtUtc = DateTime.UtcNow.ToString("O"), payload.map
                }, new JsonSerializerOptions { WriteIndented = true });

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
            finally
            {
                if (GodotObject.IsInstanceValid(source)) source.Free();
                if (GodotObject.IsInstanceValid(viewport))
                {
                    if (viewport.IsInsideTree()) viewport.QueueFree();
                    else viewport.Free();
                }
            }
        }

        private static void CopyStaticGeometry(Node source, Node3D target, Transform3D parentTransform,
            bool parentVisible, GeometryBounds bounds)
        {
            // Do not traverse viewports: they are different rendering worlds (e.g. display screens).
            if (source is Viewport || source is CanvasLayer || source is Control) return;

            Transform3D transform = Transform3D.Identity;
            bool visible = true;
            if (source is Node3D node3D)
            {
                transform = node3D.TopLevel ? node3D.Transform : parentTransform * node3D.Transform;
                visible = parentVisible && node3D.Visible;
            }
            if (!visible) return;

            if (source is MeshInstance3D mesh && mesh.Mesh != null)
            {
                var copy = new MeshInstance3D
                {
                    Mesh = mesh.Mesh,
                    Transform = transform,
                    MaterialOverride = mesh.MaterialOverride,
                    MaterialOverlay = mesh.MaterialOverlay
                };
                for (int i = 0; i < mesh.GetSurfaceOverrideMaterialCount(); i++)
                {
                    var material = mesh.GetSurfaceOverrideMaterial(i);
                    if (material != null) copy.SetSurfaceOverrideMaterial(i, material);
                }
                target.AddChild(copy);
                bounds.Include(mesh.Mesh.GetAabb(), transform);
            }
            else if (source is MultiMeshInstance3D multi && multi.Multimesh != null && multi.Multimesh.Mesh != null)
            {
                target.AddChild(new MultiMeshInstance3D
                {
                    Multimesh = multi.Multimesh,
                    Transform = transform,
                    MaterialOverride = multi.MaterialOverride,
                    MaterialOverlay = multi.MaterialOverlay
                });
                bounds.Include(multi.Multimesh.GetAabb(), transform);
            }
            foreach (Node child in source.GetChildren())
                CopyStaticGeometry(child, target, transform, visible, bounds);
        }

        private sealed class GeometryBounds
        {
            public bool HasGeometry { get; private set; }
            public Vector3 Min { get; private set; }
            public Vector3 Max { get; private set; }

            public void Include(Aabb localBounds, Transform3D transform)
            {
                // Include all eight corners so rotations, translations and scale
                // (including the root transform) are reflected in world bounds.
                for (int i = 0; i < 8; i++)
                {
                    Vector3 point = transform * localBounds.GetEndpoint(i);
                    if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
                        throw new InvalidOperationException("A mesh has non-finite world coordinates.");
                    if (!HasGeometry)
                    {
                        Min = Max = point;
                        HasGeometry = true;
                    }
                    else
                    {
                        Min = new Vector3(Mathf.Min(Min.X, point.X), Mathf.Min(Min.Y, point.Y), Mathf.Min(Min.Z, point.Z));
                        Max = new Vector3(Mathf.Max(Max.X, point.X), Mathf.Max(Max.Y, point.Y), Mathf.Max(Max.Z, point.Z));
                    }
                }
            }
        }
    }
#endif
}
