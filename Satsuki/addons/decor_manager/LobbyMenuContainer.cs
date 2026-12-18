using Godot;
using Satsuki.addons.decor_manager;
using Satsuki.Models;
using System.Collections.Generic;
using System.Linq;

#if TOOLS
[Tool]
public partial class LobbyMenuContainer : VBoxContainer
{
    private readonly List<SpawnPointData> _spawnPoints = new();
    private readonly Dictionary<SpawnPointData, Control> _spawnPointToUIControl = new();
    private readonly Dictionary<Node3D, SpawnPointData> _nodeToSpawnPoint = new();
    private CameraPlacementTemplate _cameraPlacementPanel;
    private Button _addSpawnPointButton;
    private SceneManager Manager => SceneManager.Instance;

    [Signal]
    public delegate void SpawnPointCreatedEventHandler(Node3D node);

    public override void _Ready()
    {
        _addSpawnPointButton = FindChild("AddPlayerSpawnButton", true, false) as Button;
        if (_addSpawnPointButton != null)
            _addSpawnPointButton.Pressed += OnSpawnPointButtonPressed;
        _cameraPlacementPanel = FindChild("CameraPlacementContainer", true, false) as CameraPlacementTemplate;
        _cameraPlacementPanel?.Init("lobby");
    }

    public override void _Process(double delta) => SyncSelectedMarkers();

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_addSpawnPointButton))
            _addSpawnPointButton.Pressed -= OnSpawnPointButtonPressed;
    }

    public LobbyInfo GetLobbyInfo()
    {
        SyncSelectedMarkers();
        var points = new Godot.Collections.Array<SpawnPointData>();
        foreach (var spawn in _spawnPoints) points.Add(spawn);
        CameraPlacement camera = new CameraPlacement();
        _cameraPlacementPanel?.GetCameraPlacementInfo(out camera);
        return new LobbyInfo { SpawnPoints = points, CameraPlacement = camera };
    }

    public void LoadLobbyInfo(LobbyInfo lobbyInfo)
    {
        if (!Manager.IsWorkspaceActive()) return;
        ClearSpawnPoints();
        if (lobbyInfo?.SpawnPoints != null)
            foreach (var spawnPoint in lobbyInfo.SpawnPoints) LoadSpawnPoint(spawnPoint);
        var camera = lobbyInfo?.CameraPlacement ?? new CameraPlacement();
        if (string.IsNullOrWhiteSpace(camera.TypeTemplateCamera)) camera.TypeTemplateCamera = "Lobby";
        _cameraPlacementPanel?.Load(camera);
    }

    public void SetLobbyInfo(LobbyInfo lobbyInfo) => LoadLobbyInfo(lobbyInfo);

    public void ClearSpawnPoints()
    {
        if (!Manager.IsWorkspaceActive()) return;
        // Snapshot: deletion modifies both dictionaries.
        foreach (var pair in _nodeToSpawnPoint.ToArray()) ClearSpawn(pair);
    }

    private void ClearSpawn(KeyValuePair<Node3D, SpawnPointData> pair)
    {
        if (!Manager.IsWorkspaceActive()) return;
        if (Manager.IsMarker(pair.Key) && !Manager.RemoveNodeFromScene(pair.Key)) return;
        _nodeToSpawnPoint.Remove(pair.Key);
        _spawnPoints.Remove(pair.Value);
        if (_spawnPointToUIControl.Remove(pair.Value, out var control) && GodotObject.IsInstanceValid(control))
        {
            control.Hide();
            control.QueueFree();
        }
    }

    private void OnSpawnPointDeleted(string name)
    {
        if (!Manager.IsWorkspaceActive()) return;
        foreach (var pair in _nodeToSpawnPoint.ToArray())
            if (Manager.IsMarker(pair.Key) && pair.Key.Name.ToString() == name)
            {
                ClearSpawn(pair);
                break;
            }
    }

    private void LoadSpawnPoint(SpawnPointData spawnPoint)
    {
        if (!Manager.IsWorkspaceActive() || spawnPoint == null) return;
        var packed = GD.Load<PackedScene>("res://addons/decor_manager/Scenes/player_spawn_container.tscn");
        var container = FindChild("PlayersSpawnsContainer", true, false) as VBoxContainer;
        if (packed == null || container == null) return;
        var control = packed.Instantiate<PlayerSpawnTemplate>();
        var node = new Node3D
        {
            Name = $"gizmo_inter_SpawnPoint_{spawnPoint.Index}",
            Position = spawnPoint.Position,
            RotationDegrees = spawnPoint.Rotation
        };
        node.AddChild(new Label3D
        {
            Name = "MarkerLabel",
            Position = new Vector3(0, 1.5f, 0),
            FontSize = 24,
            NoDepthTest = true
        });
        node.AddChild(new Sprite3D
        {
            Name = $"SpawnPoint_{spawnPoint.Index}",
            Texture = GD.Load<Texture2D>("res://addons/decor_manager/Icons/blue-user.png"),
            Scale = new Vector3(0.5f, 0.5f, 0.5f),
            RotationDegrees = new Vector3(90, 90, 90)
        });
        if (!Manager.AddNodeToScene(node))
        {
            node.Free();
            control.Free();
            return;
        }
        // Register only after the actual parent was validated.
        _spawnPoints.Add(spawnPoint);
        _nodeToSpawnPoint[node] = spawnPoint;
        _spawnPointToUIControl[spawnPoint] = control;
        control.InitPlayerSpawnTemplate(spawnPoint);
        control.OnSpawnPointTypeChanged += OnSpawnPointTypeChanged;
        control.onSpawnPointPositionChanged += OnSpawnPointPositionChanged;
        control.OnDeleteSpawnPoint += OnSpawnPointDeleted;
        control.SetSpawnPointNode(node);
        container.AddChild(control);
        UpdateLabel(node, spawnPoint);
        node.UpdateGizmos();
        EmitSignal(SignalName.SpawnPointCreated, node);
    }

    private void OnSpawnPointButtonPressed()
    {
        if (!Manager.IsWorkspaceActive()) return;
        LoadSpawnPoint(new SpawnPointData(Satsuki.addons.decor_manager.Tools.Tool.GenerateStageId(),
            Vector3.Zero, Vector3.Zero, SpawnPointType.Standard_Idle));
    }

    public List<SpawnPointData> GetSpawnsPoints() => _spawnPoints;

    private void OnSpawnPointPositionChanged(string name, Vector3 position, Vector3 rotation)
    {
        SyncSelectedMarkers();
    }

    private static void UpdateLabel(Node3D node, SpawnPointData spawn)
    {
        var label = node.GetNodeOrNull<Label3D>("MarkerLabel");
        if (label != null)
            label.Text = $"SpawnPoint_{spawn.Index}\nPos: {node.Position}\nRot: {node.RotationDegrees}\n Type: {spawn.Type}";
    }

    private void SyncSelectedMarkers()
    {
        if (!Manager.IsWorkspaceActive()) return;
        foreach (var pair in _nodeToSpawnPoint.ToArray())
        {
            var node = pair.Key;
            var spawn = pair.Value;
            if (!Manager.IsMarker(node)) { ClearSpawn(pair); continue; }
            if (node.Position != spawn.Position || node.RotationDegrees != spawn.Rotation)
            {
                spawn.Position = node.Position;
                spawn.Rotation = node.RotationDegrees;
                UpdateLabel(node, spawn);
            }
        }
    }

    private void OnSpawnPointTypeChanged(int id, int type)
    {
        if (!Manager.IsWorkspaceActive()) return;
        foreach (var pair in _nodeToSpawnPoint)
            if (pair.Value.Index == id && Manager.IsMarker(pair.Key))
            {
                pair.Value.Type = (SpawnPointType)type;
                UpdateLabel(pair.Key, pair.Value);
                break;
            }
    }
}
#endif
