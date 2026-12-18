#pragma once

#include "../OperationFunctionRows.h"

namespace {
void CheckOperationFunctionRows()
{
    using namespace RizFunctionTable;
    struct Entry { std::uint32_t BeginAddress, EndAddress; };
    constexpr auto ranges = Ordered(std::array<Range, 4>{{
        {30, 40, 0}, {10, 20, 0}, {20, 30, 0}, {55, 60, 0}
    }});
    static_assert(Disjoint(ranges) && ranges[0].index == 1 && ranges[2].index == 0);
    static_assert(!Disjoint(Ordered(std::array<Range, 2>{{{10, 13, 0}, {12, 21, 0}}})));

    // Compare with the scalar scan, including an unordered suffix, copies,
    // gaps, reversed rows and a range that overlaps multiple declarations.
    Entry table[]{{0, 10}, {10, 20}, {20, 30}, {30, 40}, {55, 60}, {60, 99},
                  {20, 30}, {20, 30}, {14, 12}, {29, 56}};
    for (std::size_t n = 0; n <= sizeof(table) / sizeof(table[0]); ++n) {
        const auto actual = UniqueOverlaps(table, n, ranges);
        for (const auto& target : ranges) {
            const Entry* match = nullptr;
            unsigned hits = 0;
            for (std::size_t i = 0; i < n; ++i)
                if (table[i].BeginAddress < target.end && table[i].EndAddress > target.begin) {
                    match = &table[i]; ++hits;
                }
            CHECK(actual[target.index] == (hits == 1 ? match : nullptr));
        }
    }
}
} // namespace
