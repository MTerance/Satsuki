using Godot;
using System;

namespace Satsuki.addons.decor_manager
{
#if TOOLS
    /// <summary>
    /// Sole owner of the Decor Manager preview context. The current editor tab is
    /// only a context check, never an arbitrary destination for generated nodes.
    /// </summary>
    public sealed class SceneManager
    {
        public const string WorkspaceScenePath = "res://addons/decor_manager/DecorManager.tscn";
        private const string PreviewName = "__DecorManagerPreview";
        internal const string PreviewMeta = "satsuki_decor_manager_preview";
        private static readonly SceneManager _instance = new SceneManager();
        public static SceneManager Instance => _instance;

        private Node3D _workspaceRoot;
        private Node3D _preview;
        private Node3D _loadedScene;
        private bool _visible;
        private SceneManager() { }

        private static bool IsAlive(Node node) =>
            GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion();

        private static bool IsWorkspaceRoot(Node node) =>
            IsAlive(node) && node is Node3D && node.SceneFilePath == WorkspaceScenePath;

        private bool HasPreview() =>
            IsWorkspaceRoot(_workspaceRoot) && IsAlive(_preview) &&
            _preview.GetParent() == _workspaceRoot && _preview.HasMeta(PreviewMeta);

        public bool IsWorkspaceActive() =>
            HasPreview() && _workspaceRoot.IsInsideTree() &&
            EditorInterface.Singleton.GetEditedSceneRoot() == _workspaceRoot;

        public void OpenWorkspace()
        {
            // DecorManager.tscn already belongs to the project. Never overwrite it.
            if (!ResourceLoader.Exists(WorkspaceScenePath))
            {
                GD.PushError($"Decor Manager: missing workspace {WorkspaceScenePath}");
                return;
            }
            if (!IsWorkspaceRoot(EditorInterface.Singleton.GetEditedSceneRoot()))
                EditorInterface.Singleton.OpenSceneFromPath(WorkspaceScenePath);
            // Do not assume that OpenSceneFromPath switched the tab synchronously.
        }

        /// <summary>
        /// Called on editor frames. A wrong or null root can never be bound.
        /// rebound indicates a fresh preview (e.g. the workspace tab was closed and reopened).
        /// </summary>
        public bool SynchronizeContext(out bool rebound)
        {
            rebound = false;
            var candidate = EditorInterface.Singleton.GetEditedSceneRoot();
            if (!IsWorkspaceRoot(candidate) || !candidate.IsInsideTree())
            {
                SetPreviewVisible(false);
                return false;
            }
            if (!HasPreview() || candidate != _workspaceRoot)
            {
                ReleaseWorkspace();
                _workspaceRoot = (Node3D)candidate;
                // Reclaim only a tagged preview saved accidentally in THIS dedicated scene.
                // Never delete arbitrary nodes or legacy markers from other scenes.
                foreach (Node child in _workspaceRoot.GetChildren())
                {
                    if (child is Node3D && child.HasMeta(PreviewMeta))
                    {
                        _workspaceRoot.RemoveChild(child);
                        child.QueueFree();
                    }
                }
                _preview = new Node3D { Name = PreviewName };
                _preview.SetMeta(PreviewMeta, true);
                _workspaceRoot.AddChild(_preview);
                // Owner is needed for editor scene-tree selection and native 3D tools.
                _preview.Owner = _workspaceRoot;
                rebound = true;
            }
            SetPreviewVisible(true);
            return true;
        }

        private void SetPreviewVisible(bool visible)
        {
            if (!HasPreview()) { _visible = false; return; }
            if (_visible == visible && _preview.Visible == visible) return;
            _visible = visible;
            _preview.Visible = visible;
            if (_preview.IsInsideTree())
                foreach (Node child in _preview.GetChildren())
                    if (child is Node3D marker && IsMarker(marker)) marker.UpdateGizmos();
        }

        public bool IsManagedNode(Node node) =>
            HasPreview() && IsAlive(node) &&
            node != _preview && _preview.IsAncestorOf(node);

        public bool IsMarker(Node3D node) =>
            IsManagedNode(node) && node.GetParent() == _preview && node != _loadedScene;

        public bool AddNodeToScene(Node3D node)
        {
            if (!IsWorkspaceActive() || !IsAlive(node) || node.GetParent() != null)
            {
                GD.PushWarning("Decor Manager: add rejected (inactive workspace or invalid node).");
                return false;
            }
            _preview.AddChild(node);
            node.Owner = _workspaceRoot;
            return true;
        }

        public bool RemoveNodeFromScene(Node3D node)
        {
            // Only direct, generated preview items may be removed by editing commands.
            if (!IsWorkspaceActive() || !IsMarker(node))
                return false;
            _preview.RemoveChild(node);
            node.QueueFree();
            return true;
        }

        public bool LoadMainStage(PackedScene scene)
        {
            if (!IsWorkspaceActive() || scene == null ||
                scene.ResourcePath == WorkspaceScenePath)
                return false;
            var instance = scene.Instantiate();
            if (instance is not Node3D stage)
            {
                instance?.Free();
                GD.PushError("Decor Manager: stage must have a Node3D root.");
                return false;
            }
            if (!ClearLoadedScene()) { stage.Free(); return false; }
            // The décor is not an editable marker. Keep it out of the saved preview.
            _preview.AddChild(stage);
            _loadedScene = stage;
            return true;
        }

        public bool ClearLoadedScene()
        {
            if (!IsWorkspaceActive()) return false;
            if (IsAlive(_loadedScene))
            {
                if (_loadedScene.GetParent() != _preview) return false;
                _preview.RemoveChild(_loadedScene);
                _loadedScene.QueueFree();
            }
            _loadedScene = null;
            return true;
        }

        /// <summary>Plugin shutdown/rebind: free only the group created by this manager.</summary>
        public void ReleaseWorkspace()
        {
            if (HasPreview())
            {
                _workspaceRoot.RemoveChild(_preview);
                _preview.QueueFree();
            }
            _preview = null;
            _loadedScene = null;
            _workspaceRoot = null;
            _visible = false;
        }
    }
#endif
}
