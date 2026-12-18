using Godot;
using Satsuki.Models;
using Satsuki.addons.decor_manager;
using System;


#if TOOLS
[Tool]

public partial class GameMenuContainer : VBoxContainer
{

	CameraPlacementTemplate _cameraPlacementPanel;
	PlayerZonePlacementContainer _playerZonePlacementContainer;

	public override void _Ready()
	{
		_cameraPlacementPanel = FindChild("CameraPlacementContainer", true, false) as CameraPlacementTemplate;
		if (_cameraPlacementPanel == null)
			GD.PrintErr("CameraPlacementContainer node not found.");
		_cameraPlacementPanel?.Init("GameMainScene");
		_playerZonePlacementContainer = FindChild("PlayerZonePlacementContainer", true, false) as PlayerZonePlacementContainer;
		if (_playerZonePlacementContainer == null)
			GD.PrintErr("PlayerZonePlacementContainer node not found.");
	}

	public void SetStageInfo(StageInfo stageInfo)
	{
		if (!SceneManager.Instance.IsWorkspaceActive() || stageInfo == null) return;
		_cameraPlacementPanel?.Load(stageInfo.CameraPlacement ?? new CameraPlacement());
		_playerZonePlacementContainer?.Load(stageInfo.PositionZonePlayer, stageInfo.RotationZonePlayer, stageInfo.SizeZonePlayer);
	}

	public StageInfo GetStageInfo()
	{
		CameraPlacement camera = null;
		_cameraPlacementPanel.GetCameraPlacementInfo(out camera);

		var stageInfo = new StageInfo()
		{
			CameraPlacement = camera,
			PositionMainCamera = camera.Position,
			PositionZonePlayer = _playerZonePlacementContainer.GetPlayerZonePosition(),
			RotationZonePlayer = _playerZonePlacementContainer.GetPlayerZoneRotation(),
			SizeZonePlayer = _playerZonePlacementContainer.GetPlayerZoneSize(),
			PositionTargetMainCamera = _playerZonePlacementContainer.GetPlayerZonePosition()
		};
		return stageInfo;
	}
}
#endif
