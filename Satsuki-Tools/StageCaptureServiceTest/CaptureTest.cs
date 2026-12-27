using Godot;
using Satsuki.addons.decor_manager.Tools;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using File = System.IO.File;

#if TOOLS
public partial class CaptureTest : Node
{
    private const string Fixture = "res://Fixture.tscn";
    private const string Workspace = "res://addons/decor_manager/DecorManager.tscn";
    private static readonly Vector3 ExpectedMin = new(0, 2, -7);
    private static readonly Vector3 ExpectedMax = new(4, 4, -1);

    public override async void _Ready()
    {
        string destination = Path.Combine(Path.GetTempPath(), $"satsuki-stage-capture-{Guid.NewGuid():N}");
        int exitCode = 1;
        try
        {
            Directory.CreateDirectory(destination);
            // Perspective framing exercises the shared pipeline independently of the map exporter.
            var result = await StageCaptureService.CaptureAsync<PerspectiveView>(
                this, Fixture, bounds => new PerspectiveView((bounds.Min + bounds.Max) * 0.5f, new Vector2I(640, 360)));
            Require(result.Bounds.Min.IsEqualApprox(ExpectedMin) && result.Bounds.Max.IsEqualApprox(ExpectedMax),
                "Bounds must exclude marked previews, hidden meshes and other viewports, but include genuine geometry.");
            AssertRedCenter(result.Png, 640, 360);
            await AssertNoCaptureViewport();
            GD.Print("PASS: alternate camera, isolated static geometry, valid perspective PNG");

            // Existing consumer contract: v1 metadata and PNG hash must still agree.
            string folder = await StageMapExporter.ExportAsync(this, Fixture, destination);
            string imagePath = Path.Combine(folder, "stage.png");
            byte[] png = File.ReadAllBytes(imagePath);
            using (var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "stage.json"))))
            {
                var root = json.RootElement;
                var map = root.GetProperty("map");
                var bounds = map.GetProperty("bounds");
                var heights = map.GetProperty("geometryHeightRange");
                Require(root.GetProperty("schemaVersion").GetInt32() == 1, "v1 schema version changed.");
                Require(root.GetProperty("stageId").GetString() == ResourceUid.IdToText(ResourceLoader.GetResourceUid(Fixture)),
                    "Saved scene UID changed.");
                Require(map.GetProperty("imageFile").GetString() == "stage.png" &&
                    map.GetProperty("projection").GetString() == "orthographic" &&
                    map.GetProperty("imageXAxis").GetString() == "+X" &&
                    map.GetProperty("imageYAxis").GetString() == "+Z", "v1 map orientation changed.");
                Require(map.GetProperty("widthPx").GetInt32() == 1365 && map.GetProperty("heightPx").GetInt32() == 2048,
                    "Unexpected v1 framing dimensions.");
                Require(Near(heights.GetProperty("minY").GetDouble(), 2) && Near(heights.GetProperty("maxY").GetDouble(), 4),
                    "Geometry height range changed.");
                double minX = bounds.GetProperty("minX").GetDouble(), maxX = bounds.GetProperty("maxX").GetDouble();
                double minZ = bounds.GetProperty("minZ").GetDouble(), maxZ = bounds.GetProperty("maxZ").GetDouble();
                Require(Near((minX + maxX) / 2, 2) && Near((minZ + maxZ) / 2, -4) &&
                    Near((maxX - minX) / (maxZ - minZ), 1365.0 / 2048), "v1 world bounds changed.");
                Require(map.GetProperty("imageSha256").GetString() == Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant(),
                    "PNG checksum mismatch.");
            }
            AssertRedCenter(png, 1365, 2048);
            await AssertNoCaptureViewport();
            GD.Print("PASS: original map export v1, orientation, dimensions, bounds, and PNG hash");

            await ExpectFailure<ArgumentException>(() => StageCaptureService.CaptureAsync<PerspectiveView>(
                this, Workspace, _ => new PerspectiveView(Vector3.Zero, new Vector2I(640, 360))));
            await ExpectFailure<ArgumentOutOfRangeException>(() => StageCaptureService.CaptureAsync<PerspectiveView>(
                this, Fixture, _ => new PerspectiveView(Vector3.Zero, new Vector2I(0, 360))));
            await ExpectFailure<InvalidOperationException>(() => StageCaptureService.CaptureAsync<FailingView>(
                this, Fixture, _ => new FailingView()));
            await AssertNoCaptureViewport();
            GD.Print("PASS: invalid workspace/dimensions, camera failure, and temporary viewport cleanup");

            await TestConfiguredMap(destination);
            exitCode = 0;
        }
        catch (Exception ex)
        {
            GD.PushError($"FAIL: {ex}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(destination)) Directory.Delete(destination, true);
            }
            catch (Exception ex)
            {
                GD.PushWarning($"Test cleanup failed: {ex.Message}");
                exitCode = 1;
            }
            GetTree().Quit(exitCode);
        }
    }

    private async Task TestConfiguredMap(string destination)
    {
        const string roofFixture = "res://RoofFixture.tscn";
        var inspection = StageCaptureService.Inspect(roofFixture);
        Require(inspection.Meshes.Select(m => m.Path).SequenceEqual(new[] { "Floor", "Structure/Roof" }),
            "The mesh selector must expose exact source paths.");
        Require(Near(inspection.Bounds.Min.Y, -3) && Near(inspection.Bounds.Max.Y, 3.5),
            "Full-stage vertical range must contain the roof and the floor.");
        float y = StageMapSettings.ParseReferenceY("-2,0");
        var settings = StageMapSettings.Create(y, new[] { "Structure/Roof", "Structure/Roof" }).ValidateFor(inspection);
        Require(settings.ExcludedMeshPaths.Length == 1, "Duplicate exclusions must be normalized.");
        string settingsDir = Path.Combine(destination, "test-settings");
        StageMapSettingsStore.Save(roofFixture, settings, settingsDir);
        var reloaded = StageMapSettingsStore.Load(roofFixture, settingsDir);
        Require(Near(reloaded.ReferenceY, -2) && reloaded.ExcludedMeshPaths.SequenceEqual(settings.ExcludedMeshPaths),
            "Stored per-stage settings did not round-trip.");
        Require(StageMapSettingsStore.Load(Fixture, settingsDir) == null, "Another stage must not inherit the roof selection.");

        // Before: roof obscures the floor. After: the red floor remains visible.
        string full = await StageMapExporter.ExportAsync(this, roofFixture, destination);
        byte[] fullPng = File.ReadAllBytes(Path.Combine(full, "stage.png"));
        using (var before = new Image())
        {
            Require(before.LoadPngFromBuffer(fullPng) == Error.Ok, "Cannot decode original roof capture.");
            var center = before.GetPixel(before.GetWidth() / 2, before.GetHeight() / 2);
            Require(center.B > 0.6f && center.B > center.R + 0.4f, "Original roof must cover the floor.");
        }

        string filtered = await StageMapExporter.ExportConfiguredAsync(this, roofFixture, destination, settings);
        byte[] filteredPng = File.ReadAllBytes(Path.Combine(filtered, "stage.png"));
        AssertRedCenter(filteredPng, 2048, 2048);
        using var v1 = JsonDocument.Parse(File.ReadAllText(Path.Combine(full, "stage.json")));
        using var v2 = JsonDocument.Parse(File.ReadAllText(Path.Combine(filtered, "stage.json")));
        var originalMap = v1.RootElement.GetProperty("map");
        var map = v2.RootElement.GetProperty("map");
        Require(v2.RootElement.GetProperty("schemaVersion").GetInt32() == 2, "Configured export must use the draft v2 schema.");
        Require(map.GetProperty("bounds").GetRawText() == originalMap.GetProperty("bounds").GetRawText() &&
            map.GetProperty("widthPx").GetInt32() == originalMap.GetProperty("widthPx").GetInt32() &&
            map.GetProperty("heightPx").GetInt32() == originalMap.GetProperty("heightPx").GetInt32(),
            "Masking a larger roof must NOT change the pixel-to-world mapping.");
        Require(Near(map.GetProperty("floor").GetProperty("referenceY").GetDouble(), -2),
            "Explicit reference Y must be exported, not the minimum geometry Y.");
        var capture = map.GetProperty("capture");
        Require(capture.GetProperty("mode").GetString() == "selectiveExclusion" &&
            capture.GetProperty("excludedMeshPaths")[0].GetString() == "Structure/Roof", "Exclusion metadata missing.");
        Require(Near(capture.GetProperty("renderedGeometryHeightRange").GetProperty("maxY").GetDouble(), -2),
            "The roof must be absent from rendered bounds.");
        Require(map.GetProperty("imageSha256").GetString() == Convert.ToHexString(SHA256.HashData(filteredPng)).ToLowerInvariant(),
            "Filtered PNG hash mismatch.");

        await ExpectFailure<InvalidOperationException>(() => StageMapExporter.PreviewAsync(this, roofFixture,
            StageMapSettings.Create(-2, new[] { "Old/Roof" })));
        await ExpectFailure<InvalidOperationException>(() => StageMapExporter.PreviewAsync(this, roofFixture,
            StageMapSettings.Create(-2, new[] { "Floor", "Structure/Roof" })));
        // Height clipping requires no selection, preserves the exact map framing and
        // must reveal the same red floor that manual exclusion revealed.
        var clippedSettings = StageMapSettings.Create(-2, Array.Empty<string>(), 1f).ValidateFor(inspection);
        StageMapSettingsStore.Save(roofFixture, clippedSettings, settingsDir);
        Require(StageMapSettingsStore.Load(roofFixture, settingsDir).MaxVisibleY == 1f, "Clipping settings did not round-trip.");
        string clipped = await StageMapExporter.ExportConfiguredAsync(this, roofFixture, destination, clippedSettings);
        AssertRedCenter(File.ReadAllBytes(Path.Combine(clipped, "stage.png")), 2048, 2048);
        using var clippedDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(clipped, "stage.json")));
        var clippedMap = clippedDoc.RootElement.GetProperty("map");
        var clipMeta = clippedMap.GetProperty("capture");
        Require(clipMeta.GetProperty("mode").GetString() == "horizontalSection" && Near(clipMeta.GetProperty("maxVisibleY").GetDouble(), 1), "Clipping metadata missing.");
        Require(clippedMap.GetProperty("bounds").GetRawText() == originalMap.GetProperty("bounds").GetRawText(), "Height clipping changed X/Z framing.");
        Require(Near(clipMeta.GetProperty("renderedGeometryHeightRange").GetProperty("maxY").GetDouble(), 3.5), "Retained mesh bounds must not be confused with raster clipping.");
        var negativeCut = StageMapSettings.Create(-2, Array.Empty<string>(), -1.5f);
        AssertRedCenter(await StageMapExporter.PreviewAsync(this, roofFixture, negativeCut), 2048, 2048);
        // Turning the cut off keeps the same original roof (no persistent geometry changes).
        using (var restoredImage = new Image())
        {
            Require(restoredImage.LoadPngFromBuffer(await StageMapExporter.PreviewAsync(this, roofFixture,
                StageMapSettings.Create(-2, Array.Empty<string>()))) == Error.Ok, "Cannot decode restored preview.");
            var pixel = restoredImage.GetPixel(restoredImage.GetWidth() / 2, restoredImage.GetHeight() / 2);
            Require(pixel.B > 0.6f && pixel.B > pixel.R + 0.4f, "Roof did not return after disabling clipping.");
        }
        var combined = StageMapSettings.Create(-2, new[] { "Structure/Roof" }, 1f);
        string combinedFolder = await StageMapExporter.ExportConfiguredAsync(this, roofFixture, destination, combined);
        AssertRedCenter(File.ReadAllBytes(Path.Combine(combinedFolder, "stage.png")), 2048, 2048);
        using var combinedDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(combinedFolder, "stage.json")));
        Require(combinedDoc.RootElement.GetProperty("map").GetProperty("capture").GetProperty("mode").GetString() == "horizontalSectionWithExclusions", "Combined mode missing.");
        await ExpectFailure<ArgumentException>(() => StageMapExporter.PreviewAsync(this, roofFixture, new StageMapSettings(-2, Array.Empty<string>(), -2)));
        await ExpectFailure<ArgumentException>(() => StageMapExporter.PreviewAsync(this, roofFixture, new StageMapSettings(-2, Array.Empty<string>(), float.NaN)));
        await ExpectFailure<InvalidOperationException>(() => StageMapExporter.PreviewAsync(this, roofFixture, StageMapSettings.Create(-5, Array.Empty<string>(), -4)));
        GD.Print("PASS: horizontal clipping, fixed framing, combined mode, persistence and invalid heights");
        // A subsequent unfiltered render still sees the roof; the source was never modified.
        var restored = StageCaptureService.Inspect(roofFixture);
        Require(Near(restored.Bounds.Max.Y, 3.5) && restored.Meshes.Count == 2, "Source geometry was altered.");
        await AssertNoCaptureViewport();
        GD.Print("PASS: configured floor reference, roof exclusion, fixed X/Z framing, v2 hash and invalid selection rejection");
    }

    private sealed record PerspectiveView(Vector3 Center, Vector2I Size) : IStageCaptureView
    {
        public void ConfigureCamera(Camera3D camera)
        {
            camera.KeepAspect = Camera3D.KeepAspectEnum.Height;
            camera.Position = Center + new Vector3(0, 3, 10);
            camera.LookAt(Center, Vector3.Up);
            camera.SetPerspective(65f, 0.05f, 100f);
        }
    }

    private sealed class FailingView : IStageCaptureView
    {
        public Vector2I Size => new(320, 180);
        public void ConfigureCamera(Camera3D camera) =>
            throw new InvalidOperationException("Intentional test camera failure after viewport attachment.");
    }

    private static void AssertRedCenter(byte[] png, int width, int height)
    {
        using var image = new Image();
        Require(image.LoadPngFromBuffer(png) == Error.Ok && image.GetWidth() == width && image.GetHeight() == height,
            "PNG could not be decoded at the expected resolution.");
        Color pixel = image.GetPixel(width / 2, height / 2);
        // Unshaded red fixture ensures an actual rendered mesh, not merely a nonempty background.
        Require(pixel.R > 0.6f && pixel.R > pixel.G + 0.4f && pixel.R > pixel.B + 0.4f,
            $"Expected the red mesh in the center of the image, got {pixel}.");
    }

    private async Task AssertNoCaptureViewport()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(GetChildCount() == 0, "A temporary capture node survived rendering.");
    }

    private static async Task ExpectFailure<T>(Func<Task> operation) where T : Exception
    {
        try { await operation(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.001;
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
