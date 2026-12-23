// The Windows part of the check of the engine's crash record (engine patch 0051, run-windows.sh): faults a library takes itself,
// native code below C# code (stood in for by a function made at run time and by a library with a .NET header), and a record
// that cannot be finished. "crashrecord.exe <folder> <case>" prints "ok" where the program has to go on.
#include "crash_record_windows.h"

#include <windows.h>

#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>

typedef void (*Call)(void (*)());

// The one fault that is taken, and the same in code made at run time.
extern "C" void fault_at(void *p_address);
asm(".globl fault_at\nfault_at:\n\tmovl $1, (%rcx)\n\tret\n");
static uint8_t *code;
static std::atomic<int> taken = 0;
static int *volatile wrong = (int *)32;
static bool take = true;

static LONG WINAPI taker(EXCEPTION_POINTERS *p_exception) {
	if (!take || p_exception->ExceptionRecord->ExceptionCode != EXCEPTION_ACCESS_VIOLATION || (p_exception->ContextRecord->Rip != uint64_t(fault_at) && p_exception->ContextRecord->Rip != uint64_t(code))) {
		return EXCEPTION_CONTINUE_SEARCH;
	}
	taken++;
	p_exception->ContextRecord->Rip += 6;
	return EXCEPTION_CONTINUE_EXECUTION;
}

static void __attribute__((noinline)) fault() {
	fault_at((void *)16);
	asm volatile("");
}

static void __attribute__((noinline)) fault_of_csharp() {
	((void (*)(void *))code)((void *)16);
	asm volatile("");
}

// Code without a file, like the .NET runtime's: "below" calls its argument; "lost" does it with a frame pointer that leads nowhere.
static void make_code(Call &r_below, Call &r_lost) {
	code = (uint8_t *)VirtualAlloc(nullptr, 4096, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
	static const uint8_t FAULT[] = { 0xC7, 0x01, 1, 0, 0, 0, 0xC3 };
	static const uint8_t BELOW[] = { 0x48, 0x83, 0xEC, 0x28, 0xFF, 0xD1, 0x90, 0x48, 0x83, 0xC4, 0x28, 0xC3 };
	static const uint8_t BELOW_INFO[] = { 1, 4, 1, 0, 4, 0x42, 0, 0 };
	// push rbp; sub rsp, 0x20; mov rbp, 0x10; call rcx; nop; add rsp, 0x20; pop rbp; ret
	static const uint8_t LOST[] = { 0x55, 0x48, 0x83, 0xEC, 0x20, 0x48, 0xC7, 0xC5, 0x10, 0, 0, 0, 0xFF, 0xD1, 0x90, 0x48, 0x83, 0xC4, 0x20, 0x5D, 0xC3 };
	static const uint8_t LOST_INFO[] = { 1, 12, 3, 5, 12, 0x03, 5, 0x32, 1, 0x50, 0, 0 };
	memcpy(code, FAULT, sizeof(FAULT));
	memcpy(code + 0x40, BELOW, sizeof(BELOW));
	memcpy(code + 0x80, BELOW_INFO, sizeof(BELOW_INFO));
	memcpy(code + 0xC0, LOST, sizeof(LOST));
	memcpy(code + 0x100, LOST_INFO, sizeof(LOST_INFO));
	static RUNTIME_FUNCTION functions[] = { { 0x40, 0x40 + sizeof(BELOW), { 0x80 } }, { 0xC0, 0xC0 + sizeof(LOST), { 0x100 } } };
	RtlAddFunctionTable(functions, 2, uint64_t(code));
	r_below = (Call)(code + 0x40);
	r_lost = (Call)(code + 0xC0);
}

// A library whose header says that it holds C# code, as the runtime's own ones do.
static Call library() {
	HMODULE module = LoadLibraryW(L"crashrecord-library.dll");
	IMAGE_NT_HEADERS64 *header = (IMAGE_NT_HEADERS64 *)((uint8_t *)module + ((IMAGE_DOS_HEADER *)module)->e_lfanew);
	DWORD old = 0;
	VirtualProtect(header, sizeof(*header), PAGE_READWRITE, &old);
	header->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_COM_DESCRIPTOR] = { 0x1000, 72 };
	VirtualProtect(header, sizeof(*header), old, &old);
	return (Call)(void *)GetProcAddress(module, "call");
}

static double now() {
	LARGE_INTEGER count, rate;
	QueryPerformanceCounter(&count);
	QueryPerformanceFrequency(&rate);
	return double(count.QuadPart) * 1e6 / double(rate.QuadPart);
}

static int records(const wchar_t *p_folder) {
	wchar_t path[1024];
	swprintf(path, 1024, L"%ls\\crash-%lu.txt", p_folder, GetCurrentProcessId());
	return GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES;
}

static DWORD WINAPI keep_faulting(void *) {
	CrashRecord::thread_enter();
	while (true) {
		fault();
	}
}

static DWORD WINAPI fault_once(void *) {
	CrashRecord::thread_enter();
	fault();
	return 0;
}

int wmain(int p_count, wchar_t **p_args) {
	if (p_count < 3) {
		return 2;
	}
	SetErrorMode(SEM_NOGPFAULTERRORBOX | SEM_FAILCRITICALERRORS);
	CrashRecord::initialize("test 1");
	CrashRecord::set_folder(p_args[1]);
	Call below, lost;
	make_code(below, lost);
	AddVectoredExceptionHandler(0, taker);
	const wchar_t *what = p_args[2];
	int n = 0;
	double start = now();
	if (!wcscmp(what, L"taken")) { // A library that takes its faults itself: no record, and the program does not stop for it.
		for (n = 0; n < 20000; n++) {
			fault();
		}
		printf("%s, %d faults, %.1f us each\n", records(p_args[1]) == 0 && taken == n ? "ok" : "FAIL", n, (now() - start) / n);
	} else if (!wcscmp(what, L"taken_below")) { // The same below C#: a few records.
		for (n = 0; n < 100; n++) {
			below(fault);
		}
		printf("%s, %d faults, %.1f us each\n", records(p_args[1]) == 1 && taken == n ? "ok" : "FAIL", n, (now() - start) / n);
	} else if (!wcscmp(what, L"taken_csharp")) { // A null reference in C# is not a crash.
		below(fault_of_csharp);
		printf("%s\n", records(p_args[1]) == 0 && taken == 1 ? "ok" : "FAIL");
	} else if (!wcscmp(what, L"taken_library")) {
		library()(fault);
		printf("%s\n", records(p_args[1]) == 1 && taken == 1 ? "ok" : "FAIL");
	} else if (!wcscmp(what, L"taken_lost")) { // The way to the callers fails: the fault stays one that is taken, and the next one does not wait.
		lost(fault);
		HANDLE thread = CreateThread(nullptr, 0, fault_once, nullptr, 0, nullptr);
		WaitForSingleObject(thread, INFINITE);
		printf("%s, %.0f ms\n", taken == 2 && now() - start < 1e6 ? "ok" : "FAIL", (now() - start) / 1000);
	} else if (!wcscmp(what, L"while_taken")) { // A crash while other threads take theirs.
		for (int i = 0; i < 4; i++) {
			CreateThread(nullptr, 0, keep_faulting, nullptr, 0, nullptr);
		}
		Sleep(200);
		*wrong = 1;
	} else if (!wcscmp(what, L"below")) {
		take = false;
		below(fault);
	}
	fflush(stdout);
	return 0;
}
