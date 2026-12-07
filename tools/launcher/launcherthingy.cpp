#include <Windows.h>
#include <iostream>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>
#include <TlHelp32.h>
#include <Psapi.h>
#include <comdef.h>
#include <sstream>
#include <shlobj.h>
#include <thread>
#ifdef small // a windows.h macro under MSVC and clang-cl; used as a variable name below
#undef small
#endif
#include "installer/core.hpp"

int ReplaceAllStringsInMemory(DWORD pid, const char* search, const char* replace, bool forceReplace = false) {
    HANDLE hProcess = OpenProcess(PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION, FALSE, pid);
    if (!hProcess) {
        std::cerr << "Failed to open process.\n";
        return 0;
    }

    SIZE_T bytesRead, bytesWritten;
    SYSTEM_INFO sysInfo;
    GetSystemInfo(&sysInfo);

    MEMORY_BASIC_INFORMATION mbi;
    BYTE* addr = (BYTE*)sysInfo.lpMinimumApplicationAddress;
    SIZE_T searchLen = strlen(search);
    SIZE_T replaceLen = strlen(replace);
    int count = 0;

    while (addr < sysInfo.lpMaximumApplicationAddress) {
        if (VirtualQueryEx(hProcess, addr, &mbi, sizeof(mbi)) != sizeof(mbi) || !mbi.RegionSize) break; // the process is gone
        if (mbi.State == MEM_COMMIT && mbi.Protect != PAGE_NOACCESS && !(mbi.Protect & PAGE_GUARD)) {
            std::vector<BYTE> buffer(mbi.RegionSize);
            if (ReadProcessMemory(hProcess, addr, buffer.data(), mbi.RegionSize, &bytesRead)) {
                for (SIZE_T i = 0; i + searchLen <= bytesRead; i++) {
                    if (memcmp(&buffer[i], search, searchLen) == 0) {
                        if (forceReplace) {
                            WriteProcessMemory(hProcess, addr + i, replace, replaceLen, &bytesWritten);
                        }
                        if (replaceLen < searchLen) {
                            SIZE_T paddingSize = searchLen - replaceLen;
                            std::vector<BYTE> nullBytes(paddingSize, 0);
                            if (forceReplace) {
                                WriteProcessMemory(hProcess, addr + i + replaceLen, nullBytes.data(), paddingSize, &bytesWritten);
                            }
                        }
                        count++;
                    }
                }
            }
        }
        addr += mbi.RegionSize;
    }

    CloseHandle(hProcess);
    return count;
}

bool SuspendProcess(DWORD pid) {
    HANDLE hSnapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    if (hSnapshot == INVALID_HANDLE_VALUE) return false;

    THREADENTRY32 te32;
    te32.dwSize = sizeof(THREADENTRY32);

    if (Thread32First(hSnapshot, &te32)) {
        do {
            if (te32.th32OwnerProcessID == pid) {
                HANDLE hThread = OpenThread(THREAD_SUSPEND_RESUME, FALSE, te32.th32ThreadID);
                if (hThread) {
                    SuspendThread(hThread);
                    CloseHandle(hThread);
                }
            }
        } while (Thread32Next(hSnapshot, &te32));
    }

    CloseHandle(hSnapshot);
    return true;
}

bool ResumeProcess(DWORD pid) {
    HANDLE hSnapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    if (hSnapshot == INVALID_HANDLE_VALUE) return false;

    THREADENTRY32 te32;
    te32.dwSize = sizeof(THREADENTRY32);

    if (Thread32First(hSnapshot, &te32)) {
        do {
            if (te32.th32OwnerProcessID == pid) {
                HANDLE hThread = OpenThread(THREAD_SUSPEND_RESUME, FALSE, te32.th32ThreadID);
                if (hThread) {
                    ResumeThread(hThread);
                    CloseHandle(hThread);
                }
            }
        } while (Thread32Next(hSnapshot, &te32));
    }

    CloseHandle(hSnapshot);
    return true;
}

