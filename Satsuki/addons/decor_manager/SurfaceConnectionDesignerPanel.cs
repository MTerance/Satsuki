using Godot;
using Satsuki.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Satsuki.addons.decor_manager
{
#if TOOLS
    [Tool]
    public partial class SurfaceConnectionDesignerPanel : VBoxContainer
    {
        private readonly SceneManager _scene = SceneManager.Instance;
        private Func<bool> _canEdit;
        private Action _capture;
        private GameSurfaceProfile _profile;
        private GameSurfaceInfo[] _choices = Array.Empty<GameSurfaceInfo>();
        private ItemList _list;
        private VBoxContainer _form;
        private Button _new, _apply, _cancel, _delete;
        private Label _status, _points;
        private LineEdit _name;
        private OptionButton _kind, _from, _to;
        private SpinBox[] _uv;
        private readonly double[] _uvExact = { .5, .5, .5, .5 };
        private CheckButton _both, _show, _xray;
        private string _editingId, _draftId;
        private bool _dirty, _filling, _editing;
        private MeshInstance3D _preview;
        private ImmediateMesh _mesh;
        private StandardMaterial3D _material;
        private Drawing[] _lastDrawing = Array.Empty<Drawing>();
        private double _previewElapsed;
        private readonly record struct Drawing(Vector3 A, Vector3 B, bool Bidirectional, Color Color);

        public bool HasPendingDraft => _editing && _dirty;
        private bool Active => IsInsideTree() && !IsQueuedForDeletion() && _scene.IsWorkspaceActive();
        private bool Editable => Active && (_canEdit?.Invoke() ?? false);

        // Configure before AddChild; all edits remain in the profile owned by the parent.
        public void Configure(Func<bool> canEdit, Action capture)
        {
            _canEdit = canEdit;
            _capture = capture;
        }

        public override void _Ready()
        {
            AddChild(new HSeparator());
            var fold = new CheckButton { Text = "Connexions entre surfaces (F2.3)", ButtonPressed = true };
            AddChild(fold);
            var body = new VBoxContainer();
            AddChild(body);
            fold.Toggled += v => body.Visible = v;
            _status = LabelIn(body, "Creer des transitions explicites.");
            _show = new CheckButton { Text = "Afficher les connexions", ButtonPressed = true };
            _xray = new CheckButton { Text = "Connexions visibles a travers le decor", ButtonPressed = false };
            body.AddChild(_show);
            body.AddChild(_xray);
            _list = new ItemList { CustomMinimumSize = new Vector2(0, 100) };
            body.AddChild(_list);
            _list.ItemSelected += i => SelectLink((int)i);
            var buttons = new HBoxContainer();
            body.AddChild(buttons);
            _new = ButtonIn(buttons, "Nouvelle", BeginNew);
            _delete = ButtonIn(buttons, "Supprimer", DeleteSelected);
            _form = new VBoxContainer();
            body.AddChild(_form);
            LabelIn(_form, "Nom");
            _name = new LineEdit { MaxLength = 100 };
            _form.AddChild(_name);
            _name.TextChanged += _ => MarkDirty();
            LabelIn(_form, "Type de passage");
            _kind = new OptionButton();
            foreach (string kind in GameSurfaceConnections.Kinds) _kind.AddItem(kind);
            _form.AddChild(_kind);
            _kind.ItemSelected += _ => MarkDirty();
            _both = new CheckButton { Text = "Bidirectionnel (sinon origine vers destination)", ButtonPressed = true };
            _form.AddChild(_both);
            _both.Toggled += _ => MarkDirty();
            _uv = new SpinBox[4];
            _from = BuildEndpoint("Origine (A)", 0);
            _to = BuildEndpoint("Destination (B)", 2);
            _points = LabelIn(_form, "");
            LabelIn(_form, "Ligne de liaison indicative, pas un trajet de navigation valide.");
            var actions = new HBoxContainer();
            _form.AddChild(actions);
            _apply = ButtonIn(actions, "Appliquer", ApplyDraft);
            _cancel = ButtonIn(actions, "Annuler la saisie", CancelDraft);
            _form.Hide();
            SetProcess(true);
        }

        private static Label LabelIn(Control parent, string text)
        {
            var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            parent.AddChild(label);
            return label;
        }

        private static Button ButtonIn(Control parent, string text, Action action)
        {
            var button = new Button { Text = text };
            button.Pressed += action;
            parent.AddChild(button);
            return button;
        }

        private OptionButton BuildEndpoint(string title, int offset)
        {
            LabelIn(_form, title);
            var surfaces = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            _form.AddChild(surfaces);
            surfaces.ItemSelected += _ => MarkDirty();
            for (int i = 0; i < 2; i++)
            {
                LabelIn(_form, i == 0 ? "U (largeur, 0 a 1)" : "V (profondeur, 0 a 1)");
                var spin = new SpinBox { MinValue = 0, MaxValue = 1, Step = .001, Value = .5 };
                int index = offset + i;
                _uv[index] = spin;
                _form.AddChild(spin);
                spin.ValueChanged += value =>
                {
                    if (!_filling && Editable && _editing) { _uvExact[index] = value; MarkDirty(); }
                };
            }
            var presets = new OptionButton();
            foreach (var label in new[] { "Placer au...", "Centre", "Bord U min", "Bord U max", "Bord V min", "Bord V max" })
                presets.AddItem(label);
            _form.AddChild(presets);
            presets.ItemSelected += i =>
            {
                if (Editable && _editing && i > 0)
                {
                    _uvExact[offset] = i == 2 ? 0 : i == 3 ? 1 : .5;
                    _uvExact[offset + 1] = i == 4 ? 0 : i == 5 ? 1 : .5;
                    _uv[offset].SetValueNoSignal(_uvExact[offset]);
                    _uv[offset + 1].SetValueNoSignal(_uvExact[offset + 1]);
                    MarkDirty();
                }
                presets.Select(0);
            };
            return surfaces;
        }

        private void MarkDirty()
        {
            if (!_filling && Editable && _editing)
            {
                _dirty = true;
                _status.Text = "Saisie non appliquee. Appliquer ou annuler avant Save / Export.";
            }
        }

        public void BindProfile(GameSurfaceProfile profile)
        {
            if (!Active) return;
            _profile = profile;
            _editingId = null;
            _draftId = null;
            _editing = _dirty = false;
            _form.Hide();
            _choices = Array.Empty<GameSurfaceInfo>();
            RefreshSurfaces(profile);
            _status.Text = profile == null ? "Charger un profil avec des surfaces." :
                $"{profile.Connections.Count} connexion(s).";
            ClearPreview();
        }

        private string ChoiceId(OptionButton option) =>
            option.Selected >= 0 && option.Selected < _choices.Length ? _choices[option.Selected].Id : null;

        private int ChoiceIndex(string id) =>
            Array.FindIndex(_choices, s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

        public void RefreshSurfaces(GameSurfaceProfile profile)
        {
            if (!Active) return;
            if (!ReferenceEquals(profile, _profile)) { BindProfile(profile); return; }
            string a = ChoiceId(_from), b = ChoiceId(_to);
            _choices = _profile?.Surfaces.ToArray() ?? Array.Empty<GameSurfaceInfo>();
            _filling = true;
            try
            {
                foreach (var field in new[] { _from, _to })
                {
                    field.Clear();
                    foreach (var s in _choices)
                        field.AddItem(s.Name + " [" + s.Level + "] " + s.Id.Substring(0,8) + (s.TraversalAllowed ? "" : " - interdit"));
                }
                _from.Select(ChoiceIndex(a));
                _to.Select(ChoiceIndex(b));
            }
            finally { _filling = false; }
            RefreshList();
        }

        private int LinkIndex(string id) =>
            _profile?.Connections.FindIndex(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) ?? -1;

        private void RefreshList()
        {
            _list.Clear();
            if (_profile == null) return;
            foreach (var c in _profile.Connections)
            {
                string a = GameSurfaceConnections.FindSurface(_profile, c.From.SurfaceId)?.Name ?? "?";
                string b = GameSurfaceConnections.FindSurface(_profile, c.To.SurfaceId)?.Name ?? "?";
                _list.AddItem($"{c.Name}: {a} {(c.Bidirectional ? "<->" : "->")} {b} ({c.Kind})");
            }
            int i = LinkIndex(_editingId);
            if (i >= 0) _list.Select(i);
        }

        public bool ReferencesSurface(string id) =>
            _profile?.Connections.Any(c => GameSurfaceConnections.References(c, id)) == true;

        private void BeginNew()
        {
            if (!Editable || _profile == null) return;
            if (HasPendingDraft) { _status.Text = "Appliquer ou annuler la saisie en cours."; return; }
            if (_profile.Connections.Count >= GameSurfaceConnections.Limit) return;
            var eligible = _choices.Where(s => s.TraversalAllowed).Take(2).ToArray();
            if (eligible.Length != 2) { _status.Text = "Deux surfaces traversables sont necessaires."; return; }
            _editingId = null;
            _list.DeselectAll();
            LoadFields(new GameSurfaceConnection
            {
                Name = "Connexion " + (_profile.Connections.Count + 1),
                From = new GameSurfaceAnchor { SurfaceId = eligible[0].Id },
                To = new GameSurfaceAnchor { SurfaceId = eligible[1].Id }
            });
            _dirty = true;
            _status.Text = "Nouvelle connexion : choisir les ancrages puis Appliquer.";
        }

        private void SelectLink(int index)
        {
            if (!Editable || _profile == null || index < 0 || index >= _profile.Connections.Count) return;
            if (HasPendingDraft)
            {
                _list.DeselectAll();
                int previous = LinkIndex(_editingId);
                if (previous >= 0) _list.Select(previous);
                _status.Text = "Appliquer ou annuler la saisie avant de changer de connexion.";
                return;
            }
            var c = _profile.Connections[index];
            _editingId = c.Id;
            LoadFields(c);
            _status.Text = "Connexion selectionnee.";
        }

        private void LoadFields(GameSurfaceConnection c)
        {
            _filling = true;
            try
            {
                _draftId = c.Id;
                _name.Text = c.Name;
                _kind.Select(Array.IndexOf(GameSurfaceConnections.Kinds.ToArray(), c.Kind));
                _both.ButtonPressed = c.Bidirectional;
                _from.Select(ChoiceIndex(c.From.SurfaceId));
                _to.Select(ChoiceIndex(c.To.SurfaceId));
                _uvExact[0] = c.From.U; _uvExact[1] = c.From.V;
                _uvExact[2] = c.To.U; _uvExact[3] = c.To.V;
                for (int i = 0; i < _uvExact.Length; ++i) _uv[i].SetValueNoSignal(_uvExact[i]);
                _editing = true;
                _dirty = false;
                _form.Show();
            }
            finally { _filling = false; }
        }

        private GameSurfaceConnection ReadFields()
        {
            if (!_editing || _kind.Selected < 0 || _kind.Selected >= GameSurfaceConnections.Kinds.Count)
                throw new InvalidOperationException("Choisir un type de connexion.");
            return new GameSurfaceConnection
            {
                Id = _draftId, Name = _name.Text.Trim(), Kind = GameSurfaceConnections.Kinds[_kind.Selected],
                Bidirectional = _both.ButtonPressed,
                From = new GameSurfaceAnchor { SurfaceId = ChoiceId(_from), U = _uvExact[0], V = _uvExact[1] },
                To = new GameSurfaceAnchor { SurfaceId = ChoiceId(_to), U = _uvExact[2], V = _uvExact[3] }
            };
        }

        private void ApplyDraft()
        {
            if (!Editable || !_editing || !_dirty) return;
            try
            {
                _capture?.Invoke();
                var draft = ReadFields();
                GameSurfaceConnections.Upsert(_profile, draft, _editingId);
                _editingId = draft.Id;
                _dirty = false;
                LoadFields(draft);
                RefreshList();
                _status.Text = "Connexion appliquee. Sauvegarder le profil pour la conserver.";
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        private void CancelDraft()
        {
            if (!Editable) return;
            int index = LinkIndex(_editingId);
            if (index >= 0) LoadFields(_profile.Connections[index]);
            else
            {
                _editing = _dirty = false;
                _editingId = _draftId = null;
                _form.Hide();
            }
            RefreshList();
            _status.Text = "Saisie annulee.";
        }

        private void DeleteSelected()
        {
            if (!Editable || HasPendingDraft) return;
            int index = LinkIndex(_editingId);
            if (index < 0) return;
            _profile.Connections.RemoveAt(index);
            _editing = _dirty = false;
            _editingId = _draftId = null;
            _form.Hide();
            RefreshList();
            _status.Text = "Connexion supprimee du brouillon. Sauvegarder le profil.";
        }

        public override void _Process(double delta)
        {
            if (!Active) return;
            bool editable = Editable;
            _new.Disabled = !editable || HasPendingDraft || _profile == null ||
                _profile.Connections.Count >= GameSurfaceConnections.Limit || _choices.Count(s => s.TraversalAllowed) < 2;
            _apply.Disabled = !editable || !HasPendingDraft;
            _cancel.Disabled = !editable || !HasPendingDraft;
            _delete.Disabled = !editable || HasPendingDraft || LinkIndex(_editingId) < 0;
            _previewElapsed += delta;
            if (_previewElapsed >= .08)
            {
                _previewElapsed = 0;
                RefreshPreview();
            }
        }

        private static Vector3 ToGodot(SurfaceVector p) => new((float)p.X, (float)p.Y, (float)p.Z);

        private bool TryDrawing(GameSurfaceConnection c, Color color, out Drawing d)
        {
            d = default;
            try
            {
                var a = GameSurfaceConnections.Resolve(_profile, c.From);
                var b = GameSurfaceConnections.Resolve(_profile, c.To);
                d = new Drawing(ToGodot(a), ToGodot(b), c.Bidirectional, color);
                return true;
            }
            catch (Exception) { return false; } // Incomplete draft; never save invalid references.
        }

        private void RefreshPreview()
        {
            var drawings = new List<Drawing>();
            if (_profile != null)
            {
                foreach (var c in _profile.Connections)
                {
                    bool selected = _editingId != null && c.Id == _editingId;
                    if (selected && HasPendingDraft) continue; // Show the draft instead of old anchors.
                    if (TryDrawing(c, selected ? new Color(1f,.72f,.2f) : new Color(.36f,.8f,1f), out var d))
                        drawings.Add(d);
                }
                if (_editing)
                {
                    try
                    {
                        var draft = ReadFields();
                        var a = GameSurfaceConnections.Resolve(_profile, draft.From);
                        var b = GameSurfaceConnections.Resolve(_profile, draft.To);
                        _points.Text = $"A: ({a.X:F3}, {a.Y:F3}, {a.Z:F3})\nB: ({b.X:F3}, {b.Y:F3}, {b.Z:F3})";
                        if (HasPendingDraft && TryDrawing(draft, new Color(.95f,.48f,1f), out var preview))
                            drawings.Add(preview);
                    }
                    catch (Exception ex) { _points.Text = ex.Message; }
                }
            }
            if (!_show.ButtonPressed || drawings.Count == 0)
            {
                if (GodotObject.IsInstanceValid(_preview) && _scene.IsMarker(_preview)) _preview.Hide();
                return;
            }
            if (!GodotObject.IsInstanceValid(_preview) || !_scene.IsMarker(_preview))
            {
                _mesh = new ImmediateMesh();
                _material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    VertexColorUseAsAlbedo = true
                };
                _preview = new MeshInstance3D
                {
                    Name = "__GameSurfaceConnectionsPreview", Mesh = _mesh,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                if (!_scene.AddNodeToScene(_preview))
                { _preview.Free(); _preview = null; return; }
                // Visualization only: not selectable, not a saved scene node.
                _preview.Owner = null;
                _lastDrawing = Array.Empty<Drawing>();
            }
            _preview.Show();
            _material.NoDepthTest = _xray.ButtonPressed;
            if (drawings.SequenceEqual(_lastDrawing)) return;
            _mesh.ClearSurfaces();
            _mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, _material);
            foreach (var d in drawings) DrawConnection(d);
            _mesh.SurfaceEnd();
            _lastDrawing = drawings.ToArray();
        }

        private void Line(Vector3 a, Vector3 b, Color c)
        {
            _mesh.SurfaceSetColor(c);
            _mesh.SurfaceAddVertex(a);
            _mesh.SurfaceSetColor(c);
            _mesh.SurfaceAddVertex(b);
        }

        private void DrawConnection(Drawing d)
        {
            // Small visual offset prevents z-fighting. Export uses exact positions.
            Vector3 a = d.A + Vector3.Up*.03f, b = d.B + Vector3.Up*.03f;
            Vector3 ab = b-a;
            float length = ab.Length();
            float size = Mathf.Clamp(length*.075f, .15f, 2f);
            Line(a,b,d.Color);
            Cross(a,size,new Color(.2f,1f,.65f));
            Cross(b,size,new Color(1f,.4f,.35f));
            if (length < .001f) return; // Touching surfaces can have coincident anchors.
            Vector3 dir = ab / length;
            Arrow(a + ab*.68f, dir, Mathf.Min(size, length*.2f), d.Color);
            if (d.Bidirectional) Arrow(a + ab*.32f, -dir, Mathf.Min(size, length*.2f), d.Color);
        }

        private void Cross(Vector3 center, float size, Color color)
        {
            foreach (var axis in new[] { Vector3.Right, Vector3.Up, Vector3.Back })
                Line(center-axis*size, center+axis*size, color);
        }

        private void Arrow(Vector3 tip, Vector3 direction, float size, Color color)
        {
            Vector3 side = direction.Cross(Vector3.Up);
            if (side.LengthSquared() < .0001f) side = direction.Cross(Vector3.Right);
            side = side.Normalized()*size*.6f;
            var back = tip-direction*size;
            Line(tip,back+side,color);
            Line(tip,back-side,color);
        }

        private void ClearPreview()
        {
            if (Active && GodotObject.IsInstanceValid(_preview) && _scene.IsMarker(_preview))
                _scene.RemoveNodeFromScene(_preview);
            _preview = null;
            _mesh = null;
            _material = null;
            _lastDrawing = Array.Empty<Drawing>();
        }

        public override void _ExitTree() => ClearPreview();
    }
#endif
}
