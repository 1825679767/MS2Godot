extends Control
# Window resize: the main thread changes the size of the window every frame while the render thread draws. With the separate
# render thread, stock 4.8 drew the next frame with the new size on a swap chain image of the old one: "Vulkan device was
# lost" on an NVIDIA GPU, render area errors with the validation layer (add --gpu-validation).
# RESIZE_SECS (default 5) is the length; the window grows, shrinks and is minimized once a second.
var rng = RandomNumberGenerator.new()
var start = Time.get_ticks_msec()
var secs = 5.0
var resizes = 0
var minimized = 0
var last_second = 0

func _ready():
	if OS.has_environment("RESIZE_SECS"):
		secs = OS.get_environment("RESIZE_SECS").to_float()
	rng.seed = 1
	var rect = ColorRect.new()
	rect.color = Color.DARK_GREEN
	rect.set_anchors_preset(Control.PRESET_FULL_RECT)
	add_child(rect)
	resize()

func resize():
	DisplayServer.window_set_size(Vector2i(rng.randi_range(200, 1800), rng.randi_range(150, 1000)))
	resizes += 1

func _process(_d):
	var t = (Time.get_ticks_msec() - start) / 1000.0
	if t > secs:
		print("RESIZE done resizes=%d minimized=%d frames=%d" % [resizes, minimized, Engine.get_frames_drawn()])
		get_tree().quit()
		return
	if int(t) != last_second:
		last_second = int(t)
		minimized += 1
		DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_MINIMIZED)
	elif DisplayServer.window_get_mode() == DisplayServer.WINDOW_MODE_MINIMIZED:
		DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_WINDOWED)
	resize()
