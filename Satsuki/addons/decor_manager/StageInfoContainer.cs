using Godot;
using Satsuki.addons.decor_manager;
using Satsuki.Models;
using Satsuki.addons.decor_manager.Tools;
using System;

#if TOOLS
[Tool]

public partial class StageInfoContainer : Control
{
	private Button _loadStageAssetButton;
	private Button _exportStageMapButton;
	private Button _mapSettingsButton;
	private StageMapSettingsDialog _mapSettingsDialog;
	private bool _mapExportPending;
	private EditorFileDialog _stageDialog;
	private EditorFileDialog _exportDialog;
	private LineEdit _stageNameLineEdit;
	private LineEdit _pathStageAssetLineEdit;

	public Func<string, bool> CanChangeStageAsset { get; set; }
	public event Action<string> StageAssetChanged;

	private string _stageAssetPath;
	private string _stageName;

	// Called when the node enters the scene tree for the first time.
	public override void _Ready()
	{
		GD.Print("Test ready Stageinfo container");
		_loadStageAssetButton = FindChild("LoadStageAssetButton") as Button;
		_stageNameLineEdit = FindChild("StageNameLineEdit") as LineEdit;
		_pathStageAssetLineEdit = FindChild("PathStageAssetLineEdit") as LineEdit;
		if (_pathStageAssetLineEdit != null) _pathStageAssetLineEdit.Editable = false;
		if (_loadStageAssetButton != null)
		{
			_loadStageAssetButton.Pressed += OnLoadStageAssetButtonPressed;
		}
		else
			GD.PrintErr("LoadStageAssetButton not found in StageInfoContainer");

		_exportStageMapButton = new Button
		{
			Name = "ExportStageMapButton",
			Text = "Export Stage (JSON + PNG)",
			TooltipText = "Export the saved stage as an orthographic map for AQW."
		};
		_exportStageMapButton.Pressed += OpenStageMapExportDialog;
		AddChild(_exportStageMapButton);
		_exportStageMapButton.Disabled = !CanExportStageMap();
		_mapSettingsButton = new Button
		{
			Name = "StageMapSettingsButton",
			Text = "Stage Map Generator (floor / roof)",
			TooltipText = "Configure reference Y, exclude roof meshes, preview and export a draft v2 map. Legacy export remains available."
		};
		_mapSettingsButton.Pressed += OpenMapSettings;
		AddChild(_mapSettingsButton);
		_mapSettingsButton.Disabled = !CanExportStageMap();
	}

	// Called every frame. 'delta' is the elapsed time since the previous frame.
	public override void _Process(double delta)
	{
		bool advancedOpen = GodotObject.IsInstanceValid(_mapSettingsDialog);
		if (GodotObject.IsInstanceValid(_exportStageMapButton))
			_exportStageMapButton.Disabled = _mapExportPending || advancedOpen || !CanExportStageMap();
		if (GodotObject.IsInstanceValid(_mapSettingsButton))
			_mapSettingsButton.Disabled = _mapExportPending || advancedOpen || !CanExportStageMap();
		if (advancedOpen && !CanExportStageMap()) _mapSettingsDialog.RequestClose();
	}

	private bool CanExportStageMap()
	{
		return SceneManager.Instance.IsWorkspaceActive()
			&& GodotObject.IsInstanceValid(_pathStageAssetLineEdit)
			&& !string.IsNullOrWhiteSpace(_pathStageAssetLineEdit.Text);
	}

	private void OpenMapSettings()
	{
		if (_mapExportPending || !CanExportStageMap() || GodotObject.IsInstanceValid(_mapSettingsDialog)
			|| GodotObject.IsInstanceValid(_stageDialog)) return;
		string path = _pathStageAssetLineEdit.Text;
		StageMapSettingsDialog dialog = null;
		try
		{
			dialog = new StageMapSettingsDialog();
			dialog.Initialize(path, () => CanExportStageMap() && _pathStageAssetLineEdit.Text == path);
			_mapSettingsDialog = dialog;
			AddChild(dialog);
			dialog.PopupCentered(new Vector2I(1040, 680));
		}
		catch (Exception ex)
		{
			if (GodotObject.IsInstanceValid(dialog))
			{
				if (dialog.IsInsideTree()) dialog.QueueFree(); else dialog.Free();
			}
			_mapSettingsDialog = null;
			GD.PushError($"Stage Map Generator: {ex.Message}");
			var error = new AcceptDialog { Title = "Stage Map Generator", DialogText = ex.Message };
			error.Confirmed += () => error.QueueFree();
			error.Canceled += () => error.QueueFree();
			AddChild(error);
			error.PopupCentered();
		}
	}

	private void OpenStageMapExportDialog()
	{
		if (_mapExportPending || GodotObject.IsInstanceValid(_mapSettingsDialog) || !CanExportStageMap())
			return;

		string scenePath = _pathStageAssetLineEdit.Text;
		_mapExportPending = true;
		var dialog = _exportDialog = new EditorFileDialog
		{
			Title = "Choose export folder (stage.json + stage.png)",
			Access = EditorFileDialog.AccessEnum.Filesystem,
			FileMode = EditorFileDialog.FileModeEnum.OpenDir
		};
		dialog.DirSelected += folder =>
		{
			if (_exportDialog != dialog) return;
			_exportDialog = null;
			dialog.QueueFree();
			ExportStageMap(scenePath, folder);
		};
		dialog.Canceled += () =>
		{
			if (_exportDialog != dialog) return;
			_mapExportPending = false;
			_exportDialog = null;
			dialog.QueueFree();
		};
		AddChild(dialog);
		dialog.PopupCentered(new Vector2I(800, 600));
	}