void ReplaceUntilThreshold(DWORD pid, const char* search, const char* replace, int threshold = 9) {
    HANDLE alive = OpenProcess(SYNCHRONIZE, FALSE, pid);
    while (alive && WaitForSingleObject(alive, 0) == WAIT_TIMEOUT) { // stops if the player closes meanwhile
        if (!SuspendProcess(pid)) {
            return;
        }
        ResumeProcess(pid);
        std::this_thread::sleep_for(std::chrono::milliseconds(400));
        if (!SuspendProcess(pid)) {
            return;
        }

        int replacedCount = ReplaceAllStringsInMemory(pid, search, replace);

        if (replacedCount >= threshold) {
            ReplaceAllStringsInMemory(pid, search, replace, true);
            ReplaceAllStringsInMemory(pid, "ROBLOX_singletonMutex", "ROBLOS_singletonMutex", true);
            ReplaceAllStringsInMemory(pid, "ROBLOX_singletonEvent", "ROBLOS_singletonEvent", true);
            std::cout << "Client success.\n";
            break;
        }
        ResumeProcess(pid); // not there yet: undo this pass's suspend, or the player stays frozen
    }
    ResumeProcess(pid);
    if (alive) CloseHandle(alive);
}

// The place a website Play link (ryzonx-player:...) asks for; empty when there is none.
// Only digits are taken from the link, so nothing else of it reaches the command line.
std::string PlaceFromLink(const std::string& link) {
    for (const char* key : { "placeId%3D", "placeId=" }) {
        size_t at = link.find(key);
        if (at == std::string::npos) continue;
        at += strlen(key);
        size_t end = at;
        while (end < link.size() && end - at < 18 && link[end] >= '0' && link[end] <= '9') end++;
        if (end > at) return link.substr(at, end - at);
    }
    return "";
}

// A website Play link carries a one-time sign-in ticket (gameinfo) and the join address. With both, the engine signs the
// player in and joins directly. The join address must be this site's; other domains the site answers on are rewritten to the
// client's, where the sign-in cookie lives. Returns "" for any other link.
std::string SignedInJoinArgs(const std::string& link) {
    std::string args = rz::EngineArgs(link);
    if (args.rfind("--play -t ", 0) != 0) return "";
    size_t plain = args.find(" -j \"http://");
    if (plain != std::string::npos) args.insert(plain + 9, "s");
    size_t j = args.find(" -j \"https://");
    if (j == std::string::npos) return "";
    size_t host = j + 13, end = args.find_first_of("/?\"", host);
    if (end == std::string::npos || args[end] != '/') return "";
    std::string name = args.substr(host, end - host);
    // the website's pages are set up for roblox.com, so that is what its Play links name; every one is sent to the client's own domain
    for (const char* domain : { "pekora.lat", "ryzon.wtf", "roblox.com" }) {
        size_t n = strlen(domain);
        if (name.size() < n || name.compare(name.size() - n, n, domain) != 0) continue;
        if (name.size() > n && name[name.size() - n - 1] != '.') continue;
        args.replace(host + name.size() - n, n, "pekora.lat");
        return "--play -a https://www.pekora.lat/Login/Negotiate.ashx" + args.substr(6);
    }
    return "";
}

DWORD LaunchRobloxSuspended(const std::string& placeId, const std::string& joinArgs) {
    STARTUPINFOA si = { sizeof(si) };
    PROCESS_INFORMATION pi;

    char exeDir[MAX_PATH];
    GetModuleFileNameA(NULL, exeDir, MAX_PATH);
    char* lastSlash = strrchr(exeDir, '\\');
    if (lastSlash) *(lastSlash + 1) = '\0';

    std::string exePath = std::string(exeDir) + "RobloxPlayerBeta.exe";
    // without a place the player opens its app (home screen)
    std::string commandLine = "\"" + exePath + "\"" + (!joinArgs.empty() ? " " + joinArgs : placeId.empty() ? std::string(" --app")
        : " -play -a \"roblox://experiences/start?placeId=" + placeId + "\"");

    if (!CreateProcessA(NULL, const_cast<char*>(commandLine.c_str()),
        NULL, NULL, FALSE, CREATE_SUSPENDED, NULL, exeDir, &si, &pi)) {
        std::cerr << "Failed to start RobloxPlayerBeta.exe\n";
        return 0;
    }

    CloseHandle(pi.hThread);
    return pi.dwProcessId;
}

