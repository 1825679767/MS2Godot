// The library of windows.cpp.
extern "C" __declspec(dllexport) void call(void (*p_function)()) {
	p_function();
	asm volatile("");
}