	private async void ExportStageMap(string scenePath, string destination)
	{
		try
		{
			if (!CanExportStageMap() || _pathStageAssetLineEdit.Text != scenePath)
				throw new InvalidOperationException("Return to the Decor Manager and select the stage again.");

			var folder = await StageMapExporter.ExportAsync(this, scenePath, destination);
			GD.Print($"AQW stage export: {folder}/stage.json + stage.png");
			if (GodotObject.IsInstanceValid(this) && IsInsideTree() && SceneManager.Instance.IsWorkspaceActive())
			{
				var confirmation = new AcceptDialog
				{
					Title = "AQW stage export complete",
					DialogText = $"stage.json and stage.png saved in:\n{folder}"
				};
				confirmation.Confirmed += () => confirmation.QueueFree();
				confirmation.Canceled += () => confirmation.QueueFree();
				AddChild(confirmation);
				confirmation.PopupCentered();
			}
		}
		catch (Exception ex)
		{
			GD.PushError($"AQW stage export failed: {ex.Message}");
			if (GodotObject.IsInstanceValid(this) && IsInsideTree() && SceneManager.Instance.IsWorkspaceActive())
			{
				var error = new AcceptDialog { Title = "AQW stage export failed", DialogText = ex.Message };
				error.Confirmed += () => error.QueueFree();
				error.Canceled += () => error.QueueFree();
				AddChild(error);
				error.PopupCentered();
			}
		}
		finally
		{
			_mapExportPending = false;
		}
	}
	
	public Tuple<string,string> GetStageInfo()
	{
		var info = new Tuple<string, string>(_stageNameLineEdit.Text, _pathStageAssetLineEdit.Text);
		return info;
	}

	public void ClearStageInfo()
	{
		if (!SceneManager.Instance.ClearLoadedScene()) return;
		if (GodotObject.IsInstanceValid(_mapSettingsDialog)) _mapSettingsDialog.RequestClose();
		_stageNameLineEdit.Text = string.Empty;
		_pathStageAssetLineEdit.Text = string.Empty;
		StageAssetChanged?.Invoke(string.Empty);
	}



	private void OnLoadStageAssetButtonPressed()
	{
		OpenFileLoadStageScene();
	}

	private void OpenFileLoadStageScene()
	{
		if (!SceneManager.Instance.IsWorkspaceActive() || GodotObject.IsInstanceValid(_stageDialog) ||
			GodotObject.IsInstanceValid(_mapSettingsDialog)) return;
		var fileDialog = _stageDialog = new EditorFileDialog();
		fileDialog.FileMode = EditorFileDialog.FileModeEnum.OpenFile;
		fileDialog.Filters = new string[] { "*.tscn" };
		fileDialog.Access = EditorFileDialog.AccessEnum.Resources;
		fileDialog.CurrentDir = "res://Scenes/Locations/";
		fileDialog.Title = "Charger une scene";

		fileDialog.FileSelected += path =>
		{
			if (_stageDialog != fileDialog) return;
			_stageDialog = null;
			fileDialog.QueueFree();
			SetStageInfo(path);
		};
		fileDialog.Canceled += () =>
		{
			if (_stageDialog != fileDialog) return;
			_stageDialog = null;
			fileDialog.QueueFree();
		};
		AddChild(fileDialog);
		fileDialog.PopupCentered(new Vector2I(800, 600));

	}

	private PackedScene LoadStageScene(string path)
	{
		if (!ResourceLoader.Exists(path))
		{
			GD.PrintErr("Stage scene not found: " + path);
			return null;
		}
		var scene = GD.Load<PackedScene>(path);
		return scene;
	}

	private string GetStageNameFromPath(string path)
	{
		_stageName = System.IO.Path.GetFileNameWithoutExtension(path);
		_stageNameLineEdit.Text = _stageName;
		return _stageName;
	}

	public bool SetStageInfo(string path) => SetStageInfo(path, false);

	public bool SetStageInfo(string path, bool replacingProfile)
	{
		if (!SceneManager.Instance.IsWorkspaceActive() || string.IsNullOrWhiteSpace(path) ||
			path == SceneManager.WorkspaceScenePath) return false;
		if (!replacingProfile && CanChangeStageAsset != null && !CanChangeStageAsset(path)) return false;
		var scene = LoadStageScene(path);
		if (scene == null || !SceneManager.Instance.LoadMainStage(scene)) return false;
		if (GodotObject.IsInstanceValid(_mapSettingsDialog)) _mapSettingsDialog.RequestClose();
		_stageNameLineEdit.Text = GetStageNameFromPath(path);
		_pathStageAssetLineEdit.Text = path;
		if (!replacingProfile) StageAssetChanged?.Invoke(path);
		return true;
	}

	public void CancelPendingDialogs()
	{
		if (GodotObject.IsInstanceValid(_mapSettingsDialog)) _mapSettingsDialog.RequestClose();
		if (GodotObject.IsInstanceValid(_stageDialog))
		{
			var dialog = _stageDialog;
			_stageDialog = null;
			dialog.Hide();
			dialog.QueueFree();
		}
		if (GodotObject.IsInstanceValid(_exportDialog))
		{
			var dialog = _exportDialog;
			_exportDialog = null;
			dialog.Hide();
			dialog.QueueFree();
			_mapExportPending = false;
		}
	}
}
#endif
