using Godot;
using Satsuki.addons.decor_manager;
using Satsuki.addons.decor_manager.Tools;
using Satsuki.Models;
using System;

#if TOOLS
[Tool]
public partial class DecorManagerTool : EditorPlugin
{
    private EditorDock _dockPanel;
    private VBoxContainer _shell;
    private ScrollContainer _scroll;
    private Label _contextLabel;
    private Button _openWorkspaceButton;
    private Control _content;
    private StageInfoContainer _stageInfoContainer;
    private GeneralInfoContainer _generalInfoContainer;
    private LobbyMenuContainer _lobbyMenuContainer;
    private GameMenuContainer _gameMenuContainer;
    private StageListContainer _stageListContainer;
    private Window _windowEditor;
    private SpawnPointGizmoPlugin _spawnPointGizmoPlugin;
    private readonly SceneManager _sceneManager = SceneManager.Instance;
    private StageResource _currentStage;
    private GameSurfaceDesignerPanel _surfaceDesigner;
    private EditorDock _boardDock;
    private ScrollContainer _boardScroll;
    private Label _boardContext;
    private bool _pickMouseDown;

    public override void _EnterTree()
    {
        _currentStage = new StageResource();
        _dockPanel = new EditorDock { Name = "Decor Manager" };
        _shell = new VBoxContainer { Name = "WorkspaceShell" };
        _shell.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _contextLabel = new Label { Text = "Decor Manager - open the dedicated scene" };
        _openWorkspaceButton = new Button { Text = "Open / return to Decor Manager" };
        _openWorkspaceButton.Pressed += _sceneManager.OpenWorkspace;
        _shell.AddChild(_contextLabel);
        _shell.AddChild(_openWorkspaceButton);
        _scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _shell.AddChild(_scroll);
        _dockPanel.AddChild(_shell);
        _dockPanel.DefaultSlot = (EditorDock.DockSlot)DockSlot.RightUl;
        AddDock(_dockPanel);
        _boardDock = new EditorDock { Name = "Board Designer" };
        var boardShell = new VBoxContainer();
        boardShell.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _boardContext = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        boardShell.AddChild(_boardContext);
        _boardScroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        boardShell.AddChild(_boardScroll);
        _boardDock.AddChild(boardShell);
        _boardDock.DefaultSlot = (EditorDock.DockSlot)DockSlot.RightUl;
        AddDock(_boardDock);
        SetInputEventForwardingAlwaysEnabled();
        _spawnPointGizmoPlugin = new SpawnPointGizmoPlugin();
        AddNode3DGizmoPlugin(_spawnPointGizmoPlugin);
        SetProcess(true);
        // No scene is opened or recreated implicitly. _Process binds the dedicated tab when ready.
    }

    public override void _Process(double delta)
    {
        if (!GodotObject.IsInstanceValid(_dockPanel)) return;
        bool active = _sceneManager.SynchronizeContext(out bool rebound);
        if (active && rebound)
        {
            bool hadContent = GodotObject.IsInstanceValid(_content);
            DestroyContent();
            if (hadContent)
                GD.PushWarning("Decor Manager: workspace was reopened; reload the saved profile.");
            _currentStage = new StageResource();
        }

        if (active && !GodotObject.IsInstanceValid(_content))
            CreateWorkspaceContent();

        if (GodotObject.IsInstanceValid(_content))
        {
            _scroll.Visible = active;
            _content.Visible = active;
            if (active && _content.GetNodeOrNull<VBoxContainer>("VBoxContainer") is VBoxContainer layout)
                _content.CustomMinimumSize = layout.GetCombinedMinimumSize();
            _content.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        }
        if (!active)
        {
            if (GodotObject.IsInstanceValid(_windowEditor)) CloseWindows();
            if (GodotObject.IsInstanceValid(_stageInfoContainer)) _stageInfoContainer.CancelPendingDialogs();
            if (GodotObject.IsInstanceValid(_surfaceDesigner)) _surfaceDesigner.CancelPendingDialogs();
        }

        _contextLabel.Text = active ? "Decor Manager - workspace active" :
            "Decor Manager - editing locked outside the dedicated scene";
        _openWorkspaceButton.Visible = !active;
        _scroll.Visible = active;
        _boardScroll.Visible = active;
        _boardContext.Visible = !active;
        _boardContext.Text = "Ouvrir la scene de travail depuis Decor Manager.";
        if (GodotObject.IsInstanceValid(_surfaceDesigner))
            _surfaceDesigner.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (!active) _pickMouseDown = false;
    }

