# ms2-webhost: the optional in-client page renderer (see webhost.cpp). Built against the official CEF binary distribution,
# which build.sh fetches at the pinned version (cef-pin.txt) into a work directory outside the tree:
#   cmake -S engine/webhost -B <build dir> -G Ninja -DCMAKE_BUILD_TYPE=Release -DCEF_ROOT=<extracted cef_binary_..._minimal>
# Only the host executable is shipped; libcef and its resources are installed by the player (setup-webview.sh).
cmake_minimum_required(VERSION 3.21)
project(ms2webhost C CXX)

if(NOT DEFINED CEF_ROOT OR NOT EXISTS "${CEF_ROOT}/cmake/FindCEF.cmake")
  message(FATAL_ERROR "CEF_ROOT must point at an extracted CEF binary distribution")
endif()
# the host has no window: no X11
set(CEF_TESTS_USE_X11 OFF CACHE BOOL "" FORCE)
set(CMAKE_MODULE_PATH ${CMAKE_MODULE_PATH} "${CEF_ROOT}/cmake")
find_package(CEF REQUIRED)

add_subdirectory(${CEF_LIBCEF_DLL_WRAPPER_PATH} libcef_dll_wrapper)

add_executable(ms2-webhost webhost.cpp)
SET_EXECUTABLE_TARGET_PROPERTIES(ms2-webhost)
add_dependencies(ms2-webhost libcef_dll_wrapper)
# libcef.so is found through LD_LIBRARY_PATH (the game sets it to the player's CEF install), never next to the host
target_link_libraries(ms2-webhost libcef_dll_wrapper "${CEF_BINARY_DIR_RELEASE}/libcef.so" ${CEF_STANDARD_LIBS})
