// g++ -O2 -std=c++11 -I.. tests/test_core.cpp -o /tmp/test_core && /tmp/test_core <zip> <outdir>
#include "core.hpp"
#include <cstdio>
#include <fstream>
#include <sys/stat.h>
#include <sys/types.h>
using namespace rz;
static void MkDirs(std::string p) { for (size_t i = 1; i < p.size(); i++) if (p[i] == '/') mkdir(p.substr(0, i).c_str(), 0755); mkdir(p.c_str(), 0755); }
int main(int argc, char** argv) {
    if (argc == 2 && std::string(argv[1]) == "links") {
        const char* t[] = {
            "ryzonx-player:1+launchmode:play+gameinfo:AbC123-_x+launchtime:1700000000000+placelauncherurl:https%3A%2F%2Fwww.pekora.lat%2FGame%2FPlaceLauncher.ashx%3Frequest%3DRequestGame%26placeId%3D1+browsertrackerid:12345+robloxLocale:en_us+gameLocale:en_us+channel:",
            "ryzonx-player://experiences/start?placeId=1818", "ryzonx-player:1+launchmode:app", "ryzonx-player:1+launchmode:play+gameinfo:a\" --evil+launchtime:1", "", "garbage" };
        for (auto s : t) printf("%s\n  => %s\n", s, EngineArgs(s).c_str());
        std::vector<Package> pk; printf("manifest ok=%d\n", (int)ParseManifest("v0\r\nA.zip\r\n0123456789abcdef0123456789ABCDEF\r\n10\r\n20\r\n", pk));
        printf("%zu %s %s %llu\n", pk.size(), pk[0].name.c_str(), pk[0].md5.c_str(), (unsigned long long)pk[0].unpacked);
        {bool u; printf("norm: [%s] [%s] u=%d [%s] [%s]\n", NormalizeZipName("\\families\\A.json",u).c_str(), NormalizeZipName("\\",u).c_str(), u, NormalizeZipName("a/../b",u).c_str(), (NormalizeZipName("a/../b",u),u?"unsafe":"ok"));}
        return 0;
    }
    std::ifstream f(argv[1], std::ios::binary); std::vector<uint8_t> d((std::istreambuf_iterator<char>(f)), std::istreambuf_iterator<char>());
    std::vector<ZipEntry> es; std::string err;
    if (!ZipList(d.data(), d.size(), es, err)) { printf("list: %s\n", err.c_str()); return 1; }
    int bad = 0;
    for (auto& e : es) {
        bool unsafe; std::string nm = NormalizeZipName(e.name, unsafe);
        if (unsafe) { printf("unsafe %s\n", e.name.c_str()); bad++; continue; }
        if (nm.empty()) continue;
        std::string path = std::string(argv[2]) + "/" + nm;
        if (nm.back() == '/') { MkDirs(path); continue; }
        MkDirs(path.substr(0, path.rfind('/')));
        const uint8_t* src = ZipData(d.data(), d.size(), e);
        if (!src) { printf("no data %s\n", e.name.c_str()); bad++; continue; }
        std::ofstream o(path, std::ios::binary); uint32_t crc = 0; uint64_t total = 0;
        WriteFn w = [&](const uint8_t* p, size_t n) { o.write((const char*)p, n); crc = Crc32(crc, p, n); total += n; return true; };
        int rc = 0;
        if (e.method == 0) w(src, e.csize); else if (e.method == 8) { Inflate inf(src, e.csize, w); rc = inf.Run(); } else rc = -9;
        if (rc || crc != e.crc || total != e.usize) { printf("FAIL %s rc=%d crc=%08x/%08x size=%llu/%u\n", e.name.c_str(), rc, crc, e.crc, (unsigned long long)total, e.usize); bad++; }
    }
    printf("%zu entries, %d bad\n", es.size(), bad);
    return bad != 0;
}
