#pragma once

#include <array>
#include <cstddef>
#include <cstdint>

namespace RizFunctionTable {

struct Range {
    std::uint32_t begin, end;
    std::size_t index;
};

// Keep the original diagnostic order. Only the small, immutable set of
// expected intervals is sorted, never the live Windows function table.
template<std::size_t N>
constexpr std::array<Range, N> Ordered(std::array<Range, N> rows)
{
    for (std::size_t i = 0; i < N; ++i) {
        const Range value{rows[i].begin, rows[i].end, i};
        auto at = i;
        while (at && rows[at - 1].begin > value.begin) {
            rows[at] = rows[at - 1];
            --at;
        }
        rows[at] = value;
    }
    return rows;
}

template<std::size_t N>
constexpr bool Disjoint(const std::array<Range, N>& rows)
{
    for (std::size_t i = 0; i < N; ++i)
        if (rows[i].begin >= rows[i].end || (i && rows[i - 1].end > rows[i].begin)) return false;
    return true;
}

// Equivalent to checking (entry.BeginAddress < end && entry.EndAddress > begin)
// against every requested range. An out-of-order entry can still overlap a
// range already passed. Never stop early or accept the first of two matches.
template<class Entry, std::size_t N>
std::array<const Entry*, N> UniqueOverlaps(const Entry* entries, std::size_t count,
                                          const std::array<Range, N>& ordered)
{
    std::array<const Entry*, N> result{};
    std::array<bool, N> seen{};
    std::size_t first = 0;
    for (std::size_t i = 0; i < count; ++i) {
        const auto& functionRow = entries[i];
        const auto begin = functionRow.BeginAddress;
        if (first && begin < ordered[first - 1].end) first = 0;
        while (first < N && ordered[first].end <= begin) ++first;
        for (auto j = first; j < N && ordered[j].begin < functionRow.EndAddress; ++j) {
            const auto index = ordered[j].index;
            result[index] = seen[index] ? nullptr : &functionRow;
            seen[index] = true;
        }
    }
    return result;
}

} // namespace RizFunctionTable
