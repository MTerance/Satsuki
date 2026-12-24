using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Environment = Godot.Environment;

namespace Satsuki.addons.decor_manager.Tools
{
#if TOOLS
    internal readonly record struct StageCaptureBounds(Vector3 Min, Vector3 Max);

    /// <summary>A capture-specific framing strategy for the isolated camera.</summary>
    internal interface IStageCaptureView
    {
        Vector2I Size { get; }
        // Called with a fresh camera already in the capture tree, never the editor camera.
        void ConfigureCamera(Camera3D camera);
    }

    internal sealed record StageCaptureResult<TView>(TView View, StageCaptureBounds Bounds, StageCaptureBounds RenderedBounds, byte[] Png)
        where TView : class, IStageCaptureView;

    internal sealed record StageCaptureMeshInfo(string Path, StageCaptureBounds Bounds);
    internal sealed record StageCaptureInspection(StageCaptureBounds Bounds, IReadOnlyList<StageCaptureMeshInfo> Meshes);

    /// <summary>
    /// Common offline rendering pipeline for saved stage assets.
    /// Only whitelisted static geometry is copied into a new world. The source scene,
    /// its scripts, and the Decor Manager workspace are never added to the capture tree.
    /// Neutral lighting is retained for the v1 cartographic export; photographic lighting
    /// will be a separate rendering policy, not a change to the cartographic projection.
    /// Call from Godot's main/editor thread.
    /// </summary>
    internal static class StageCaptureService
    {
        private const int MaxImageSide = 4096;

