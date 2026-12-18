using Godot;
using Satsuki.addons.decor_manager;
using Satsuki.addons.decor_manager.Models;
using System;

#if TOOLS
[Tool]
public partial class PlayerZonePlacementContainer : PanelContainer
{
    private PlayerZone _playerZone;
    private Vector3dTextBox _positionZonePlayerTextBox;
    private Vector3dTextBox _rotationZonePlayerTextBox;
    private LineEdit _zonePlayerSize;
    private bool _syncing;
    private Vector3 _lastPosition, _lastRotation;
    private SceneManager Manager => SceneManager.Instance;
    private bool CanEdit() => Manager.IsWorkspaceActive() && Manager.IsMarker(_playerZone);

    public override void _Ready()
    {
        _positionZonePlayerTextBox = FindChild("PositionZoneBox", true, false) as Vector3dTextBox;
        _rotationZonePlayerTextBox = FindChild("RotationZoneBox", true, false) as Vector3dTextBox;
        _zonePlayerSize = FindChild("SizeZonePlayer", true, false) as LineEdit;
        _positionZonePlayerTextBox?.Setup("Position\n Zone Player", Vector3.Zero);
        _rotationZonePlayerTextBox?.Setup("Rotation\n Zone Player", Vector3.Zero);
        if (_positionZonePlayerTextBox != null) _positionZonePlayerTextBox.ValueChanged += OnPositionChanged;
        if (_rotationZonePlayerTextBox != null) _rotationZonePlayerTextBox.ValueChanged += OnRotationChanged;
        if (_zonePlayerSize != null) _zonePlayerSize.TextChanged += OnSizeChanged;
        InitializePlayerZone(Vector3.Zero, Vector3.Zero, 50f);
    }

    public void InitializePlayerZone(Vector3 center, Vector3 rotation, float size)
    {
        if (!Manager.IsWorkspaceActive()) return;
        if (!CanEdit())
        {
            var zone = new PlayerZone { Name = "PlayerZone" };
            zone.SetupPlayerZone(center, size);
            if (!Manager.AddNodeToScene(zone)) { zone.Free(); return; }
            _playerZone = zone;
        }
        _playerZone.Position = center;
        _playerZone.RotationDegrees = rotation;
        _playerZone.SetZoneSize(size);
        UpdateLineEditsFromPlayerZone(true);
    }

    public void Load(Vector3 position, Vector3 rotation, float size) =>
        InitializePlayerZone(position, rotation, size);

    public override void _Process(double delta) => UpdateLineEditsFromPlayerZone(false);

    private void OnPositionChanged(object sender, EventArgs e)
    {
        if (_syncing || !CanEdit()) return;
        try { _playerZone.Position = _positionZonePlayerTextBox.GetValue(); }
        catch (FormatException) { }
    }

    private void OnRotationChanged(object sender, EventArgs e)
    {
        if (_syncing || !CanEdit()) return;
        try { _playerZone.RotationDegrees = _rotationZonePlayerTextBox.GetValue(); }
        catch (FormatException) { }
    }

    private void OnSizeChanged(string text)
    {
        if (_syncing || !CanEdit()) return;
        if (float.TryParse(text, out float size) && float.IsFinite(size) && size > 0)
            _playerZone.SetZoneSize(size);
    }

    private void UpdateLineEditsFromPlayerZone(bool force)
    {
        if (!CanEdit()) return;
        _syncing = true;
        try
        {
            if (force || _lastPosition != _playerZone.Position)
                _positionZonePlayerTextBox?.SetValue(_playerZone.Position);
            if (force || _lastRotation != _playerZone.RotationDegrees)
                _rotationZonePlayerTextBox?.SetValue(_playerZone.RotationDegrees);
            if (force && _zonePlayerSize != null)
                _zonePlayerSize.Text = _playerZone.GetZoneSize().ToString("F2");
            _lastPosition = _playerZone.Position;
            _lastRotation = _playerZone.RotationDegrees;
        }
        finally { _syncing = false; }
    }

    public Vector3 GetPlayerZonePosition() => CanEdit() ? _playerZone.Position : Vector3.Zero;
    public Vector3 GetPlayerZoneRotation() => CanEdit() ? _playerZone.RotationDegrees : Vector3.Zero;
    public float GetPlayerZoneSize() => CanEdit() ? _playerZone.GetZoneSize() : 50f;

    public override void _ExitTree()
    {
        if (_positionZonePlayerTextBox != null) _positionZonePlayerTextBox.ValueChanged -= OnPositionChanged;
        if (_rotationZonePlayerTextBox != null) _rotationZonePlayerTextBox.ValueChanged -= OnRotationChanged;
        if (_zonePlayerSize != null) _zonePlayerSize.TextChanged -= OnSizeChanged;
    }
}
#endif
