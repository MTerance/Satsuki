using Godot;
using Satsuki.addons.decor_manager;
using Satsuki.addons.decor_manager.Tools;
using Satsuki.Models;
using System;

#if TOOLS
[Tool]
public partial class CameraPlacementTemplate : PanelContainer
{
    private string _idTemplateCamera;
    private string _typeTemplateCamera = "default";
    private Vector3dTextBox _positionCameraTextBox;
    private Vector3dTextBox _rotationCameraTextBox;
    private Vector3dTextBox _targetCameraTextBox;
    private Node3D _nodeCamera;
    private Node3D _nodeTargetCamera;
    private bool _initialized;
    private bool _syncing;
    private Vector3 _lastPosition, _lastRotation, _lastTarget;
    private SceneManager Manager => SceneManager.Instance;
    private bool CanEdit(Node3D node) => Manager.IsWorkspaceActive() && Manager.IsMarker(node);

    public override void _Ready()
    {
        _positionCameraTextBox = FindChild("PositionBox", true, false) as Vector3dTextBox;
        _rotationCameraTextBox = FindChild("RotationBox", true, false) as Vector3dTextBox;
        _targetCameraTextBox = FindChild("TargetBox", true, false) as Vector3dTextBox;
        _positionCameraTextBox?.Setup("Position Camera", Vector3.Zero);
        _rotationCameraTextBox?.Setup("Rotation Camera", Vector3.Zero);
        _targetCameraTextBox?.Setup("Target Camera", Vector3.Zero);
    }

    public void Init(string typeTemplateCamera)
    {
        if (!Manager.IsWorkspaceActive() || _initialized) return;
        _initialized = true;
        _typeTemplateCamera = typeTemplateCamera;
        _idTemplateCamera = Satsuki.addons.decor_manager.Tools.Tool.GenerateStageId().ToString();
        if (_positionCameraTextBox != null) _positionCameraTextBox.ValueChanged += OnVector3TextBoxUpdated;
        if (_rotationCameraTextBox != null) _rotationCameraTextBox.ValueChanged += OnVector3TextBoxUpdated;
        if (_targetCameraTextBox != null) _targetCameraTextBox.ValueChanged += OnVector3TextBoxUpdated;
        EnsureMarkers();
        SyncMarkers(true);
    }

    private void EnsureMarkers()
    {
        if (!Manager.IsWorkspaceActive()) return;
        if (!CanEdit(_nodeCamera))
            _nodeCamera = CreateMarker(false);
        if (!CanEdit(_nodeTargetCamera))
            _nodeTargetCamera = CreateMarker(true);
    }

    private Node3D CreateMarker(bool target)
    {
        var prefix = target ? "CameraTarget" : "Camera";
        var node = new Node3D { Name = $"{prefix}_{_typeTemplateCamera}_{_idTemplateCamera}" };
        if (target) node.RotationDegrees = new Vector3(-90, 0, 90);
        node.AddChild(NodeBuilder.CreateSprite(
            target ? "res://addons/decor_manager/Icons/blue-target.png" : "res://addons/decor_manager/Icons/blue-camera-video.png",
            $"{prefix}Sprite", new Vector3(0.5f, 0.5f, 0.5f)));
        node.AddChild(NodeBuilder.CreateLabel(
            $"{prefix} {_idTemplateCamera}", "MarkerLabel",
            new Vector3(0, 0.75f, 0), new Vector3(-90, 0, 0), 24, true));
        if (Manager.AddNodeToScene(node)) return node;
        node.Free();
        return null;
    }

    public override void _Process(double delta) => SyncMarkers(false);

    private void SyncMarkers(bool force)
    {
        if (!Manager.IsWorkspaceActive()) return;
        _syncing = true;
        try
        {
            if (CanEdit(_nodeCamera))
            {
                if (force || _lastPosition != _nodeCamera.Position)
                    _positionCameraTextBox?.SetValue(_nodeCamera.Position);
                if (force || _lastRotation != _nodeCamera.RotationDegrees)
                    _rotationCameraTextBox?.SetValue(_nodeCamera.RotationDegrees);
                _lastPosition = _nodeCamera.Position;
                _lastRotation = _nodeCamera.RotationDegrees;
            }
            if (CanEdit(_nodeTargetCamera))
            {
                if (force || _lastTarget != _nodeTargetCamera.Position)
                    _targetCameraTextBox?.SetValue(_nodeTargetCamera.Position);
                _lastTarget = _nodeTargetCamera.Position;
            }
        }
        finally { _syncing = false; }
    }