// Puts this site's icon (resource 1 of the launcher) on the player's windows. The icon belongs to this process, so the
// launcher stays running until the player closes.
BOOL CALLBACK BrandWindow(HWND window, LPARAM pid) {
    DWORD owner = 0;
    GetWindowThreadProcessId(window, &owner);
    if (owner != static_cast<DWORD>(pid) || !IsWindowVisible(window)) return TRUE;
    static HICON big = (HICON)LoadImageA(GetModuleHandleA(NULL), MAKEINTRESOURCEA(1), IMAGE_ICON,
        GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON), 0);
    static HICON small = (HICON)LoadImageA(GetModuleHandleA(NULL), MAKEINTRESOURCEA(1), IMAGE_ICON,
        GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), 0);
    DWORD_PTR ignored;
    SendMessageTimeoutA(window, WM_SETICON, ICON_BIG, (LPARAM)big, SMTO_ABORTIFHUNG, 200, &ignored);
    SendMessageTimeoutA(window, WM_SETICON, ICON_SMALL, (LPARAM)small, SMTO_ABORTIFHUNG, 200, &ignored);
    return TRUE;
}

void BrandUntilExit(DWORD pid) {
    HANDLE process = OpenProcess(SYNCHRONIZE, FALSE, pid);
    if (!process) return;
    while (WaitForSingleObject(process, 1000) == WAIT_TIMEOUT)
        EnumWindows(BrandWindow, static_cast<LPARAM>(pid));
    CloseHandle(process);
}

// The in-game settings menu cannot change the performance stats or the MicroProfiler (the server's CoreGui may not),
// so one that was left on stays on. Both are switched off in the player's saved settings before each start; nothing
// else there is touched.
void OverlaysOff() {
    char local[MAX_PATH];
    if (!GetEnvironmentVariableA("LOCALAPPDATA", local, MAX_PATH)) return;
    std::string path = std::string(local) + "\\Roblox\\GlobalBasicSettings_13.xml";
    std::ifstream in(path, std::ios::binary);
    if (!in) return;
    std::string text((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
    in.close();
    bool changed = false;
    for (const char* name : { "PerformanceStatsVisible", "OnScreenProfilerEnabled" }) {
        const std::string tag = std::string("<bool name=\"") + name + "\">";
        size_t at = text.find(tag + "true</bool>");
        if (at == std::string::npos) continue;
        text.replace(at + tag.size(), 4, "false");
        changed = true;
    }
    if (!changed) return;
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    out << text;
}

int main(int argc, char** argv) {
    std::string link = argc > 1 ? argv[1] : "";
    std::string placeId = PlaceFromLink(link), joinArgs = SignedInJoinArgs(link);
    if (!joinArgs.empty()) std::cout << "Joining from a website Play link" << std::endl;
    else if (placeId.empty()) std::cout << "Opening the app" << std::endl;
    else std::cout << "Joining place " << placeId << std::endl;
    OverlaysOff();
    DWORD pid = LaunchRobloxSuspended(placeId, joinArgs);
    if (pid == 0) return 0;

    printf("Process launched suspended, patching memory...\n");

    ReplaceAllStringsInMemory(pid, "roblox.com", "pekora.lat", true);
    ReplaceAllStringsInMemory(pid, "ROBLOX_singletonMutex", "ROBLOS_singletonMutex", true);
    ReplaceAllStringsInMemory(pid, "ROBLOX_singletonEvent", "ROBLOS_singletonEvent", true);

    printf("Initial patch done, resuming and watching for more...\n");

    ResumeProcess(pid);

    ReplaceUntilThreshold(pid, "roblox.com", "pekora.lat");

    FreeConsole(); // nothing more to show
    BrandUntilExit(pid);

    return 0;
}