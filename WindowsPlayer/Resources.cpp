#include <windows.h>

// Preserve the generated player's icons, version information and DPI manifest.
static BOOL CALLBACK CopyLanguage(HMODULE src, LPCWSTR type, LPCWSTR name, WORD lang, LONG_PTR dst)
{
    HRSRC entry = FindResourceExW(src, type, name, lang);
    void* data = LockResource(LoadResource(src, entry));
    return data && UpdateResourceW((HANDLE)dst, type, name, lang, data, SizeofResource(src, entry));
}

static BOOL CALLBACK CopyName(HMODULE src, LPCWSTR type, LPWSTR name, LONG_PTR dst)
{
    return EnumResourceLanguagesW(src, type, name, CopyLanguage, dst);
}

static BOOL CALLBACK CopyType(HMODULE src, LPWSTR type, LONG_PTR dst)
{
    return EnumResourceNamesW(src, type, CopyName, dst);
}

int wmain(int argc, wchar_t** argv)
{
    if (argc != 3) return 1;
    HMODULE src = LoadLibraryExW(argv[1], nullptr, LOAD_LIBRARY_AS_DATAFILE);
    HANDLE dst = BeginUpdateResourceW(argv[2], TRUE);
    if (!src || !dst) return 1;
    BOOL ok = EnumResourceTypesW(src, CopyType, (LONG_PTR)dst);
    return EndUpdateResourceW(dst, !ok) && ok ? 0 : 1;
}
