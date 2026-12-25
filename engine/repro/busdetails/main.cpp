// The audio thread's read of a playback's bus details against the main loop's cleanup (engine patch 0057, docs/render-thread.md).
// SafeList and AudioServer::_cleanup_lists are the engine's own (run.sh takes the function out of audio_server.cpp); the mix here
// is its walk through the playback list with the copy of the details, held up in between as a busy machine holds up a thread.
#define _FORCE_INLINE_ inline
#define ERR_PRINT(m_text) fprintf(stderr, "%s\n", m_text)
#define memnew_allocator(m_type, m_allocator) new m_type
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <thread>
struct DefaultAllocator {};
template <typename T, typename A>
void memdelete_allocator(T *p_ptr) {
	delete p_ptr;
}
#include "safe_list.h"

struct AudioStreamPlaybackBusDetails {
	std::string bus = "a bus name that is long enough for the heap";
	float volume[96] = {};
};

struct Playback {
	std::atomic<AudioStreamPlaybackBusDetails *> bus_details = nullptr;
};

struct AudioServer {
	SafeList<Playback *> mix_callback_list, update_callback_list, listener_changed_callback_list, playback_list;
	SafeList<AudioStreamPlaybackBusDetails *> bus_details_graveyard, bus_details_graveyard_frame_old;
	void _cleanup_lists();
};

#include "cleanup_lists.inc"

int main(int argc, char **argv) {
	const int held_ms = argc > 1 ? atoi(argv[1]) : 5;
	static AudioServer server;
	static Playback playback;
	playback.bus_details = new AudioStreamPlaybackBusDetails;
	server.playback_list.insert(&playback);
	std::atomic<bool> stop = false;
	size_t mixes = 0;
	std::thread audio([&] {
		while (!stop) {
			for (Playback *p : server.playback_list) {
				AudioStreamPlaybackBusDetails *details = p->bus_details.load();
				std::this_thread::sleep_for(std::chrono::milliseconds(held_ms));
				AudioStreamPlaybackBusDetails copy = *details;
				mixes += copy.bus.empty() ? 0 : 1;
			}
			std::this_thread::sleep_for(std::chrono::milliseconds(2)); // between two mixes
		}
	});
	for (int i = 0; i < 2000; i++) {
		server.bus_details_graveyard.insert(playback.bus_details.exchange(new AudioStreamPlaybackBusDetails));
		server._cleanup_lists();
		std::this_thread::sleep_for(std::chrono::milliseconds(1));
	}
	stop = true;
	audio.join();
	server._cleanup_lists();
	server._cleanup_lists();
	int kept = 0;
	for (AudioStreamPlaybackBusDetails *details : server.bus_details_graveyard_frame_old) {
		kept += details != nullptr;
	}
	printf("mixes %zu, replaced details not freed after the last mix %d\n", mixes, kept);
	fflush(stdout);
	_Exit(kept == 0 ? 0 : 1);
}
