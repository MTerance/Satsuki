using Godot;
using Satsuki.addons.decor_manager.Tools;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

#if TOOLS
/// <summary>Independent cartographic configuration; never edits the live stage tree.</summary>
[Tool]
public partial class StageMapSettingsDialog : Window
{
    private string _scenePath;
    private Func<bool> _contextActive;
    private StageCaptureInspection _inspection;
    private readonly HashSet<string> _excluded = new(StringComparer.Ordinal);
    private LineEdit _groundY, _search, _cutY;
    private CheckBox _heightClipping;
    private Tree _meshTree;
    private TextureRect _preview;
    private Label _status, _selectionInfo;
    private Button _save, _render, _export, _clear, _refresh;
    private EditorFileDialog _folderDialog;
    private ImageTexture _texture;
    private bool _busy, _closing, _rebuilding;
    public bool Closing => _closing;

    public void Initialize(string scenePath, Func<bool> contextActive)
    {
        _scenePath = scenePath;
        _contextActive = contextActive;
        _inspection = StageCaptureService.Inspect(scenePath);
        StageMapSettingsStore.GetStageId(scenePath); // Require a stable saved resource UID.
        StageMapSettings stored = StageMapSettingsStore.Load(scenePath);
        if (stored != null)
            foreach (string path in stored.ExcludedMeshPaths) _excluded.Add(path);

        Title = "Stage Map Generator — F.2.2";
        MinSize = new Vector2I(720, 500);
        Transient = true;
        Exclusive = true;
        Visible = false;
        CloseRequested += RequestClose;

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 12);
        margin.AddThemeConstantOverride("margin_right", 12);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var root = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        margin.AddChild(root);
        root.AddChild(new Label { Text = $"Stage: {scenePath}", AutowrapMode = TextServer.AutowrapMode.WordSmart });

        var groundRow = new HBoxContainer();
        root.AddChild(groundRow);
        groundRow.AddChild(new Label { Text = "Floor reference Y (Godot world units)" });
        _groundY = new LineEdit
        {
            PlaceholderText = "e.g. 0.15 or -3.5",
            Text = stored == null ? "" : stored.ReferenceY.ToString("R", CultureInfo.InvariantCulture),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        groundRow.AddChild(_groundY);
        _groundY.TextChanged += _ => InvalidatePreview();
        var clipRow = new HBoxContainer();
        root.AddChild(clipRow);
        _heightClipping = new CheckBox { Text = "Height clipping (hide above Y)", ButtonPressed = stored?.MaxVisibleY.HasValue == true };
        clipRow.AddChild(_heightClipping);
        _cutY = new LineEdit
        {
            PlaceholderText = "Absolute world Y, e.g. 3.2",
            Text = stored?.MaxVisibleY?.ToString("R", CultureInfo.InvariantCulture) ?? "",
            Editable = _heightClipping.ButtonPressed,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        clipRow.AddChild(_cutY);
        _heightClipping.Toggled += enabled => { _cutY.Editable = enabled && !_busy; InvalidatePreview(); };
        _cutY.TextChanged += _ => InvalidatePreview();
        root.AddChild(new Label { Text = "Cut Y is an absolute altitude above the floor. Mesh exclusions are optional.", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        _selectionInfo = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        root.AddChild(_selectionInfo);

        var split = new HSplitContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        root.AddChild(split);
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(300, 240), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        split.AddChild(left);
        left.AddChild(new Label { Text = "Check roof / ceiling meshes to exclude (exact mesh paths)" });
        _search = new LineEdit { PlaceholderText = "Filter mesh paths…" };
        left.AddChild(_search);
        _search.TextChanged += _ => RebuildMeshTree();
        _meshTree = new Tree
        {
            Columns = 2, HideRoot = true, ColumnTitlesVisible = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 180)
        };
        left.AddChild(_meshTree);
        _meshTree.SetColumnTitle(0, "Exclude mesh (source path)");
        _meshTree.SetColumnTitle(1, "World Y");
        _meshTree.SetColumnExpand(1, false);
        _meshTree.SetColumnCustomMinimumWidth(1, 125);
        _meshTree.ItemEdited += OnMeshEdited;

        var listButtons = new HBoxContainer();
        left.AddChild(listButtons);
        _clear = AddButton(listButtons, "Clear exclusions", () =>
        {
            _excluded.Clear();
            RebuildMeshTree();
            InvalidatePreview();
        });
        _refresh = AddButton(listButtons, "Reload source list", () =>
        {
            try
            {
                _inspection = StageCaptureService.Inspect(_scenePath);
                RebuildMeshTree();
                InvalidatePreview();
            }
            catch (Exception ex) { SetStatus(ex.Message); }
        });

        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(280, 240) };
        split.AddChild(right);
        right.AddChild(new Label { Text = "Map preview — not a screenshot of the editor" });
        _preview = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(240, 200)
        };
        right.AddChild(_preview);

        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        root.AddChild(_status);
        var actions = new HBoxContainer();
        root.AddChild(actions);
        _save = AddButton(actions, "Save settings", SaveSettings);
        _render = AddButton(actions, "Preview map", RenderPreview);
        _export = AddButton(actions, "Export configured map (v2 draft)", ChooseExportFolder);
        AddButton(actions, "Close", RequestClose);

        RebuildMeshTree();
        SetStatus(stored == null
            ? "Enter the actual floor Y. Select roof meshes, then preview or export."
            : "Saved settings loaded for this stage. Preview to verify the current source.");
    }

