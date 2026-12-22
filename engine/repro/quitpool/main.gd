extends Node
# Quit with a queue of low priority work: more low priority pool tasks than may run at once (three in ten of the pool's
# threads), then quit. The engine's own low priority tasks are the specialized pipelines it compiles in the background.
# Without the fix the main thread waits in WorkerThreadPool::exit_languages_threads for good: the run counts as a hang.
const TASKS = 200
const TASK_MSEC = 50
var n = 0
func _process(_d):
	n += 1
	if n == 30:
		for i in TASKS:
			WorkerThreadPool.add_task(OS.delay_msec.bind(TASK_MSEC), false)
		print("quit requested with %d tasks queued" % TASKS)
		get_tree().quit()