    public void UpdateCameraPlacementInfo(CameraPlacement camera)
    {
        if (camera == null || !Manager.IsWorkspaceActive()) return;
        GetPositionAndRotation(out camera.Position, out camera.Rotation);
        GetPositionTarget(out camera.Target);
    }

    public void GetCameraPlacementInfo(out CameraPlacement camera)
    {
        camera = new CameraPlacement
        {
            TypeTemplateCamera = _typeTemplateCamera,
            Index = int.TryParse(_idTemplateCamera, out int index) ? index : 0
        };
        UpdateCameraPlacementInfo(camera);
    }

    public void GetPositionAndRotation(out Vector3 position, out Vector3 rotation)
    {
        position = CanEdit(_nodeCamera) ? _nodeCamera.Position : Vector3.Zero;
        rotation = CanEdit(_nodeCamera) ? _nodeCamera.RotationDegrees : Vector3.Zero;
    }

    public void GetPositionTarget(out Vector3 positionTarget)
    {
        positionTarget = CanEdit(_nodeTargetCamera) ? _nodeTargetCamera.Position : Vector3.Zero;
    }

    public void Load(CameraPlacement camera)
    {
        if (!Manager.IsWorkspaceActive() || camera == null) return;
        _idTemplateCamera = (camera.Index == 0 ? Satsuki.addons.decor_manager.Tools.Tool.GenerateStageId() : camera.Index).ToString();
        if (!string.IsNullOrWhiteSpace(camera.TypeTemplateCamera))
            _typeTemplateCamera = camera.TypeTemplateCamera;
        EnsureMarkers();
        if (CanEdit(_nodeCamera))
        {
            _nodeCamera.Position = camera.Position;
            _nodeCamera.RotationDegrees = camera.Rotation;
            RenameMarker(_nodeCamera, "Camera");
        }
        if (CanEdit(_nodeTargetCamera))
        {
            _nodeTargetCamera.Position = camera.Target;
            RenameMarker(_nodeTargetCamera, "CameraTarget");
        }
        SyncMarkers(true);
    }

    private void RenameMarker(Node3D node, string prefix)
    {
        node.Name = $"{prefix}_{_typeTemplateCamera}_{_idTemplateCamera}";
        var label = node.GetNodeOrNull<Label3D>("MarkerLabel");
        if (label != null) label.Text = $"{prefix} {_idTemplateCamera}";
    }

    private void OnVector3TextBoxUpdated(object sender, EventArgs e)
    {
        if (_syncing || !Manager.IsWorkspaceActive()) return;
        try
        {
            if (CanEdit(_nodeCamera))
            {
                if (_positionCameraTextBox != null) _nodeCamera.Position = _positionCameraTextBox.GetValue();
                if (_rotationCameraTextBox != null) _nodeCamera.RotationDegrees = _rotationCameraTextBox.GetValue();
            }
            if (CanEdit(_nodeTargetCamera) && _targetCameraTextBox != null)
                _nodeTargetCamera.Position = _targetCameraTextBox.GetValue();
        }
        catch (FormatException) { /* Incomplete input: wait for a valid value. */ }
    }

    public override void _ExitTree()
    {
        if (_positionCameraTextBox != null) _positionCameraTextBox.ValueChanged -= OnVector3TextBoxUpdated;
        if (_rotationCameraTextBox != null) _rotationCameraTextBox.ValueChanged -= OnVector3TextBoxUpdated;
        if (_targetCameraTextBox != null) _targetCameraTextBox.ValueChanged -= OnVector3TextBoxUpdated;
        // The SceneManager owns markers; exiting the dock must not delete scene nodes.
    }
}
#endif
