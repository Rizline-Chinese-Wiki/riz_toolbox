#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <bcrypt.h>
#include <cstring>
#include <iterator>
#include "FirstInstallCandidate27110683.h"
#include "FirstInstallCandidate27110683.Table.h"

namespace RizFirstInstallCandidate27110683 {
namespace {
struct Handle {
    HANDLE value;
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
};

struct View {
    const unsigned char* bytes;
    ~View() { if (bytes) UnmapViewOfFile(bytes); }
};

bool MatchesSha256(const unsigned char* bytes, std::uint32_t length, const char* expected)
{
    if (!bytes) return false;
    unsigned char digest[32]{};
    if (BCryptHash(BCRYPT_SHA256_ALG_HANDLE, nullptr, 0, const_cast<PUCHAR>(bytes), length,
        digest, sizeof(digest)) < 0) return false;
    constexpr char hex[] = "0123456789abcdef";
    for (std::size_t i = 0; i < sizeof(digest); ++i)
        if (expected[i * 2] != hex[digest[i] >> 4] || expected[i * 2 + 1] != hex[digest[i] & 15]) return false;
    return true;
}

const unsigned char* ReadOnlyRange(const unsigned char* base, std::uint32_t rva, std::uint32_t size)
{
    if (!size || rva >= Table::ImageSize || size > Table::ImageSize - rva) return nullptr;
    const auto first = reinterpret_cast<std::uintptr_t>(base) + rva;
    const auto end = first + size;
    auto current = first;
    while (current < end) {
        MEMORY_BASIC_INFORMATION page{};
        if (VirtualQuery(reinterpret_cast<const void*>(current), &page, sizeof(page)) != sizeof(page)
            || page.AllocationBase != base || page.Type != MEM_IMAGE || page.State != MEM_COMMIT
            || page.Protect != PAGE_READONLY) return nullptr;
        const auto next = reinterpret_cast<std::uintptr_t>(page.BaseAddress) + page.RegionSize;
        if (next <= current) return nullptr;
        current = next;
    }
    return reinterpret_cast<const unsigned char*>(first);
}

template<class T> bool Read(const unsigned char* base, std::uint32_t rva, T& out)
{
    const auto* bytes = ReadOnlyRange(base, rva, sizeof(T));
    if (!bytes) return false;
    std::memcpy(&out, bytes, sizeof(T));
    return true;
}

bool ReadExceptionDirectory(const unsigned char* base, IMAGE_DATA_DIRECTORY& directory)
{
    IMAGE_DOS_HEADER dos{};
    IMAGE_NT_HEADERS64 pe{};
    if (!Read(base, 0, dos) || dos.e_magic != IMAGE_DOS_SIGNATURE || dos.e_lfanew <= 0
        || !Read(base, static_cast<std::uint32_t>(dos.e_lfanew), pe)
        || pe.Signature != IMAGE_NT_SIGNATURE || pe.FileHeader.Machine != IMAGE_FILE_MACHINE_AMD64
        || pe.FileHeader.TimeDateStamp != Table::TimeDateStamp
        || pe.FileHeader.SizeOfOptionalHeader != sizeof(IMAGE_OPTIONAL_HEADER64)
        || pe.OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR64_MAGIC
        || pe.OptionalHeader.SizeOfImage != Table::ImageSize
        || pe.OptionalHeader.NumberOfRvaAndSizes <= IMAGE_DIRECTORY_ENTRY_EXCEPTION) return false;
    directory = pe.OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_EXCEPTION];
    return true;
}

bool FindRuntimeFunction(const unsigned char* pdata, std::size_t count, const Table::Function& expected)
{
    std::size_t low = 0, high = count;
    while (low < high) {
        const auto index = low + (high - low) / 2;
        RUNTIME_FUNCTION function{};
        std::memcpy(&function, pdata + index * sizeof(function), sizeof(function));
        if (function.BeginAddress < expected.begin) low = index + 1;
        else if (function.BeginAddress > expected.begin) high = index;
        else return function.EndAddress == expected.end && function.UnwindData == expected.unwind;
    }
    return false;
}

bool CheckFunction(const unsigned char* image, const unsigned char* pdata, std::size_t count,
    const Table::Function& function)
{
    if (function.begin >= function.end || !FindRuntimeFunction(pdata, count, function)) return false;
    const auto length = function.end - function.begin;
    return MatchesSha256(ReadOnlyRange(image, function.begin, length), length, function.bodySha256)
        && MatchesSha256(ReadOnlyRange(image, function.unwind, function.unwindBytes),
            function.unwindBytes, function.unwindSha256);
}

bool CheckChain(const unsigned char* image, const Table::Function& function, const Table::Function& parent)
{
    constexpr std::uint32_t chainInfoSize = sizeof(RUNTIME_FUNCTION);
    const auto* header = ReadOnlyRange(image, function.unwind, function.unwindBytes);
    if (!header || function.unwindBytes < 4 + chainInfoSize || header[0] != 0x21) return false;
    const auto offset = (4u + 2u * header[2] + 3u) & ~3u;
    if (offset + chainInfoSize != function.unwindBytes) return false;
    RUNTIME_FUNCTION chain{};
    std::memcpy(&chain, header + offset, sizeof(chain));
    return chain.BeginAddress == parent.begin && chain.EndAddress == parent.end && chain.UnwindData == parent.unwind;
}

bool CheckSpan(const unsigned char* image, const Table::Span& span, const Table::Function& containingFunction)
{
    if (span.begin >= span.end || span.begin < containingFunction.begin || span.end > containingFunction.end)
        return false;
    const auto length = span.end - span.begin;
    return MatchesSha256(ReadOnlyRange(image, span.begin, length), length, span.sha256);
}

Result VerifyImage(const unsigned char* image, Result result)
{
    IMAGE_DATA_DIRECTORY directory{};
    result.status = Status::PeMismatch;
    if (!ReadExceptionDirectory(image, directory)) return result;
    result.status = Status::ExceptionTableMismatch;
    if (directory.VirtualAddress != Table::PdataRva || directory.Size != Table::PdataSize
        || directory.Size % sizeof(RUNTIME_FUNCTION) != 0) return result;
    const auto* pdata = ReadOnlyRange(image, directory.VirtualAddress, directory.Size);
    if (!MatchesSha256(pdata, directory.Size, Table::PdataSha256)) return result;
    const auto functionCount = directory.Size / sizeof(RUNTIME_FUNCTION);
    result.status = Status::OperationMismatch;
    for (const auto& function : Table::Operations) {
        if (!CheckFunction(image, pdata, functionCount, function)) return result;
        ++result.operations;
    }
    result.status = Status::ContinuationMismatch;
    const auto& parent = Table::Operations[25];
    auto cursor = parent.end;
    for (const auto& function : Table::Continuations) {
        if (cursor != function.begin || !CheckFunction(image, pdata, functionCount, function)
            || !CheckChain(image, function, parent)) return result;
        cursor = function.end;
        ++result.continuations;
    }
    result.status = Status::SourceSpanMismatch;
    for (const auto& span : Table::Sources) {
        if (span.owner >= std::size(Table::Operations) || !CheckSpan(image, span, Table::Operations[span.owner]))
            return result;
        ++result.sources;
    }
    result.status = Status::SingleSpanMismatch;
    for (const auto& span : Table::SingleSpans) {
        if (span.owner != 25 || !CheckSpan(image, span, Table::Continuations[0])) return result;
        ++result.singleSpans;
    }
    result.status = Status::VerifiedCandidate;
    return result;
}
}

