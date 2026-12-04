#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <cstdio>
#include <cstring>
#include "../FirstInstall.h"
#include "../FirstInstallCandidate27110683.h"

namespace {
namespace Candidate = RizFirstInstallCandidate27110683;
using ReadV7 = decltype(&RizFirstInstall_GetInfoV7);

bool ReadUnstarted(ReadV7 read, RizFirstInstallInfoV7& packet)
{
    packet.publication.common.abiVersion = 7;
    packet.publication.common.byteSize = sizeof(packet);
    return read(&packet) == 0 && packet.publication.common.phase == RizFirstInstallNever
        && packet.publication.common.unknown == 0 && packet.publication.common.writesStarted == 0;
}

bool Rejected(const Candidate::Result& result)
{
    return result.status == Candidate::Status::UnsupportedFile && !result.buildId && !result.operations
        && !result.continuations && !result.sources && !result.singleSpans;
}
}

int wmain(int count, wchar_t** paths)
{
    if (count != 5) return 2;
    const auto helper = LoadLibraryExW(paths[1], nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!helper) return 3;
    const auto address = GetProcAddress(helper, "RizFirstInstall_GetInfoV7");
    ReadV7 read{};
    static_assert(sizeof(read) == sizeof(address));
    std::memcpy(&read, &address, sizeof(read));
    if (!read || GetModuleHandleW(L"GameAssembly.dll")) return 4;
    RizFirstInstallInfoV7 before{}, after{};
    const bool unstartedBefore = ReadUnstarted(read, before);
    const auto result = Candidate::VerifyFile(paths[2]);
    const bool otherGameRejected = Rejected(Candidate::VerifyFile(paths[3]));
    const bool sameSizeRejected = Rejected(Candidate::VerifyFile(paths[4]));
    const bool unstartedAfter = ReadUnstarted(read, after);
    const bool gameModuleAbsent = GetModuleHandleW(L"GameAssembly.dll") == nullptr;
    const bool candidateVerified = result.status == Candidate::Status::VerifiedCandidate
        && result.buildId == 27110683 && result.operations == 26 && result.continuations == 3
        && result.sources == 22 && result.singleSpans == 7;
    const bool passed = candidateVerified && unstartedBefore && unstartedAfter && gameModuleAbsent
        && otherGameRejected && sameSizeRejected;
    std::printf("{\"passed\":%s,\"candidateVerified\":%s,\"candidateStatus\":%u,\"buildId\":%u,"
        "\"operations\":%u,\"singleContinuations\":%u,\"sourceSpans\":%u,\"singleSpans\":%u,"
        "\"otherGameRejected\":%s,\"sameSizeUnknownRejected\":%s,\"gameModuleAbsent\":%s,"
        "\"publicationPhaseBefore\":%u,\"publicationPhaseAfter\":%u,\"writesStarted\":%llu,"
        "\"productionReady\":%s,\"mapping\":\"SEC_IMAGE_NO_EXECUTE\"}\n",
        passed ? "true" : "false", candidateVerified ? "true" : "false", static_cast<unsigned>(result.status),
        result.buildId, result.operations, result.continuations, result.sources, result.singleSpans,
        otherGameRejected ? "true" : "false", sameSizeRejected ? "true" : "false", gameModuleAbsent ? "true" : "false",
        before.publication.common.phase, after.publication.common.phase,
        static_cast<unsigned long long>(after.publication.common.writesStarted),
        after.publication.common.phase == RizFirstInstallReady ? "true" : "false");
    return passed ? 0 : 1;
}
