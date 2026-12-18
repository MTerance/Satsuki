extends SceneTree

func _initialize():
    call_deferred("test")

func test():
    var count = 0
    for extent in [Vector2(12, 6), Vector2(6, 12), Vector2(8, 8), Vector2(900, 2), Vector2(2, 900)]:
        var requested = (extent * 1.10).max(Vector2.ONE)
        var scale_px = 2048.0 / maxf(requested.x, requested.y)
        var width = clampi(roundi(requested.x * scale_px), 64, 2048)
        var height = clampi(roundi(requested.y * scale_px), 64, 2048)
        var ratio = float(width) / height
        var depth = maxf(requested.y, requested.x / ratio)
        var world_width = depth * ratio
        var vp = SubViewport.new()
        vp.own_world_3d = true
        vp.size = Vector2i(width, height)
        root.add_child(vp)
        var camera = Camera3D.new()
        camera.keep_aspect = Camera3D.KEEP_HEIGHT
        vp.add_child(camera)
        var center = Vector3(13.5, 2, -17.25)
        camera.position = center + Vector3(0, 20, 0)
        camera.look_at(center, Vector3.FORWARD)
        camera.set_orthogonal(depth, 0.05, 100)
        camera.make_current()
        var top_left = Vector3(center.x - world_width / 2, center.y, center.z - depth / 2)
        var bottom_right = Vector3(center.x + world_width / 2, center.y, center.z + depth / 2)
        var a = camera.unproject_position(top_left)
        var b = camera.unproject_position(bottom_right)
        var c = camera.unproject_position(center)
        if a.distance_to(Vector2.ZERO) > 0.1 or b.distance_to(Vector2(width, height)) > 0.1 or c.distance_to(Vector2(width, height) * 0.5) > 0.1:
            push_error(str(extent, " failed: ", a, " ", b, " ", c))
            quit(1)
            return
        print("PASS camera frame ", extent, " -> ", width, "x", height, "; ", a, " to ", b)
        vp.free()
        count += 1
    print("PASS ", count, " projection cases")
    quit()
