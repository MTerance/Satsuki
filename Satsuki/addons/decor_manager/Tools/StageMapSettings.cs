using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using File = System.IO.File;

namespace Satsuki.addons.decor_manager.Tools
{
#if TOOLS
    /// <summary>Explicit uniform floor reference and exact source mesh paths, never editor nodes.</summary>
    internal sealed record StageMapSettings(float ReferenceY, string[] ExcludedMeshPaths, float? MaxVisibleY = null)
    {
        public static StageMapSettings Create(float referenceY, IEnumerable<string> excludedPaths, float? maxVisibleY = null)
        {
            if (!float.IsFinite(referenceY))
                throw new ArgumentException("Enter a finite floor height (Godot Y).");
            if (maxVisibleY.HasValue && (!float.IsFinite(maxVisibleY.Value) || maxVisibleY.Value <= referenceY))
                throw new ArgumentException("Clipping Y must be finite and strictly above the floor reference Y.");
            var paths = (excludedPaths ?? Array.Empty<string>()).ToArray();
            if (paths.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("A selected mesh path is empty.");
            return new StageMapSettings(referenceY, paths.Distinct(StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal).ToArray(), maxVisibleY);
        }

        public static float ParseReferenceY(string text)
        {
            if (!float.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
                throw new ArgumentException("Enter the floor reference Y, e.g. 0.15 or -3,5.");
            return value;
        }

        public StageMapSettings ValidateFor(StageCaptureInspection inspection)
        {
            var normalized = Create(ReferenceY, ExcludedMeshPaths, MaxVisibleY);
            if (normalized.MaxVisibleY is float cut && cut <= inspection.Bounds.Min.Y)
                throw new InvalidOperationException("Clipping Y must be above the minimum source geometry Y.");
            var known = inspection.Meshes.Select(m => m.Path).ToHashSet(StringComparer.Ordinal);
            var stale = normalized.ExcludedMeshPaths.Where(p => !known.Contains(p)).ToArray();
            if (stale.Length > 0)
                throw new InvalidOperationException("The saved mesh selection contains obsolete paths. Clear exclusions and select again: " +
                    string.Join(", ", stale));
            if (normalized.ExcludedMeshPaths.Length >= known.Count)
                throw new InvalidOperationException("At least one visible stage mesh must remain.");
            return normalized;
        }
    }

    /// <summary>Stage-level local editor settings, indexed by resource UID. No profile/SQLite changes.</summary>
    internal static class StageMapSettingsStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        public static string GetStageId(string scenePath)
        {
            long uid = ResourceLoader.GetResourceUid(scenePath);
            if (uid < 0)
                throw new InvalidOperationException("Save the stage scene in Godot to obtain its resource UID.");
            string id = ResourceUid.IdToText(uid);
            if (!Regex.IsMatch(id, "^uid://[a-z0-9]+$"))
                throw new InvalidOperationException("Invalid stage UID.");
            return id;
        }

        private sealed record StoredSettings(int SchemaVersion, string StageId, float? ReferenceY, string[] ExcludedMeshPaths, float? MaxVisibleY = null);

        private static string GetPath(string stageId, string directory) =>
            Path.Combine(directory ?? ProjectSettings.GlobalizePath("user://stage-map-settings"), stageId.Substring("uid://".Length) + ".json");

        public static StageMapSettings Load(string scenePath, string localDirectory = null)
        {
            string stageId = GetStageId(scenePath);
            string path = GetPath(stageId, localDirectory);
            if (!File.Exists(path)) return null;
            var stored = JsonSerializer.Deserialize<StoredSettings>(File.ReadAllText(path), Options);
            if (stored == null || stored.SchemaVersion != 1 || stored.StageId != stageId || !stored.ReferenceY.HasValue || stored.ExcludedMeshPaths == null)
                throw new InvalidOperationException("Invalid saved map settings. No existing settings were overwritten.");
            return StageMapSettings.Create(stored.ReferenceY.Value, stored.ExcludedMeshPaths, stored.MaxVisibleY);
        }

        public static void Save(string scenePath, StageMapSettings settings, string localDirectory = null)
        {
            string stageId = GetStageId(scenePath);
            var normalized = StageMapSettings.Create(settings.ReferenceY, settings.ExcludedMeshPaths, settings.MaxVisibleY);
            string path = GetPath(stageId, localDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                var stored = new StoredSettings(1, stageId, normalized.ReferenceY, normalized.ExcludedMeshPaths, normalized.MaxVisibleY);
                File.WriteAllText(temporary, JsonSerializer.Serialize(stored, Options));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
#endif
}
