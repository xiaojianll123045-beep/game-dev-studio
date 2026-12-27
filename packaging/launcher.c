#include <windows.h>
#include <wchar.h>
int WINAPI wWinMain(HINSTANCE h, HINSTANCE prev, PWSTR args, int show) {
    static wchar_t dir[32768], exe[32768], cmd[32768];
    DWORD n = GetModuleFileNameW(NULL, dir, 32768);
    if (!n || n >= 32740) return 2;
    wchar_t *last = wcsrchr(dir, L'\\');
    if (!last) return 2;
    wcscpy(last, L"\\data");
    swprintf(exe, 32768, L"%ls\\GameTycoon.exe", dir);
    if (wcslen(exe)+wcslen(args)+4 >= 32768) return 2;
    swprintf(cmd, 32768, L"\"%ls\" %ls", exe, args);
    STARTUPINFOW si = { .cb = sizeof(si) };
    PROCESS_INFORMATION pi = {0};
    if (!CreateProcessW(exe, cmd, NULL, NULL, FALSE, 0, NULL, dir, &si, &pi)) {
        MessageBoxW(NULL, L"Cannot start data\\GameTycoon.exe", L"GameTycoon", MB_ICONERROR);
        return 1;
    }
    CloseHandle(pi.hThread);
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD result = 1;
    GetExitCodeProcess(pi.hProcess, &result);
    CloseHandle(pi.hProcess);
    return (int)result;
}