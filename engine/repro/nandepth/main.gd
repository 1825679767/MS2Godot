extends Node3D
# 100 transparent quads, and in each frame ten others of them have no distance to the camera: their sorting offset is NaN.
# Without the fix the sort of the transparent draws reads and writes in front of its list. The editor's engine prints "bad
# comparison function" and goes on (run.sh counts it as sort_errors); an export ends with SIGSEGV.
const FRAMES = 1500
const BROKEN = 10
var quads: Array[MeshInstance3D] = []
var n = 0
func _ready():
	DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
	seed(249)
	add_child(Camera3D.new())
	var mesh = QuadMesh.new()
	var mat = StandardMaterial3D.new()
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.albedo_color = Color(1, 0, 0, 0.1)
	mesh.material = mat
	for i in 100:
		var q = MeshInstance3D.new()
		q.mesh = mesh
		add_child(q)
		quads.append(q)
func _process(_d):
	quads.shuffle()
	for i in quads.size():
		quads[i].position = Vector3(randf_range(-3, 3), randf_range(-3, 3), randf_range(-60, -8))
		quads[i].sorting_offset = NAN if i < BROKEN else 0.0
	n += 1
	if n == FRAMES:
		print("%d frames drawn" % n)
		get_tree().quit()
