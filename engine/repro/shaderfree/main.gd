extends Node3D
# Shader version slot race: every frame the main thread makes PER_FRAME fog shaders (one small variant; get_rid compiles
# a new shader on the calling thread) while the render thread frees the ones of the frame before. ShaderRD::version_free
# in stock 4.8 frees the version's slot and then reads the version's mutex from it, so a version_create on the main
# thread that takes the slot in between gets its mutex deleted. Only one thread makes shaders: the engine's shader
# compiler object has no lock of its own. The shaders cycle through CODES texts, so after the first round they load
# from the shader cache. force_sync lets the render thread catch up each frame, so the frees never pile up.
# Prints the count and the engine's memory once a second. Quits after SECONDS s.
const PER_FRAME = 200
const CODES = 32
const SECONDS = 40
var kept = []
var made = 0
var next_print = 0
func _process(_d):
	var now = Time.get_ticks_msec()
	if now >= next_print:
		next_print = now + 1000
		print("%d s: %d shaders, %d MB engine" % [now / 1000, made, OS.get_static_memory_usage() / 1048576])
	if now >= SECONDS * 1000:
		print("shaderfree done: %d shaders" % made)
		get_tree().quit()
		return
	RenderingServer.force_sync()
	var old = kept
	kept = []
	for i in PER_FRAME:
		old.pop_back()
		var s = Shader.new()
		s.code = "shader_type fog; void fog() { DENSITY = %f; }" % (float(made % CODES) / CODES)
		s.get_rid()
		kept.append(s)
		made += 1
