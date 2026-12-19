using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Satsuki.Models
{
    // Anchors use coordinates in the rectangle, not pixels or absolute Y.
    public sealed class GameSurfaceAnchor
    {
        [JsonRequired] public string SurfaceId { get; set; } = "";
        [JsonRequired] public double U { get; set; } = .5;
        [JsonRequired] public double V { get; set; } = .5;
    }

    public sealed class GameSurfaceConnection
    {
        [JsonRequired] public string Id { get; set; } = Guid.NewGuid().ToString("D");
        [JsonRequired] public string Name { get; set; } = "Connexion";
        [JsonRequired] public string Kind { get; set; } = "Walk";
        [JsonRequired] public bool Bidirectional { get; set; } = true;
        [JsonRequired] public GameSurfaceAnchor From { get; set; } = new();
        [JsonRequired] public GameSurfaceAnchor To { get; set; } = new();
    }

    public static class GameSurfaceConnections
    {
        public const int Limit = 1024;
        public static IReadOnlyList<string> Kinds { get; } =
            Array.AsReadOnly(new[] { "Walk", "Ramp", "Stairs", "Elevator", "Teleport", "Custom" });

        private static bool ValidId(string text, out Guid id) =>
            Guid.TryParseExact(text, "D", out id) && id != Guid.Empty;

        public static GameSurfaceInfo FindSurface(GameSurfaceProfile p, string id) =>
            p?.Surfaces?.FirstOrDefault(s => s != null && string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

        public static bool References(GameSurfaceConnection c, string surfaceId) =>
            c != null && (string.Equals(c.From?.SurfaceId, surfaceId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.To?.SurfaceId, surfaceId, StringComparison.OrdinalIgnoreCase));

        public static SurfaceVector Resolve(GameSurfaceProfile p, GameSurfaceAnchor anchor)
        {
            if (anchor == null || !ValidId(anchor.SurfaceId, out _) ||
                !double.IsFinite(anchor.U) || !double.IsFinite(anchor.V) ||
                anchor.U < 0 || anchor.U > 1 || anchor.V < 0 || anchor.V > 1)
                throw new InvalidOperationException("Ancrage invalide : U/V doivent appartenir a [0,1].");
            var s = FindSurface(p, anchor.SurfaceId);
            if (s == null) throw new InvalidOperationException("Surface d'ancrage introuvable.");
            if (!s.TraversalAllowed) throw new InvalidOperationException($"Deplacement interdit sur {s.Name}.");
            return GameSurfaceGeometry.PointAt(s, anchor.U, anchor.V);
        }

        // Every directional arc must have an unambiguous transition at the exact
        // same pair of anchors. Distinct doors on the same pair of planes are valid.
        private readonly record struct AnchorKey(Guid Id, double U, double V);
        private static AnchorKey Key(GameSurfaceAnchor a) => new(Guid.Parse(a.SurfaceId), a.U, a.V);

        public static void Validate(GameSurfaceProfile p)
        {
            if (p?.Connections == null || p.Connections.Count > Limit)
                throw new InvalidOperationException("Liste de connexions invalide ou trop grande.");
            var ids = new HashSet<Guid>();
            var arcs = new HashSet<(AnchorKey From, AnchorKey To)>();
            foreach (var c in p.Connections)
            {
                if (c == null || !ValidId(c.Id, out var id) || !ids.Add(id))
                    throw new InvalidOperationException("Identifiant de connexion absent ou duplique.");
                if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Length > 100 || !Kinds.Contains(c.Kind))
                    throw new InvalidOperationException($"Connexion invalide : {c.Name}.");
                try
                {
                    _ = Resolve(p, c.From);
                    _ = Resolve(p, c.To);
                    var a = Key(c.From); var b = Key(c.To);
                    if (a.Id == b.Id) throw new InvalidOperationException("Une transition doit relier deux surfaces distinctes.");
                    if (!arcs.Add((a, b)) || (c.Bidirectional && !arcs.Add((b, a))))
                        throw new InvalidOperationException("Une transition existe deja dans ce sens entre ces ancrages.");
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException($"Connexion {c.Name} : {ex.Message}", ex);
                }
            }
        }

        // Validate an edit atomically. No mutation of the actual profile if invalid.
        public static void Upsert(GameSurfaceProfile p, GameSurfaceConnection draft, string replacingId = null)
        {
            if (p == null || draft == null) throw new InvalidOperationException("Profil ou connexion absent.");
            var links = p.Connections.ToList();
            int index = replacingId == null ? -1 : links.FindIndex(c =>
                string.Equals(c.Id, replacingId, StringComparison.OrdinalIgnoreCase));
            if (replacingId != null && (index < 0 ||
                !string.Equals(draft.Id, replacingId, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("La connexion a modifier n'existe plus ou son UUID a change.");
            if (index >= 0) links[index] = draft;
            else links.Add(draft);
            var candidate = new GameSurfaceProfile
            {
                SchemaVersion = p.SchemaVersion, StageId = p.StageId,
                ProfileId = p.ProfileId, Surfaces = p.Surfaces, Connections = links
            };
            _ = GameSurfaceGeometry.Write(candidate, p.StageId);
            p.Connections = links;
        }
    }
}
