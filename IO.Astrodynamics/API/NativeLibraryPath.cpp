/*
 Copyright (c) 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
 */

// The path of the native library as the process loaded it (#966: the read replicas of CSPICE are copies of it). Its own
// translation unit: windows.h and the CSPICE headers of Proxy.cpp cannot be included together (typedefs of both)
#include <cstring>

#if defined(_WIN32)
#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#else
#include <dlfcn.h>
#endif

// dladdr of one of the library's functions, or GetModuleHandleEx and GetModuleFileName on Windows; false when the system
// does not tell it or it does not fit
extern "C"
#if defined(_WIN32)
__declspec(dllexport)
#endif
bool NativeLibraryPathProxy(char *path, int length)
{
    if (path == nullptr || length <= 0)
    {
        return false;
    }
#if defined(_WIN32)
    HMODULE module{nullptr};
    if (!GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            reinterpret_cast<LPCSTR>(&NativeLibraryPathProxy), &module))
    {
        return false;
    }
    const DWORD written = GetModuleFileNameA(module, path, static_cast<DWORD>(length));
    return written > 0 && written < static_cast<DWORD>(length);
#else
    Dl_info info{};
    if (dladdr(reinterpret_cast<void *>(&NativeLibraryPathProxy), &info) == 0 || info.dli_fname == nullptr)
    {
        return false;
    }
    const std::size_t size = std::strlen(info.dli_fname);
    if (size + 1 > static_cast<std::size_t>(length))
    {
        return false;
    }
    std::memcpy(path, info.dli_fname, size + 1);
    return true;
#endif
}