    private static Button AddButton(Node parent, string text, Action action)
    {
        var button = new Button { Text = text };
        button.Pressed += action;
        parent.AddChild(button);
        return button;
    }

    private bool Active() => !_closing && IsInsideTree() && _contextActive?.Invoke() == true;

    private void RebuildMeshTree()
    {
        if (!GodotObject.IsInstanceValid(_meshTree)) return;
        _rebuilding = true;
        try
        {
            _meshTree.Clear();
            TreeItem root = _meshTree.CreateItem();
            string filter = _search.Text.Trim();
            foreach (var mesh in _inspection.Meshes.OrderByDescending(m => m.Bounds.Max.Y).ThenBy(m => m.Path, StringComparer.Ordinal))
            {
                if (filter.Length > 0 && mesh.Path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                TreeItem row = _meshTree.CreateItem(root);
                row.SetCellMode(0, TreeItem.TreeCellMode.Check);
                row.SetText(0, mesh.Path);
                row.SetChecked(0, _excluded.Contains(mesh.Path));
                row.SetEditable(0, !_busy);
                row.SetText(1, $"{mesh.Bounds.Min.Y:G5} … {mesh.Bounds.Max.Y:G5}");
                row.SetMetadata(0, mesh.Path);
                row.SetTooltipText(0, $"{mesh.Path}\nWorld Y: {mesh.Bounds.Min.Y:G6} … {mesh.Bounds.Max.Y:G6}");
            }
            var known = _inspection.Meshes.Select(m => m.Path).ToHashSet(StringComparer.Ordinal);
            int stale = _excluded.Count(p => !known.Contains(p));
            _selectionInfo.Text = $"Source geometry Y: {_inspection.Bounds.Min.Y:G6} … {_inspection.Bounds.Max.Y:G6} | " +
                $"{_excluded.Count} exclusions / {_inspection.Meshes.Count} meshes" +
                (stale > 0 ? $" | {stale} obsolete paths — clear and reselect before export" : "");
        }
        finally { _rebuilding = false; }
    }

    private void OnMeshEdited()
    {
        if (_busy || _rebuilding || _closing || _meshTree.GetEditedColumn() != 0) return;
        TreeItem item = _meshTree.GetEdited();
        if (item == null) return;
        string path = item.GetMetadata(0).AsString();
        if (item.IsChecked(0)) _excluded.Add(path);
        else _excluded.Remove(path);
        // Rebuild outside the item's callback; this also keeps filtered selections.
        InvalidatePreview();
        Callable.From(RebuildMeshTree).CallDeferred();
    }

    private StageMapSettings ReadSettings()
    {
        if (!Active()) throw new InvalidOperationException("Return to the dedicated Decor Manager workspace.");
        float? cut = null;
        if (_heightClipping.ButtonPressed)
        {
            if (!float.TryParse(_cutY.Text.Trim().Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
                throw new ArgumentException("Enter a finite clipping Y, e.g. 3.2 or -1,5.");
            cut = value;
        }
        return StageMapSettings.Create(StageMapSettings.ParseReferenceY(_groundY.Text), _excluded, cut)
            .ValidateFor(_inspection);
    }

    private void SaveSettings()
    {
        if (_busy) return;
        try
        {
            StageMapSettings settings = ReadSettings();
            StageMapSettingsStore.Save(_scenePath, settings);
            SetStatus("Stage map settings saved locally for this stage UID." + FloorNote(settings));
        }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    private string FloorNote(StageMapSettings settings) =>
        settings.ReferenceY < _inspection.Bounds.Min.Y || settings.ReferenceY > _inspection.Bounds.Max.Y
            ? " Warning: reference Y is outside the visible source geometry range; verify the value."
            : "";

    private async void RenderPreview()
    {
        if (_busy) return;
        try
        {
            StageMapSettings settings = ReadSettings();
            SetBusy(true);
            SetStatus("Rendering preview…");
            byte[] png = await StageMapExporter.PreviewAsync(this, _scenePath, settings);
            if (!Active()) return;
            using var image = new Image();
            if (image.LoadPngFromBuffer(png) != Error.Ok)
                throw new InvalidOperationException("Cannot decode the generated PNG.");
            ReleasePreview();
            _texture = ImageTexture.CreateFromImage(image);
            _preview.Texture = _texture;
            SetStatus($"Preview ready: {image.GetWidth()} × {image.GetHeight()} px." + FloorNote(settings));
        }
        catch (Exception ex) { if (Active()) SetStatus(ex.Message); }
        finally { FinishOperation(); }
    }

    private void ChooseExportFolder()
    {
        if (_busy || GodotObject.IsInstanceValid(_folderDialog)) return;
        try
        {
            StageMapSettings settings = ReadSettings();
            var dialog = _folderDialog = new EditorFileDialog
            {
                Title = "Choose export folder (configured stage-map v2 draft)",
                Access = EditorFileDialog.AccessEnum.Filesystem,
                FileMode = EditorFileDialog.FileModeEnum.OpenDir
            };
            dialog.DirSelected += destination =>
            {
                if (_folderDialog != dialog) return;
                _folderDialog = null;
                dialog.QueueFree();
                ExportMap(destination, settings);
            };
            dialog.Canceled += () =>
            {
                if (_folderDialog != dialog) return;
                _folderDialog = null;
                dialog.QueueFree();
                FinishOperation();
            };
            AddChild(dialog);
            SetBusy(true);
            dialog.PopupCentered(new Vector2I(800, 600));
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message);
            FinishOperation();
        }
    }

    private async void ExportMap(string destination, StageMapSettings settings)
    {
        try
        {
            if (!Active()) throw new InvalidOperationException("The selected stage changed.");
            SetStatus("Exporting configured stage map…");
            string folder = await StageMapExporter.ExportConfiguredAsync(this, _scenePath, destination, settings);
            GD.Print($"Configured stage map exported: {folder}");
            if (Active())
                SetStatus($"Export complete (v2 draft): {folder}\nSettings are saved locally only with Save settings." + FloorNote(settings));
        }
        catch (Exception ex) { if (Active()) SetStatus(ex.Message); GD.PushError($"Configured stage map: {ex.Message}"); }
        finally { FinishOperation(); }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _groundY.Editable = _search.Editable = !busy;
        _heightClipping.Disabled = busy;
        _cutY.Editable = !busy && _heightClipping.ButtonPressed;
        _save.Disabled = _render.Disabled = _export.Disabled = _clear.Disabled = _refresh.Disabled = busy;
        RebuildMeshTree();
    }

    private void SetStatus(string text)
    {
        if (GodotObject.IsInstanceValid(_status)) _status.Text = text;
    }

    private void ReleasePreview()
    {
        if (GodotObject.IsInstanceValid(_preview)) _preview.Texture = null;
        if (GodotObject.IsInstanceValid(_texture)) _texture.Dispose();
        _texture = null;
    }

    private void InvalidatePreview()
    {
        if (_busy || _closing) return;
        ReleasePreview();
        SetStatus("Settings changed. Generate a new preview before checking the result.");
    }

    private void FinishOperation()
    {
        if (!GodotObject.IsInstanceValid(this) || !IsInsideTree()) return;
        if (_closing)
        {
            _busy = false;
            QueueFree();
            return;
        }
        SetBusy(false);
    }

    public void RequestClose()
    {
        if (_closing) return;
        _closing = true;
        ReleasePreview();
        Hide();
        if (GodotObject.IsInstanceValid(_folderDialog))
        {
            var dialog = _folderDialog;
            _folderDialog = null;
            dialog.Hide();
            dialog.QueueFree();
            _busy = false;
        }
        if (!_busy) QueueFree();
    }
}
#endif