    public override int _Forward3DGuiInput(Camera3D camera, InputEvent @event)
    {
        if (!CanEdit() || !GodotObject.IsInstanceValid(_surfaceDesigner)) return (int)EditorPlugin.AfterGuiInput.Pass;
        if (@event is InputEventMouseButton mouse && mouse.ButtonIndex == MouseButton.Left)
        {
            if (!mouse.Pressed && _pickMouseDown)
            {
                _pickMouseDown = false;
                return (int)EditorPlugin.AfterGuiInput.Stop;
            }
            if (mouse.Pressed && !mouse.AltPressed && !mouse.CtrlPressed && !mouse.ShiftPressed && !mouse.MetaPressed
                && _surfaceDesigner.AnchorPicking)
            {
                _pickMouseDown = true;
                _surfaceDesigner.PickAnchor(camera, mouse.Position);
                return (int)EditorPlugin.AfterGuiInput.Stop;
            }
        }
        if (_surfaceDesigner.AnchorPicking && @event is InputEventKey key && key.Pressed && key.Keycode == Key.Escape)
        {
            _surfaceDesigner.CancelAnchorPicking();
            return (int)EditorPlugin.AfterGuiInput.Stop;
        }
        return (int)EditorPlugin.AfterGuiInput.Pass;
    }

    private bool CanEdit() =>
        _sceneManager.IsWorkspaceActive() &&
        GodotObject.IsInstanceValid(_content) &&
        !_content.IsQueuedForDeletion();

