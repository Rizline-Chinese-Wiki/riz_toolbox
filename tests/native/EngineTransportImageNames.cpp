// Test the production reader without loading a game or changing protections.
// Real .rdata exercises VirtualQuery. A small split image models edge cases.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include <intrin.h>
#include <cstdint>
#include <cstdio>
#include <initializer_list>
#include <cstring>

using U8 = std::uint8_t;
using U32 = std::uint32_t;
using U64 = std::uint64_t;
static HMODULE modules[5]{};
static const IMAGE_NT_HEADERS64* headers[5]{};
static U8 image[2048]{};
static constexpr U32 split = 1024;
static constexpr char text[] = "RizToolbox.Test";
static int queries = 0;
static bool realImage = false;
static DWORD secondProtection = PAGE_READONLY;
static DWORD secondState = MEM_COMMIT;
static DWORD secondType = MEM_IMAGE;
static bool foreign = false;
static bool failQuery = false;

static SIZE_T Observe(const void* at, MEMORY_BASIC_INFORMATION* info, SIZE_T size) {
    ++queries;
    if (realImage) return ::VirtualQuery(at, info, size);
    const auto delta = reinterpret_cast<U64>(at) - reinterpret_cast<U64>(image);
    if (size != sizeof(*info) || delta >= sizeof(image) || failQuery) return 0;
    const bool second = delta >= split;
    info->AllocationBase = second && foreign ? image + split : image;
    info->BaseAddress = second ? image + split : image;
    info->RegionSize = split;
    info->State = second ? secondState : MEM_COMMIT;
    info->Type = second ? secondType : MEM_IMAGE;
    info->Protect = second ? secondProtection : PAGE_READONLY;
    return sizeof(*info);
}

#define VirtualQuery Observe
#include "ImageNames.generated.h"
#undef VirtualQuery

#define CHECK(test) do { if (!(test)) { std::fprintf(stderr, "Name check at line %d failed: %s\n", __LINE__, #test); return 1; } } while (false)

int main() {
    realImage = true;
    modules[0] = GetModuleHandleW(nullptr);
    CHECK(modules[0]);
    const auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(modules[0]);
    headers[0] = reinterpret_cast<const IMAGE_NT_HEADERS64*>(Address(dos) + dos->e_lfanew);
    const auto address = Address(text) - Address(modules[0]);
    CHECK(address > 0 && address <= UINT32_MAX);
    CHECK(ImageNames(0).Matches(static_cast<U32>(address), text) && queries == 1);

    realImage = false;
    IMAGE_NT_HEADERS64 header{};
    header.OptionalHeader.SizeOfImage = sizeof(image);
    headers[0] = &header;
    modules[0] = reinterpret_cast<HMODULE>(image);
    std::memcpy(image + 40, text, sizeof(text));
    std::memcpy(image + 80, text, sizeof(text));
    queries = 0;
    ImageNames batch(0);
    CHECK(batch.Matches(40, text) && batch.Matches(80, text) && queries == 1);
    CHECK(!batch.Matches(40, "riztoolbox.test") && batch.Matches(40, "riztoolbox.test", true));
    CHECK(batch.MatchesModule(80, L"RIZTOOLBOX.TEST") && !batch.MatchesModule(80, L"R\u00efzToolbox.Test"));
    image[40] = 'X';
    CHECK(!batch.Matches(40, text) && queries == 1);
    image[40] = 'R';
    CHECK(ImageNames(0).Matches(40, text) && queries == 2);
    CHECK(!batch.Matches(0, text) && !batch.Matches(UINT32_MAX, text));
    CHECK(!ImageNames(5).Matches(40, text) && !ImageNames(1).Matches(40, text));

    constexpr U32 exact = split - static_cast<U32>(sizeof(text));
    std::memcpy(image + exact, text, sizeof(text));
    secondProtection = PAGE_NOACCESS;
    queries = 0;
    CHECK(ImageNames(0).Matches(exact, text) && queries == 1);
    // Only the NUL has crossed the boundary.
    std::memcpy(image + exact + 1, text, sizeof(text));
    queries = 0;
    ImageNames crossing(0);
    CHECK(!crossing.Matches(exact + 1, text) && queries == 2);
    secondProtection = PAGE_READONLY;
    CHECK(crossing.Matches(exact + 1, text) && queries == 4);
    CHECK(crossing.Matches(40, text) && queries == 5);
    CHECK(ImageNames(0).MatchesModule(exact + 1, L"riztoolbox.test"));
    for (DWORD protection : { PAGE_NOACCESS, PAGE_READONLY | PAGE_GUARD, PAGE_EXECUTE }) {
        secondProtection = protection;
        CHECK(!ImageNames(0).Matches(exact + 1, text));
        CHECK(!ImageNames(0).MatchesModule(exact + 1, L"riztoolbox.test"));
    }
    secondProtection = PAGE_READONLY;
    foreign = true;
    CHECK(!ImageNames(0).Matches(exact + 1, text));
    foreign = false;
    secondType = MEM_PRIVATE;
    CHECK(!ImageNames(0).Matches(exact + 1, text));
    secondType = MEM_IMAGE;
    secondState = MEM_RESERVE;
    CHECK(!ImageNames(0).Matches(exact + 1, text));
    secondState = MEM_COMMIT;
    failQuery = true;
    CHECK(!ImageNames(0).Matches(40, text));
    failQuery = false;
    header.OptionalHeader.SizeOfImage = 40 + static_cast<U32>(sizeof(text)) - 1;
    CHECK(!ImageNames(0).Matches(40, text));
    header.OptionalHeader.SizeOfImage = sizeof(image);
    char longName[513]{};
    std::memset(longName, 'a', 512);
    std::memcpy(image + 240, longName, sizeof(longName));
    CHECK(!ImageNames(0).Matches(240, longName));
    image[240 + 511] = 0;
    longName[511] = 0;
    CHECK(ImageNames(0).Matches(240, longName));
    std::puts("Image names passed: live bytes, bounded reads, split mappings and per-scan queries.");
    return 0;
}
