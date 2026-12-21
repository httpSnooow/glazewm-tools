/*
 * Ultra-fast pure-Win32 trigger for glazewm-smart-focus.exe daemon.
 *
 * Why a ~50-line native C trigger alongside the C# daemon (conscious divergence
 * from one-shot C# helpers like scratchpad): cold/warm .NET Framework CLR startup
 * measured ~140-177ms per keypress on this machine, which feels sluggish for
 * alt+h/j/k/l navigation. Posting WM_APP+1 to the resident daemon's HWND_MESSAGE
 * window completes in <5ms, with automatic fallback to glazewm-smart-focus.exe
 * if the daemon is not running.
 */
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#define WM_SMART_FOCUS (WM_APP + 1)
#define DAEMON_WINDOW_TITLE L"GlazeWMSmartFocus_IPC_Window"

static WPARAM parse_direction(const wchar_t *arg) {
    if (!arg || !arg[0]) return 0;
    wchar_t c = arg[0];
    if (c == L'l' || c == L'L') return 1; /* left */
    if (c == L'r' || c == L'R') return 2; /* right */
    if (c == L'u' || c == L'U') return 3; /* up */
    if (c == L'd' || c == L'D') return 4; /* down */
    return 0;
}

static void launch_fallback(const wchar_t *dir_arg) {
    wchar_t exe_path[MAX_PATH];
    DWORD len = GetModuleFileNameW(NULL, exe_path, MAX_PATH);
    if (len == 0 || len >= MAX_PATH) return;

    wchar_t *last_sep = NULL;
    for (DWORD i = 0; i < len; i++) {
        if (exe_path[i] == L'\\' || exe_path[i] == L'/') {
            last_sep = &exe_path[i];
        }
    }
    if (!last_sep) return;
    *(last_sep + 1) = L'\0';

    wchar_t cmdline[MAX_PATH + 64];
    const wchar_t *daemon_name = L"glazewm-smart-focus.exe";
    int pos = 0;
    cmdline[pos++] = L'"';
    for (int i = 0; exe_path[i] && pos < MAX_PATH + 10; i++) cmdline[pos++] = exe_path[i];
    for (int i = 0; daemon_name[i] && pos < MAX_PATH + 40; i++) cmdline[pos++] = daemon_name[i];
    cmdline[pos++] = L'"';
    cmdline[pos++] = L' ';
    for (int i = 0; dir_arg[i] && pos < MAX_PATH + 60; i++) cmdline[pos++] = dir_arg[i];
    cmdline[pos] = L'\0';

    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    ZeroMemory(&si, sizeof(si));
    ZeroMemory(&pi, sizeof(pi));
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;

    if (CreateProcessW(NULL, cmdline, NULL, NULL, FALSE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi)) {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
}

static const wchar_t *direction_name(WPARAM dir) {
    switch (dir) {
        case 1: return L"left";
        case 2: return L"right";
        case 3: return L"up";
        case 4: return L"down";
        default: return NULL;
    }
}

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE hPrev, LPWSTR lpCmdLine, int nShowCmd) {
    (void)hInst;
    (void)hPrev;
    (void)nShowCmd;

    if (!lpCmdLine) return 1;
    while (*lpCmdLine == L' ' || *lpCmdLine == L'\t' || *lpCmdLine == L'"') lpCmdLine++;
    if (!*lpCmdLine) return 1;

    WPARAM dir = parse_direction(lpCmdLine);
    if (dir == 0) return 1;

    HWND hwnd = FindWindowExW(HWND_MESSAGE, NULL, NULL, DAEMON_WINDOW_TITLE);
    if (hwnd != NULL && PostMessageW(hwnd, WM_SMART_FOCUS, dir, 0)) {
        return 0;
    }

    const wchar_t *canonical = direction_name(dir);
    if (canonical) {
        launch_fallback(canonical);
    }
    return 0;
}
