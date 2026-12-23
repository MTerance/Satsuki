using Godot;
using Satsuki.Models;
using Satsuki.addons.decor_manager.Tools;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Satsuki.addons.decor_manager
{
#if TOOLS
    [Tool]
    public partial class GameSurfaceDesignerPanel : VBoxContainer
    {
        private readonly SceneManager _scene = SceneManager.Instance;
        private readonly Dictionary<string, Node3D> _markers = new();
        private GameSurfaceProfile _profile;
        private string _scenePath = "";
        private ItemList _list;
        private VBoxContainer _body, _details;
        private Label _status;
        private Button _add, _export;
        private CheckButton _show, _xray;
        private OptionButton _role, _nameMode;
        private TabContainer _tabs;
        private static readonly string[] Roles = { "Non jouable", "Cases uniquement", "Transit", "Jeu + deplacement" };
        private static readonly Color[] RoleColors = {
            new Color(.58f,.58f,.58f), new Color(1f,.68f,.18f),
            new Color(.25f,.53f,1f), new Color(.16f,.86f,.72f)
        };
        private LineEdit _name, _level;
        private SpinBox[] _numbers;
        private int _selected = -1;
        private bool _updating, _exporting;
        private EditorFileDialog _dialog;
        private AcceptDialog _message;
        private SurfaceConnectionDesignerPanel _connections;
        private double _validationElapsed;
        private bool Active => IsInsideTree() && !IsQueuedForDeletion() && _scene.IsWorkspaceActive();
        private GameSurfaceInfo Selected => _profile != null && _selected >= 0 && _selected < _profile.Surfaces.Count
            ? _profile.Surfaces[_selected] : null;
        public bool HasSurfaceProfile => _profile != null;
        public bool ExportInProgress => _exporting;

        public override void _Ready()
        {
            _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
            AddChild(_status);
            _tabs = new TabContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            AddChild(_tabs);
            _body = new VBoxContainer { Name = "Surfaces" };
            _tabs.AddChild(_body);
            _show = new CheckButton { Text = "Afficher les surfaces", ButtonPressed = true };
            _xray = new CheckButton { Text = "Surface en transparence", ButtonPressed = false };
            AddChild(_show);
            AddChild(_xray);
            MoveChild(_show,1);
            MoveChild(_xray,2);
            _show.Toggled += _ => RefreshVisuals();
            _xray.Toggled += _ => RefreshVisuals();
            _nameMode = new OptionButton { FitToLongestItem = false, ClipText = true };
            foreach (var mode in new[] { "Noms : tous", "Noms : selection", "Noms : aucun" }) _nameMode.AddItem(mode);
            _nameMode.Select(0);
            AddChild(_nameMode);
            MoveChild(_nameMode,3);
            _nameMode.ItemSelected += _ => RefreshVisuals();
            for (int role = 0; role < Roles.Length; role++)
            {
                var legend = new Label { Text = Roles[role], AutowrapMode = TextServer.AutowrapMode.WordSmart };
                legend.AddThemeColorOverride("font_color", RoleColors[role]);
                _body.AddChild(legend);
            }
            _list = new ItemList { CustomMinimumSize = new Vector2(0, 110) };
            _body.AddChild(_list);
            _list.ItemSelected += i => { Select((int)i); SelectGizmo(); };
            var toolbar = new VBoxContainer();
            _body.AddChild(toolbar);
            _add = AddButton(toolbar, "Ajouter", AddSurface);
            AddButton(toolbar, "Dupliquer", DuplicateSurface);
            AddButton(toolbar, "Supprimer", RemoveSurface);
            _details = new VBoxContainer();
            _body.AddChild(_details);
            _name = AddText("Nom", 100);
            _level = AddText("Etage / niveau", 40);
            AddLabel(_details, "Fonction");
            _role = new OptionButton { FitToLongestItem = false, ClipText = true };
            foreach (string role in Roles) _role.AddItem(role);
            _details.AddChild(_role);
            _role.ItemSelected += _ => UpdateFromFields();
            AddButton(_details, "Selectionner le gizmo 3D", SelectGizmo);
            var geometryToggle = new CheckButton { Text = "Position / dimensions", ButtonPressed = false };
            _details.AddChild(geometryToggle);
            var geometry = new VBoxContainer();
            _details.AddChild(geometry);
            geometry.Hide();
            geometryToggle.Toggled += visible => geometry.Visible = visible;
            _numbers = new SpinBox[8];
            string[] labels = { "Centre X", "Centre Y (hauteur)", "Centre Z", "Rotation X (deg)", "Rotation Y (deg)",
                "Rotation Z (deg)", "Largeur (U)", "Profondeur (V)" };
            for (int i=0; i<_numbers.Length; i++)
            {
                AddLabel(geometry, labels[i]);
                var n = new SpinBox
                {
                    MinValue = i < 3 ? -1_000_000 : (i < 6 ? -360 : .05),
                    MaxValue = i < 3 ? 1_000_000 : (i < 6 ? 360 : 10000),
                    Step = .001
                };
                geometry.AddChild(n);
                _numbers[i] = n;
                int index = i;
                n.ValueChanged += value => UpdateNumber(index, value);
            }
            AddLabel(geometry, "Utiliser le gizmo pour deplacer / tourner. Modifier les dimensions ici.");
            _connections = new SurfaceConnectionDesignerPanel { Name = "Liaisons" };
            _connections.Configure(() => Active && !_exporting, CaptureTransforms);
            _tabs.AddChild(_connections);
            _tabs.TabChanged += _ => _connections.CancelPicking();
            _export = AddButton(this, "Exporter ZIP F2.3", OpenExportDialog);
            RefreshList();
            SetProcess(true);
        }

        private static void AddLabel(Control parent, string text) => parent.AddChild(new Label
        { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart });

        private static Button AddButton(Control parent, string text, Action action)
        {
            var b = new Button { Text = text };
            b.Pressed += action;
            parent.AddChild(b);
            return b;
        }

        private LineEdit AddText(string label, int limit)
        {
            AddLabel(_details, label);
            var field = new LineEdit { MaxLength = limit };
            field.TextChanged += _ => UpdateFromFields();
            _details.AddChild(field);
            return field;
        }

        private static string StageUid(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            long uid = ResourceLoader.GetResourceUid(path);
            return uid < 0 ? "" : ResourceUid.IdToText(uid);
        }

        public bool CanChangeStage(string path, bool savedProfile)
        {
            if (_exporting) { ShowError("Attendre la fin de l'export."); return false; }
            if (path == _scenePath) return true;
            if (savedProfile || _profile != null)
            {
                ShowError("Creer un nouveau profil (New) ou charger un profil existant avant de changer de decor.");
                return false;
            }
            return true;
        }

        // Verify before replacing the current actual stage and markers.
        public static GameSurfaceProfile PrepareProfile(string path, string json) =>
            GameSurfaceGeometry.Read(json, StageUid(path));

        public void SetProfile(string path, GameSurfaceProfile profile)
        {
            if (!Active) return;
            foreach (var marker in _markers.Values)
                if (GodotObject.IsInstanceValid(marker)) _scene.RemoveNodeFromScene(marker);
            _markers.Clear();
            _scenePath = path ?? "";
            _profile = profile;
            _connections.BindProfile(profile);
            _selected = -1;
            if (_profile != null)
                foreach (var surface in _profile.Surfaces) CreateMarker(surface);
            RefreshList();
        }

        public void OnStageAssetChanged(string path)
        {
            if (path == _scenePath && !string.IsNullOrEmpty(path)) return;
            SetProfile(path, null);
        }

        private static Vector3 ToGodot(SurfaceVector p) => new((float)p.X,(float)p.Y,(float)p.Z);
        private static SurfaceVector FromGodot(Vector3 p) => new(p.X,p.Y,p.Z);
        private bool IsUsable(Node3D node) => GodotObject.IsInstanceValid(node) && _scene.IsMarker(node)
            && !node.IsQueuedForDeletion() && !node.TopLevel;
        private Node3D Marker(GameSurfaceInfo s) =>
            _markers.TryGetValue(s.Id, out var node) && IsUsable(node) ? node : null;

        private void CreateMarker(GameSurfaceInfo s)
        {
            if (!Active) return;
            var node = new Node3D { Name = "GameSurface_" + s.Id.Replace("-", "") };
            var mesh = new MeshInstance3D
            {
                Name = "Plane",
                Mesh = new QuadMesh { Size = new Vector2((float)s.Width, (float)s.Depth) },
                RotationDegrees = new Vector3(-90,0,0),
                // Offset only the preview mesh, never the exported coordinates.
                Position = new Vector3(0,.01f,0),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled
                }
            };
            node.AddChild(mesh);
            node.AddChild(new Label3D
            {
                Name = "SurfaceLabel", Position = new Vector3(0,.35f,0),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true,
                FontSize = 26, OutlineSize = 6, PixelSize = .005f
            });
            if (!_scene.AddNodeToScene(node))
            {
                node.Free();
                throw new InvalidOperationException("Impossible de creer le marqueur dans Decor Manager.");
            }
            _markers.Add(s.Id, node);
            ApplyTransform(s, node);
            RefreshVisuals();
        }

        private static void ApplyTransform(GameSurfaceInfo s, Node3D node)
        {
            node.Position = ToGodot(s.Center);
            node.RotationDegrees = ToGodot(s.RotationDegrees);
            node.Scale = Vector3.One;
            if (node.GetNodeOrNull<MeshInstance3D>("Plane")?.Mesh is QuadMesh quad)
                quad.Size = new Vector2((float)s.Width,(float)s.Depth);
        }

        private void AddSurface()
        {
            if (!Active || _exporting) return;
            string uid = StageUid(_scenePath);
            if (uid == "") { ShowError("Charger un decor sauvegarde avec UID."); return; }
            _profile ??= new GameSurfaceProfile { StageId = uid };
            if (_profile.Surfaces.Count >= GameSurfaceProfile.Limit) return;
            var s = new GameSurfaceInfo { Name = "Surface " + (_profile.Surfaces.Count+1) };
            if (Selected is GameSurfaceInfo selected)
                s.Center = selected.Center + new SurfaceVector(2,0,2);
            CreateMarker(s);
            _profile.Surfaces.Add(s);
            _selected = _profile.Surfaces.Count - 1;
            RefreshList();
            SelectGizmo();
        }

        private void DuplicateSurface()
        {
            if (!Active || _exporting || Selected is not GameSurfaceInfo old || _profile.Surfaces.Count >= GameSurfaceProfile.Limit) return;
            CaptureTransforms();
            var s = new GameSurfaceInfo
            {
                Name = old.Name.Length > 90 ? old.Name.Substring(0,90) + " (copie)" : old.Name + " (copie)",
                Level = old.Level, Center = old.Center + new SurfaceVector(2,0,2),
                RotationDegrees = old.RotationDegrees, Width = old.Width, Depth = old.Depth,
                PlacementAllowed = old.PlacementAllowed, TraversalAllowed = old.TraversalAllowed
            };
            CreateMarker(s);
            _profile.Surfaces.Add(s);
            _selected = _profile.Surfaces.Count - 1;
            RefreshList();
            SelectGizmo();
        }

        private void RemoveSurface()
        {
            if (!Active || _exporting || Selected is not GameSurfaceInfo s) return;
            if (_connections.HasPendingDraft)
            { ShowError("Appliquer ou annuler la connexion en cours avant de supprimer une surface."); return; }
            if (_connections.ReferencesSurface(s.Id))
            { ShowError("Cette surface est referencee par une connexion. Supprimer d'abord les connexions concernees."); return; }
            if (_markers.TryGetValue(s.Id, out var marker) && GodotObject.IsInstanceValid(marker))
            {
                // Refuse to delete a marker reparented outside our preview.
                if (!_scene.RemoveNodeFromScene(marker))
                { ShowError("Marqueur hors du contexte. Annuler le deplacement dans l'arbre puis reessayer."); return; }
            }
            _markers.Remove(s.Id);
            _profile.Surfaces.RemoveAt(_selected);
            _selected = Math.Min(_selected, _profile.Surfaces.Count - 1);
            RefreshList();
        }

        private void Select(int index)
        {
            if (!Active || _exporting) return;
            CaptureTransforms();
            _selected = index;
            FillFields();
            RefreshVisuals();
        }

        private void SelectGizmo()
        {
            if (!Active || Selected is not GameSurfaceInfo s || Marker(s) is not Node3D marker) return;
            var selection = EditorInterface.Singleton.GetSelection();
            selection.Clear();
            selection.AddNode(marker);
        }

        private void RefreshList()
        {
            _list.Clear();
            if (_profile != null)
                foreach (var s in _profile.Surfaces)
                {
                    _list.AddItem(s.Name + " [" + s.Level + "] - " + Roles[GameSurfaceGeometry.Function(s)]);
                    _list.SetItemCustomFgColor(_list.ItemCount-1,RoleColors[GameSurfaceGeometry.Function(s)]);
                }
            if (Selected != null) _list.Select(_selected);
            FillFields();
            RefreshVisuals();
            _connections.RefreshSurfaces(_profile);
        }

        private void FillFields()
        {
            _details.Visible = Selected != null;
            if (Selected is not GameSurfaceInfo s) return;
            _updating = true;
            try
            {
                _name.Text = s.Name;
                _level.Text = s.Level;
                FillNumbers(s);
                _role.Select(GameSurfaceGeometry.Function(s));
            }
            finally { _updating = false; }
        }

        private void FillNumbers(GameSurfaceInfo s)
        {
            double[] values = { s.Center.X,s.Center.Y,s.Center.Z,
                s.RotationDegrees.X,s.RotationDegrees.Y,s.RotationDegrees.Z,s.Width,s.Depth };
            for (int i=0; i<values.Length; i++) _numbers[i].SetValueNoSignal(values[i]);
        }

        private void UpdateFromFields()
        {
            if (_updating || !Active || _exporting || Selected is not GameSurfaceInfo s) return;
            s.Name = _name.Text;
            s.Level = _level.Text;
            int role = _role.Selected;
            if ((role & 2) == 0 && _connections.ReferencesSurface(s.Id))
            {
                _updating = true;
                try { _role.Select(GameSurfaceGeometry.Function(s)); }
                finally { _updating = false; }
                ShowError("Une surface connectee doit rester traversable.");
            }
            else
            {
                s.PlacementAllowed = (role & 1) != 0;
                s.TraversalAllowed = (role & 2) != 0;
            }
            _list.SetItemText(_selected, s.Name + " [" + s.Level + "] - " + Roles[GameSurfaceGeometry.Function(s)]);
            _list.SetItemCustomFgColor(_selected,RoleColors[GameSurfaceGeometry.Function(s)]);
            RefreshVisuals();
            _connections.RefreshSurfaces(_profile);
        }

        private void UpdateNumber(int index, double value)
        {
            if (_updating || !Active || _exporting || Selected is not GameSurfaceInfo s) return;
            switch (index)
            {
                case 0: s.Center = s.Center with { X = value }; break;
                case 1: s.Center = s.Center with { Y = value }; break;
                case 2: s.Center = s.Center with { Z = value }; break;
                case 3: s.RotationDegrees = s.RotationDegrees with { X = value }; break;
                case 4: s.RotationDegrees = s.RotationDegrees with { Y = value }; break;
                case 5: s.RotationDegrees = s.RotationDegrees with { Z = value }; break;
                case 6: s.Width = value; break;
                case 7: s.Depth = value; break;
            }
            if (Marker(s) is Node3D marker) ApplyTransform(s, marker);
        }

        private void RefreshVisuals()
        {
            if (!Active || _profile == null) return;
            foreach (var s in _profile.Surfaces)
                if (Marker(s) is Node3D marker)
                {
                    marker.Visible = _show.ButtonPressed;
                    int role = GameSurfaceGeometry.Function(s);
                    var color = RoleColors[role];
                    var label = marker.GetNodeOrNull<Label3D>("SurfaceLabel");
                    if (label != null)
                    {
                        label.Text = (s == Selected ? "> " : "") + s.Name + "\n" + Roles[role] + " | " + s.Level;
                        label.Modulate = color;
                        label.NoDepthTest = _xray.ButtonPressed;
                        label.Visible = _nameMode.Selected == 0 || (_nameMode.Selected == 1 && s == Selected);
                    }
                    var mesh = marker.GetNodeOrNull<MeshInstance3D>("Plane");
                    if (mesh?.MaterialOverride is StandardMaterial3D mat)
                    {
                        mat.AlbedoColor = new Color(color.R,color.G,color.B, s == Selected ? .65f : .34f);
                        mat.NoDepthTest = _xray.ButtonPressed;
                    }
                }
        }

        public bool AnchorPicking => Active && !_exporting && _connections.IsPicking;
        public void CancelAnchorPicking() => _connections?.CancelPicking();

        public void PickAnchor(Camera3D camera, Vector2 position)
        {
            if (!AnchorPicking || _profile == null) return;
            if (!_show.ButtonPressed) { _connections.PickMiss(); return; }
            CaptureTransforms();
            string locked = _connections.LockedSurfaceId;
            Vector3 origin = camera.ProjectRayOrigin(position);
            Vector3 direction = camera.ProjectRayNormal(position);
            double best = double.PositiveInfinity, bestU = 0, bestV = 0;
            GameSurfaceInfo hit = null;
            foreach (var s in _profile.Surfaces)
            {
                if (!s.TraversalAllowed || (!string.IsNullOrEmpty(locked) && s.Id != locked)) continue;
                var marker = Marker(s);
                if (marker == null || !marker.IsVisibleInTree()) continue;
                var inverse = marker.GlobalTransform.AffineInverse();
                if (GameSurfaceGeometry.TryIntersectRectangle(FromGodot(inverse*origin),
                    FromGodot(inverse.Basis*direction), s.Width,s.Depth, out double t, out double u, out double v)
                    && t < best)
                {
                    best = t; bestU = u; bestV = v; hit = s;
                }
            }
            if (hit != null) _connections.AcceptPickedAnchor(hit.Id,bestU,bestV);
            else _connections.PickMiss();
        }

        private void CaptureTransforms()
        {
            if (!Active || _profile == null || _exporting) return;
            bool selectedChanged = false;
            foreach (var s in _profile.Surfaces)
            {
                var marker = Marker(s);
                if (marker == null) continue;
                // Numeric width/depth is authoritative. Do not silently include editor scale.
                if (!marker.Scale.IsEqualApprox(Vector3.One)) marker.Scale = Vector3.One;
                if (!marker.Position.IsEqualApprox(ToGodot(s.Center)))
                { s.Center = FromGodot(marker.Position); selectedChanged |= s == Selected; }
                var euler = marker.RotationDegrees;
                // Compare bases, not equivalent Euler representations near +/-180 degrees.
                if (!marker.Basis.IsEqualApprox(Basis.FromEuler(ToGodot(s.RotationDegrees) * (Mathf.Pi/180f))))
                { s.RotationDegrees = FromGodot(euler); selectedChanged |= s == Selected; }
            }
            if (selectedChanged && Selected != null)
                FillNumbers(Selected);
        }

        public string Snapshot(string expectedScenePath = null)
        {
            if (!Active || _exporting) throw new InvalidOperationException("Le contexte de dessin est indisponible.");
            if (expectedScenePath != null && expectedScenePath != _scenePath)
                throw new InvalidOperationException("Le decor charge ne correspond pas au contexte de surfaces.");
            if (_connections.HasPendingDraft)
                throw new InvalidOperationException("Appliquer ou annuler la connexion en cours avant Save / Export.");
            CaptureTransforms();
            if (_profile != null)
                foreach (var s in _profile.Surfaces)
                    if (Marker(s) == null)
                        throw new InvalidOperationException($"Marqueur manquant ou deplace : {s.Name}. Annuler la modification externe ou recharger.");
            return GameSurfaceGeometry.Write(_profile, StageUid(_scenePath));
        }

        public override void _Process(double delta)
        {
            if (!Active) return;
            _add.Disabled = _exporting || string.IsNullOrEmpty(_scenePath) || (_profile?.Surfaces.Count ?? 0) >= GameSurfaceProfile.Limit;
            _export.Disabled = _exporting || GodotObject.IsInstanceValid(_dialog) || (_profile?.Surfaces.Count ?? 0) == 0;
            if (_exporting) return;
            if (!_tabs.Visible) _tabs.Show();
            CaptureTransforms();
            if (!_connections.IsPicking && _tabs.CurrentTab == 0)
            {
                var nodes = EditorInterface.Singleton.GetSelection().GetSelectedNodes();
                if (nodes.Count == 1 && _profile != null)
                {
                    int i = _profile.Surfaces.FindIndex(s => Marker(s) == nodes[0]);
                    if (i >= 0 && i != _selected)
                    {
                        _list.Select(i);
                        Select(i);
                    }
                }
            }
            if (_details.Visible != (Selected != null)) FillFields();
            // Limit whole-graph validation in the editor; actual snapshots always validate synchronously.
            _validationElapsed += delta;
            if (_validationElapsed < .2) return;
            _validationElapsed = 0;
            // The profile is authoritative; selection/preview edits do not create or delete game records.
            try
            {
                if (_profile != null)
                {
                    GameSurfaceGeometry.Validate(_profile, StageUid(_scenePath));
                    if (_profile.Surfaces.Any(s => Marker(s) == null))
                        throw new InvalidOperationException("Un marqueur est manquant ou a ete deplace hors du contexte.");
                }
                _status.Text = _profile == null ? "Charger un decor puis ajouter des surfaces."
                    : $"{_profile.Surfaces.Count} surface(s), {_profile.Connections.Count} connexion(s) - geometrie valide (sans test de collision).";
            }
            catch (Exception ex) { _status.Text = ex.Message; }
        }

        private void OpenExportDialog()
        {
            if (!Active || _exporting || GodotObject.IsInstanceValid(_dialog)) return;
            try { Snapshot(); }
            catch (Exception ex) { ShowError(ex.Message); return; }
            var dialog = _dialog = new EditorFileDialog
            {
                Title = "Dossier de destination - surfaces F2",
                Access = EditorFileDialog.AccessEnum.Filesystem,
                FileMode = EditorFileDialog.FileModeEnum.OpenDir
            };
            dialog.DirSelected += folder =>
            {
                if (_dialog != dialog) return;
                _dialog = null;
                dialog.QueueFree();
                Export(folder);
            };
            dialog.Canceled += CancelPendingDialogs;
            AddChild(dialog);
            dialog.PopupCentered(new Vector2I(800,600));
        }

        public void CancelPendingDialogs()
        {
            CancelAnchorPicking();
            if (GodotObject.IsInstanceValid(_dialog))
            {
                var dialog = _dialog;
                _dialog = null;
                dialog.Hide();
                dialog.QueueFree();
            }
            if (GodotObject.IsInstanceValid(_message))
            {
                var message = _message;
                _message = null;
                message.Hide();
                message.QueueFree();
            }
        }

        private async void Export(string destination)
        {
            try
            {
                string json = Snapshot();
                string path = _scenePath;
                _exporting = true;
                _tabs.Hide();
                string result = await GameSurfaceExporter.ExportAsync(this, path, destination, json);
                GD.Print($"SSS Game Surfaces export: {result}");
                if (GodotObject.IsInstanceValid(this) && Active) ShowMessage("Export F2 termine", result);
            }
            catch (Exception ex)
            {
                GD.PushError($"Game Surfaces : {ex.Message}");
                if (GodotObject.IsInstanceValid(this) && Active) ShowMessage("Export impossible", ex.Message);
            }
            finally
            {
                _exporting = false;
                if (GodotObject.IsInstanceValid(this) && Active) { _tabs.Show(); RefreshList(); }
            }
        }

        public void ShowError(string message)
        {
            GD.PushWarning("Game Surfaces: " + message);
            if (Active) ShowMessage("Surfaces de jeu", message);
        }

        private void ShowMessage(string title, string message)
        {
            if (GodotObject.IsInstanceValid(_message)) _message.QueueFree();
            var popup = _message = new AcceptDialog { Title = title, DialogText = message };
            void Close()
            {
                if (_message == popup) _message = null;
                popup.QueueFree();
            }
            popup.Confirmed += Close;
            popup.Canceled += Close;
            AddChild(popup);
            popup.PopupCentered();
        }
    }
#endif
}
