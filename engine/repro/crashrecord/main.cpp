// Forced crashes for the release engine's crash record (engine patch 0051), without the engine: run.sh beside it compiles
// this with the patched source and checks each end. First argument the folder for the record, then the case, then anything
// for a thread of its own. NOREC=1 leaves the handler out, to compare the exit codes.
#ifdef _WIN32
#include "crash_record_windows.h"
#include <windows.h>
#define UNDER_THREAD_EXIT
#else
#include "crash_record_linuxbsd.h"
#include <fcntl.h>
#include <pthread.h>
#include <sys/mman.h>
#include <unistd.h>
#define UNDER_THREAD_EXIT CrashRecord::thread_exit()
#endif

#include <csignal>
#include <cstdio>
#include <cstdlib>
#include <cstring>

#define NOINLINE __attribute__((noinline))

static const bool with_record = !getenv("NOREC");
static volatile int zero = 0, sink = 0;
static int *volatile bad = (int *)16;
static void (*volatile no_function)() = nullptr;

#ifndef _WIN32
// Code from a file that is no ELF file, as the .NET runtime maps its own libraries.
NOINLINE void in_other_file() {
	static const unsigned char CODE[] = { 0x55, 0x48, 0x89, 0xE5, 0xC7, 0x04, 0x25, 0x10, 0, 0, 0, 1, 0, 0, 0, 0x5D, 0xC3 }; // push rbp; mov rbp, rsp; mov dword ptr [16], 1; pop rbp; ret
	char path[] = "other-XXXXXX";
	const int file = mkstemp(path);
	if (file < 0 || ftruncate(file, 4096) || pwrite(file, "MZ", 2, 0) != 2 || pwrite(file, CODE, sizeof(CODE), 0x40) != sizeof(CODE)) {
		return;
	}
	char *code = (char *)mmap(nullptr, 4096, PROT_READ | PROT_EXEC, MAP_PRIVATE, file, 0);
	rename(path, "other.dll");
	((void (*)())(code + 0x40))();
	sink = sink + 1;
}
#endif

NOINLINE void leaf() {
	*bad = 1;
	sink = sink + 1;
}

NOINLINE int recurse(int n) {
	volatile char b[512];
	b[n & 511] = 1;
	return recurse(n + 1) + b[3];
}

NOINLINE int compare(const void *a, const void *b) {
	if ((sink = sink + 1) == 20) {
		leaf();
	}
	return *(const int *)a - *(const int *)b;
}

// A frame whose size is not known when it is compiled.
NOINLINE void aligned() {
	alignas(64) volatile char b[128];
	b[0] = 1;
	char *p = (char *)alloca(sink + 100);
	memset(p, 1, 50);
	leaf();
	sink = b[0] + p[3];
}

// The C library in the middle of the stack.
NOINLINE void through_library() {
	int v[64];
	for (int i = 0; i < 64; i++) {
		v[i] = 64 - i;
	}
	sink = 0;
	qsort(v, 64, sizeof(int), compare);
	sink = v[0];
}

NOINLINE void run(const char *c) {
	if (!strcmp(c, "fault")) {
		leaf();
	} else if (!strcmp(c, "text")) { // An address that is a text: it must not be in the record.
		int *volatile p = (int *)0x4142434445464748;
		*p = 1;
	} else if (!strcmp(c, "aligned")) {
		aligned();
	} else if (!strcmp(c, "library")) {
		through_library();
	} else if (!strcmp(c, "null_call")) {
		no_function();
	} else if (!strcmp(c, "divide")) {
		sink = 5 / zero;
	} else if (!strcmp(c, "illegal")) {
		__builtin_trap();
	} else if (!strcmp(c, "breakpoint")) {
		__asm__ volatile("int3");
	} else if (!strcmp(c, "abort")) {
		abort();
	} else if (!strcmp(c, "overflow")) {
		sink = recurse(0);
	} else if (!strcmp(c, "throw")) {
		throw 5;
#ifndef _WIN32
	} else if (!strcmp(c, "double_free")) {
		char *volatile p = (char *)malloc(100);
		free(p);
		free(p);
	} else if (!strcmp(c, "smashed")) { // The return addresses are gone: the rest of the stack is searched.
		volatile long b[2];
		volatile long *p = b;
		for (int i = 0; i < 200; i++) {
			p[i] = 0x55;
		}
	} else if (!strcmp(c, "other")) {
		in_other_file();
	} else if (!strcmp(c, "sent")) {
		kill(getpid(), SIGSEGV);
#endif
	}
	sink = sink + 1;
}

#ifdef _WIN32
DWORD WINAPI worker(void *p_case) {
#else
void *worker(void *p_case) {
#endif
	if (with_record) {
		CrashRecord::thread_enter();
	}
	run((const char *)p_case);
	UNDER_THREAD_EXIT;
	return 0;
}

int main(int argc, char **argv) {
	if (argc < 3) {
		return 2;
	}
#ifdef _WIN32
	SetErrorMode(SEM_NOGPFAULTERRORBOX | SEM_FAILCRITICALERRORS);
	wchar_t folder[512];
	MultiByteToWideChar(CP_UTF8, 0, argv[1], -1, folder, 512);
#else
	const char *folder = argv[1];
#endif
	if (with_record) {
		CrashRecord::initialize("test 1");
		CrashRecord::set_folder(folder);
	}
	const int threads = !strcmp(argv[2], "many") ? 16 : (!strcmp(argv[2], "threads") ? 20000 : (argc > 3 ? 1 : 0));
	void *what = threads == 16 ? (void *)"fault" : (void *)argv[2];
#ifdef _WIN32
	for (int i = 0; i < threads; i++) {
		HANDLE t = CreateThread(nullptr, 0, worker, what, 0, nullptr);
		if (threads != 16) {
			WaitForSingleObject(t, INFINITE);
			CloseHandle(t);
		}
	}
	Sleep(threads == 16 ? 20000 : 0);
#else
	for (int i = 0; i < threads; i++) {
		pthread_t t;
		pthread_create(&t, nullptr, worker, what);
		if (threads != 16) {
			pthread_join(t, nullptr);
		}
	}
	sleep(threads == 16 ? 20 : 0);
#endif
	if (!threads) {
		run(argv[2]);
	}
	return 0;
}
