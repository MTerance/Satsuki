extends SceneTree
# Checks the Godot primitives used by SceneManager, not the C# editor plugin.
# Simulates editor scene detach/re-attach; the real editor tabs must be tested separately.

func _initialize() -> void:
    call_deferred("_test")

func _test() -> void:
    var workspace := Node3D.new()
    workspace.name = "DecorManagerSetup"
    root.add_child(workspace)
    var foreign := Node3D.new()
    foreign.name = "UnrelatedScene"
    var original := Node3D.new()
    original.name = "KeepMe"
    foreign.add_child(original)
    original.owner = foreign
    root.add_child(foreign)

    var preview := Node3D.new()
    preview.name = "__DecorManagerPreview"
    preview.set_meta("satsuki_decor_manager_preview", true)
    workspace.add_child(preview)
    preview.owner = workspace
    var marker := Node3D.new()
    marker.name = "gizmo_inter_SpawnPoint_1"
    marker.position = Vector3(3, 1, -7)
    preview.add_child(marker)
    marker.owner = workspace
    var zone := Node3D.new()
    preview.add_child(zone)
    zone.owner = workspace
    var mesh := MeshInstance3D.new()
    mesh.mesh = QuadMesh.new()
    zone.add_child(mesh)

    if not workspace.is_ancestor_of(marker) or foreign.is_ancestor_of(marker):
        _fail("Marker parent"); return
    if marker.owner != workspace or foreign.get_child_count() != 1:
        _fail("Owner / foreign root"); return

    # A scene switch must not free nodes or geometry.
    root.remove_child(workspace)
    preview.hide()
    await process_frame
    if not is_instance_valid(mesh) or not is_instance_valid(marker):
        _fail("Preview lifetime"); return
    root.add_child(workspace)
    preview.show()
    if not mesh.is_visible_in_tree() or marker.position != Vector3(3, 1, -7):
        _fail("Return to workspace"); return

    # Explicit cleanup removes only the managed preview, never the unrelated scene.
    workspace.remove_child(preview)
    preview.queue_free()
    await process_frame
    if is_instance_valid(marker) or is_instance_valid(mesh):
        _fail("Preview cleanup"); return
    if foreign.get_child_count() != 1 or foreign.get_child(0) != original:
        _fail("Foreign scene modified"); return
    workspace.free()
    foreign.free()
    print("PASS: native scene-tree ownership, detach/re-attach, transforms and selective cleanup")
    quit(0)

func _fail(reason: String) -> void:
    push_error("FAIL: " + reason)
    quit(1)
