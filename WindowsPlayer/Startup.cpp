// Build the editor's own entry point so its GPU exports and UnityMain version stay in sync.
#define wWinMain UnityEntry
#include "Main.cpp"
#undef wWinMain
#include <dwmapi.h>

static HHOOK startupHook;

// Unity shows its window before managed startup callbacks can run.
static LRESULT CALLBACK BeforeShow(int code, WPARAM wp, LPARAM lp)
{
    if (code == HC_ACTION)
    {
        const auto& msg = *reinterpret_cast<const CWPSTRUCT*>(lp);
        if (msg.message == WM_CREATE || msg.message == WM_WINDOWPOSCHANGING)
        {
            wchar_t name[64];
            if (GetClassNameW(msg.hwnd, name, 64) && !lstrcmpW(name, L"UnityWndClass"))
            {
                BOOL hidden = TRUE;
                if (SUCCEEDED(DwmSetWindowAttribute(msg.hwnd, DWMWA_CLOAK, &hidden, sizeof(hidden))))
                {
                    UnhookWindowsHookEx(startupHook);
                    startupHook = nullptr;
                }
            }
        }
    }
    return CallNextHookEx(nullptr, code, wp, lp);
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, LPWSTR args, int show)
{
    startupHook = SetWindowsHookExW(WH_CALLWNDPROC, BeforeShow, nullptr, GetCurrentThreadId());
    return UnityEntry(instance, previous, args, show);
}