        public static async Task<StageCaptureResult<TView>> CaptureAsync<TView>(
            Node host, string scenePath, Func<StageCaptureBounds, TView> createView,
            IReadOnlyCollection<string> excludedMeshPaths = null)
            where TView : class, IStageCaptureView
        {
            ValidateHost(host);
            if (createView == null)
                throw new ArgumentNullException(nameof(createView));
            var excluded = new HashSet<string>(excludedMeshPaths ?? Array.Empty<string>(), StringComparer.Ordinal);
            var missing = new HashSet<string>(excluded, StringComparer.Ordinal);
            var packed = LoadSource(scenePath);
            var viewport = new SubViewport
            {
                Name = "StageCapture",
                OwnWorld3D = true,
                Disable3D = false,
                TransparentBg = false,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
            };
            Node source = null;
            try
            {
                // Instantiation remains detached: no _EnterTree / _Ready of the source.
                source = packed.Instantiate();
                if (source is not Node3D)
                    throw new InvalidOperationException("A stage must have a Node3D root.");

                var geometry = new Node3D { Name = "StaticGeometry" };
                viewport.AddChild(geometry);
                var geometryBounds = new GeometryBounds();
                var renderedBounds = new GeometryBounds();
                VisitStaticGeometry(source, Transform3D.Identity, true, ".", (mesh, transform, aabb, path) =>
                {
                    // Frame the complete source, even if a roof is excluded. Thus the
                    // same X/Z pixel-to-world mapping is preserved across captures.
                    geometryBounds.Include(aabb, transform);
                    if (excluded.Contains(path))
                    {
                        missing.Remove(path);
                        return;
                    }
                    CopyMesh(mesh, geometry, transform);
                    renderedBounds.Include(aabb, transform);
                });
                if (missing.Count > 0)
                    throw new InvalidOperationException("Selected mesh paths no longer exist or are not visible: " +
                        string.Join(", ", missing.OrderBy(x => x, StringComparer.Ordinal)));
                var bounds = geometryBounds.Snapshot();
                var visibleBounds = renderedBounds.Snapshot();

                source.Free();
                source = null;

                var view = createView(bounds) ?? throw new InvalidOperationException("No capture view was provided.");
                var size = view.Size;
                if (size.X < 2 || size.Y < 2 || size.X > MaxImageSide || size.Y > MaxImageSide)
                    throw new ArgumentOutOfRangeException(nameof(createView), "Capture dimensions must be between 2 and 4096 pixels per side.");

                viewport.Size = size;
                AddNeutralLighting(viewport);
                var camera = new Camera3D();
                viewport.AddChild(camera);
                ValidateHost(host);
                host.AddChild(viewport);
                view.ConfigureCamera(camera);
                camera.MakeCurrent();

                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
                await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                ValidateCapture(host, viewport);
                await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                ValidateCapture(host, viewport);

                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
                using var image = viewport.GetTexture().GetImage();
                if (image == null || image.IsEmpty() || image.GetWidth() != size.X || image.GetHeight() != size.Y)
                    throw new InvalidOperationException("Godot did not produce the expected capture image.");
                byte[] png = image.SavePngToBuffer();
                if (png.Length == 0)
                    throw new InvalidOperationException("PNG encoding failed.");

                return new StageCaptureResult<TView>(view, bounds, visibleBounds, png);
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

        private static void ValidateHost(Node host)
        {
            if (!GodotObject.IsInstanceValid(host) || host.IsQueuedForDeletion() || !host.IsInsideTree())
                throw new InvalidOperationException("The capture host is no longer available.");
        }

        private static void ValidateCapture(Node host, SubViewport viewport)
        {
            ValidateHost(host);
            if (!GodotObject.IsInstanceValid(viewport) || viewport.IsQueuedForDeletion() || !viewport.IsInsideTree())
                throw new InvalidOperationException("The stage capture was interrupted.");
        }

        private static void AddNeutralLighting(SubViewport viewport)
        {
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
        }

        private static PackedScene LoadSource(string scenePath)
        {
            if (string.IsNullOrWhiteSpace(scenePath) || !scenePath.StartsWith("res://", StringComparison.Ordinal)
                || scenePath == SceneManager.WorkspaceScenePath)
                throw new ArgumentException("Select a saved Godot stage scene, not the Decor Manager workspace.", nameof(scenePath));
            return ResourceLoader.Load<PackedScene>(scenePath, "", ResourceLoader.CacheMode.IgnoreDeep)
                ?? throw new InvalidOperationException($"Unable to load {scenePath}.");
        }

        // Source inspection uses the same visibility, transform and whitelist rules as the renderer.
        // Paths are relative to the saved stage root, not to the temporary editor workspace.
        public static StageCaptureInspection Inspect(string scenePath)
        {
            Node source = null;
            try
            {
                source = LoadSource(scenePath).Instantiate();
                if (source is not Node3D)
                    throw new InvalidOperationException("A stage must have a Node3D root.");
                var total = new GeometryBounds();
                var meshes = new List<StageCaptureMeshInfo>();
                VisitStaticGeometry(source, Transform3D.Identity, true, ".", (mesh, transform, aabb, path) =>
                {
                    total.Include(aabb, transform);
                    var individual = new GeometryBounds();
                    individual.Include(aabb, transform);
                    meshes.Add(new StageCaptureMeshInfo(path, individual.Snapshot()));
                });
                return new StageCaptureInspection(total.Snapshot(),
                    meshes.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray());
            }
            finally
            {
                if (GodotObject.IsInstanceValid(source)) source.Free();
            }
        }

        private static void VisitStaticGeometry(Node source, Transform3D parentTransform,
            bool parentVisible, string path, Action<Node3D, Transform3D, Aabb, string> visit)
        {
            // Different worlds and SSS preview subtrees are never part of a stage capture.
            if (source is Viewport || source is CanvasLayer || source is Control ||
                source.HasMeta(SceneManager.PreviewMeta)) return;

            Transform3D transform = Transform3D.Identity;
            bool visible = true;
            if (source is Node3D node3D)
            {
                transform = node3D.TopLevel ? node3D.Transform : parentTransform * node3D.Transform;
                visible = parentVisible && node3D.Visible;
            }
            if (!visible) return;

            if (source is MeshInstance3D mesh && mesh.Mesh != null)
                visit(mesh, transform, mesh.Mesh.GetAabb(), path);
            else if (source is MultiMeshInstance3D multi && multi.Multimesh != null && multi.Multimesh.Mesh != null)
                visit(multi, transform, multi.Multimesh.GetAabb(), path);

            foreach (Node child in source.GetChildren())
            {
                string childPath = path == "." ? child.Name.ToString() : $"{path}/{child.Name}";
                VisitStaticGeometry(child, transform, visible, childPath, visit);
            }
        }

        private static void CopyMesh(Node3D source, Node3D target, Transform3D transform)
        {
            if (source is MeshInstance3D mesh)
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
            }
            else if (source is MultiMeshInstance3D multi)
            {
                target.AddChild(new MultiMeshInstance3D
                {
                    Multimesh = multi.Multimesh,
                    Transform = transform,
                    MaterialOverride = multi.MaterialOverride,
                    MaterialOverlay = multi.MaterialOverlay
                });
            }
        }

        private sealed class GeometryBounds
        {
            public bool HasGeometry { get; private set; }
            public Vector3 Min { get; private set; }
            public Vector3 Max { get; private set; }

            public StageCaptureBounds Snapshot()
            {
                if (!HasGeometry)
                    throw new InvalidOperationException("No visible static geometry remains in the stage capture.");
                return new StageCaptureBounds(Min, Max);
            }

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
