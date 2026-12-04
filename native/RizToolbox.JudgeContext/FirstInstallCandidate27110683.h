#pragma once
#include <cstdint>

// Standalone read-only inspection. This API has no publication receipt.
namespace RizFirstInstallCandidate27110683 {
enum class Status : std::uint32_t {
    FileUnavailable,
    UnsupportedFile,
    MappingUnavailable,
    PeMismatch,
    ExceptionTableMismatch,
    OperationMismatch,
    ContinuationMismatch,
    SourceSpanMismatch,
    SingleSpanMismatch,
    VerifiedCandidate
};

struct Result {
    Status status{};
    std::uint32_t buildId{}, operations{}, continuations{}, sources{}, singleSpans{};
};

Result VerifyFile(const wchar_t* path);
}
