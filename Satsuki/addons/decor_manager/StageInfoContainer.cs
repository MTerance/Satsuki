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
	private bool _mapExportPending;
	private const string WorkspaceScenePath = "res://addons/decor_manager/DecorManager.tscn";
	private LineEdit _stageNameLineEdit;
	private LineEdit _pathStageAssetLineEdit;

	private string _stageAssetPath;
	private string _stageName;

	// Called when the node enters the scene tree for the first time.
	public override void _Ready()
	{
		GD.Print("Test ready Stageinfo container");
		_loadStageAssetButton = FindChild("LoadStageAssetButton") as Button;
		_stageNameLineEdit = FindChild("StageNameLineEdit") as LineEdit;
		_pathStageAssetLineEdit = FindChild("PathStageAssetLineEdit") as LineEdit;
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
	}

	// Called every frame. 'delta' is the elapsed time since the previous frame.
	public override void _Process(double delta)
	{
		if (GodotObject.IsInstanceValid(_exportStageMapButton))
			_exportStageMapButton.Disabled = _mapExportPending || !CanExportStageMap();
	}

	private bool CanExportStageMap()
	{
		var root = EditorInterface.Singleton.GetEditedSceneRoot();
		return GodotObject.IsInstanceValid(root)
			&& root.SceneFilePath == WorkspaceScenePath
			&& GodotObject.IsInstanceValid(_pathStageAssetLineEdit)
			&& !string.IsNullOrWhiteSpace(_pathStageAssetLineEdit.Text);
	}

	private void OpenStageMapExportDialog()
	{
		if (_mapExportPending || !CanExportStageMap())
			return;

		string scenePath = _pathStageAssetLineEdit.Text;
		_mapExportPending = true;
		var dialog = new EditorFileDialog
		{
			Title = "Choose export folder (stage.json + stage.png)",
			Access = EditorFileDialog.AccessEnum.Filesystem,
			FileMode = EditorFileDialog.FileModeEnum.OpenDir
		};
		dialog.DirSelected += folder =>
		{
			dialog.QueueFree();
			ExportStageMap(scenePath, folder);
		};
		dialog.Canceled += () =>
		{
			_mapExportPending = false;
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
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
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
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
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
		_stageNameLineEdit.Text = string.Empty;
		_pathStageAssetLineEdit.Text = string.Empty;
		ClearLoadedStage();
	}

	private void ClearLoadedStage()
	{
		SceneManager.Instance.ClearLoadedScene();
	}


	private void OnLoadStageAssetButtonPressed()
	{
		OpenFileLoadStageScene();
	}

	private void OpenFileLoadStageScene()
	{
		var fileDialog = new EditorFileDialog();
		fileDialog.FileMode = EditorFileDialog.FileModeEnum.OpenFile;
		fileDialog.Filters = new string[] { "*.tscn" };
		fileDialog.Access = EditorFileDialog.AccessEnum.Resources;
		fileDialog.CurrentDir = "res://Scenes/Locations/";
		fileDialog.Title = "Charger une scene";

		fileDialog.FileSelected += OnStageFileSelected;
		fileDialog.Canceled += () => fileDialog.QueueFree();
		EditorInterface.Singleton.GetBaseControl().AddChild(fileDialog);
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

	public void SetStageInfo(string path)
	{
		var scene = LoadStageScene(path);

		if (scene != null)
		{
			var stageName = GetStageNameFromPath(path);
			_stageNameLineEdit.Text = stageName;
			_pathStageAssetLineEdit.Text = path;
			SceneManager.Instance.LoadMainStage(scene);
			// EmitSignal(SignalName.LoadStageAssetRequested,scene);   // Do something with the loaded scene
		}
	}

	private void OnStageFileSelected(string path)
	{
		SetStageInfo(path);
	}
}
#endif