    private void CreateWorkspaceContent()
    {
        if (!_sceneManager.IsWorkspaceActive()) return;
        var packed = GD.Load<PackedScene>("res://addons/decor_manager/Scenes/control.tscn");
        if (packed == null) { GD.PushError("Decor Manager: missing dock content."); return; }
        _content = packed.Instantiate<Control>();
        _content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _content.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _stageInfoContainer = _content.FindChild("StageInfoContainer", true, false) as StageInfoContainer;
        _generalInfoContainer = _content.FindChild("GeneralInfoContainer", true, false) as GeneralInfoContainer;
        _lobbyMenuContainer = _content.FindChild("LobbyMenuContainer", true, false) as LobbyMenuContainer;
        _gameMenuContainer = _content.FindChild("GameMenuContainer", true, false) as GameMenuContainer;
        if (_stageInfoContainer == null || _generalInfoContainer == null ||
            _lobbyMenuContainer == null || _gameMenuContainer == null)
        {
            GD.PushError("Decor Manager: incomplete dock content.");
            _content.Free();
            _content = null;
            return;
        }

        _generalInfoContainer.NewStageResourceRequested += OnNewStageResourceRequested;
        _generalInfoContainer.LoadStageResourceRequested += OnLoadStageResourceRequested;
        _generalInfoContainer.SaveStageResourceRequested += OnSaveStageResourceRequested;
        // Child _Ready methods build indicators, only now that the workspace is bound.
        // The existing content has a VBoxContainer inside an ordinary Control.
        // Give the scroll container its true minimum size.
        _surfaceDesigner = new GameSurfaceDesignerPanel
        { Name = "GameSurfaceDesigner", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _boardScroll.AddChild(_surfaceDesigner);
        _stageInfoContainer.CanChangeStageAsset = path => _surfaceDesigner.CanChangeStage(path, _currentStage.Id > 0);
        _stageInfoContainer.StageAssetChanged += _surfaceDesigner.OnStageAssetChanged;
        _scroll.AddChild(_content);
    }

    private void DestroyContent()
    {
        if (GodotObject.IsInstanceValid(_stageInfoContainer))
        {
            _stageInfoContainer.CanChangeStageAsset = null;
            if (GodotObject.IsInstanceValid(_surfaceDesigner))
                _stageInfoContainer.StageAssetChanged -= _surfaceDesigner.OnStageAssetChanged;
        }
        if (GodotObject.IsInstanceValid(_surfaceDesigner))
        {
            _surfaceDesigner.CancelPendingDialogs();
            _surfaceDesigner.Hide();
            _surfaceDesigner.ProcessMode = ProcessModeEnum.Disabled;
            _surfaceDesigner.GetParent()?.RemoveChild(_surfaceDesigner);
            _surfaceDesigner.QueueFree();
        }
        _surfaceDesigner = null;
        _pickMouseDown = false;
        if (GodotObject.IsInstanceValid(_generalInfoContainer))
        {
            _generalInfoContainer.NewStageResourceRequested -= OnNewStageResourceRequested;
            _generalInfoContainer.LoadStageResourceRequested -= OnLoadStageResourceRequested;
            _generalInfoContainer.SaveStageResourceRequested -= OnSaveStageResourceRequested;
        }
        if (GodotObject.IsInstanceValid(_content))
        {
            _content.Hide();
            _content.ProcessMode = ProcessModeEnum.Disabled;
            _content.GetParent()?.RemoveChild(_content);
            _content.QueueFree();
        }
        _content = null;
        _stageInfoContainer = null;
        _generalInfoContainer = null;
        _lobbyMenuContainer = null;
        _gameMenuContainer = null;
    }

    private void OnNewStageResourceRequested()
    {
        if (!CanEdit() || _surfaceDesigner.ExportInProgress) return;
        _stageInfoContainer.ClearStageInfo();
        _generalInfoContainer.ClearGeneralInfo();
        _currentStage = new StageResource();
        _lobbyMenuContainer.SetLobbyInfo(_currentStage.LobbyInfo ?? new LobbyInfo());
        _gameMenuContainer.SetStageInfo(_currentStage.StageInfo ?? new StageInfo());
    }

    public void LoadStageResource(string path)
    {
        if (!CanEdit()) return;
        var resource = StageResource.Load(path);
        if (resource == null) { GD.PushError("Decor Manager: unable to load profile."); return; }
        LoadStageResource(resource);
    }

    private void LoadStageResource(StageResource resource)
    {
        if (!CanEdit() || resource == null || _surfaceDesigner.ExportInProgress) return;
        // Parse and validate the stored surface profile before touching the current stage.
        GameSurfaceProfile surfaceProfile;
        try
        {
            surfaceProfile = GameSurfaceDesignerPanel.PrepareProfile(resource.ScenePath,
                resource.StageInfo?.GameSurfaceProfileJson);
        }
        catch (Exception ex) { _surfaceDesigner.ShowError(ex.Message); return; }
        // Do not reset the current profile until the replacement décor loaded successfully.
        if (!_stageInfoContainer.SetStageInfo(resource.ScenePath, true)) return;
        _surfaceDesigner.SetProfile(resource.ScenePath, surfaceProfile);
        _currentStage = resource;
        _generalInfoContainer.UpdateGeneralInfo(resource.Name, resource.ResourcePath);
        _lobbyMenuContainer.SetLobbyInfo(resource.LobbyInfo ?? new LobbyInfo());
        _gameMenuContainer.SetStageInfo(resource.StageInfo ?? new StageInfo());
    }

    private void OnLoadStageResourceRequested()
    {
        if (!CanEdit() || _surfaceDesigner.ExportInProgress || GodotObject.IsInstanceValid(_windowEditor)) return;
        var packed = GD.Load<PackedScene>("res://addons/decor_manager/Scenes/stage_list_container.tscn");
        if (packed == null) return;
        _stageListContainer = packed.Instantiate<StageListContainer>();
        _windowEditor = new Window
        {
            Title = "Charger une configuration de scene",
            Size = new Vector2I(800, 600)
        };
        _windowEditor.CloseRequested += CloseWindows;
        _stageListContainer.CloseStageSelectorWindow += CloseWindows;
        _stageListContainer.StageResourceSelected += OnStageResourceSelected;
        _windowEditor.AddChild(_stageListContainer);
        AddChild(_windowEditor);
        _windowEditor.PopupCentered();
    }

    private void OnStageResourceSelected(int id)
    {
        try
        {
            if (!CanEdit()) return;
            var resource = new StageResource();
            resource.Load(id);
            if (resource.Id != id)
            {
                GD.PushError($"Decor Manager: profile {id} not found.");
                return;
            }
            LoadStageResource(resource);
        }
        finally { CloseWindows(); }
    }

    private void CloseWindows()
    {
        if (GodotObject.IsInstanceValid(_stageListContainer))
        {
            _stageListContainer.CloseStageSelectorWindow -= CloseWindows;
            _stageListContainer.StageResourceSelected -= OnStageResourceSelected;
        }
        if (GodotObject.IsInstanceValid(_windowEditor))
        {
            _windowEditor.CloseRequested -= CloseWindows;
            _windowEditor.Hide();
            _windowEditor.QueueFree();
        }
        _stageListContainer = null;
        _windowEditor = null;
    }

    private void OnSaveStageResourceRequested()
    {
        if (!CanEdit()) return;
        try
        {
            BuildStageResource();
            if (!_currentStage.Save()) throw new InvalidOperationException("La sauvegarde du profil a echoue.");
            GD.Print($"Decor Manager: profil {_currentStage.Id} sauvegarde.");
        }
        catch (Exception ex) { _surfaceDesigner.ShowError(ex.Message); }
    }

    public void BuildStageResource()
    {
        if (!CanEdit()) return;
        var generalInfo = _generalInfoContainer.GetGeneralInfo();
        var sceneInfo = _stageInfoContainer.GetStageInfo();
        string surfaceJson = _surfaceDesigner.Snapshot(sceneInfo.Item2);
        _currentStage.Name = generalInfo.Item1;
        _currentStage.SceneName = sceneInfo.Item1;
        _currentStage.ScenePath = sceneInfo.Item2;
        _currentStage.LobbyInfo = _lobbyMenuContainer.GetLobbyInfo();
        _currentStage.StageInfo = _gameMenuContainer.GetStageInfo();
        _currentStage.StageInfo.GameSurfaceProfileJson = surfaceJson;
        _currentStage.SavedAt = DateTime.Now.ToString();
    }

    public override void _ExitTree()
    {
        CloseWindows();
        DestroyContent();
        if (GodotObject.IsInstanceValid(_spawnPointGizmoPlugin))
        {
            RemoveNode3DGizmoPlugin(_spawnPointGizmoPlugin);
            _spawnPointGizmoPlugin = null;
        }
        _sceneManager.ReleaseWorkspace();
        if (GodotObject.IsInstanceValid(_boardDock))
        {
            RemoveDock(_boardDock);
            _boardDock.QueueFree();
            _boardDock = null;
        }
        if (GodotObject.IsInstanceValid(_dockPanel))
        {
            if (GodotObject.IsInstanceValid(_openWorkspaceButton))
                _openWorkspaceButton.Pressed -= _sceneManager.OpenWorkspace;
            RemoveDock(_dockPanel);
            _dockPanel.QueueFree();
            _dockPanel = null;
        }
    }
}
#endif