Result VerifyFile(const wchar_t* path)
{
    Result result{};
    const Handle file{CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr)};
    LARGE_INTEGER size{};
    if (file.value == INVALID_HANDLE_VALUE || !GetFileSizeEx(file.value, &size)) return result;
    result.status = Status::UnsupportedFile;
    if (size.QuadPart != Table::FileSize) return result;
    // Both views are derived from this one read-only handle. Only the raw view
    // selects the candidate by full file digest. The other gives PE RVA layout.
    result.status = Status::MappingUnavailable;
    const Handle rawSection{CreateFileMappingW(file.value, nullptr, PAGE_READONLY, 0, 0, nullptr)};
    const View raw{static_cast<const unsigned char*>(MapViewOfFile(rawSection.value, FILE_MAP_READ, 0, 0, 0))};
    if (!raw.bytes) return result;
    if (!MatchesSha256(raw.bytes, Table::FileSize, Table::FileSha256)) {
        result.status = Status::UnsupportedFile;
        return result;
    }
    result.buildId = Table::BuildId;
    const Handle imageSection{CreateFileMappingW(file.value, nullptr, PAGE_READONLY | SEC_IMAGE_NO_EXECUTE, 0, 0, nullptr)};
    const View mapped{static_cast<const unsigned char*>(MapViewOfFile(imageSection.value, FILE_MAP_READ, 0, 0, 0))};
    return mapped.bytes ? VerifyImage(mapped.bytes, result) : result;
}
}
