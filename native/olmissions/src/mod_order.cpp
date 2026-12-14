// mod_order.cpp - the order of the mod folders. mod_order.h tells the rule.
// All code in this file is our own.

#include <cstdlib>

#include "mod_order.h"

namespace ol {
namespace {

int __cdecl CompareEntries(const void* a, const void* b)
{
    return CompareModFolders(*static_cast<const char* const*>(a), *static_cast<const char* const*>(b));
}

}  // namespace

int CompareModFolders(const char* a, const char* b)
{
    for (;; ++a, ++b) {
        unsigned char x = static_cast<unsigned char>(*a);
        unsigned char y = static_cast<unsigned char>(*b);
        if (x >= 'a' && x <= 'z')
            x = static_cast<unsigned char>(x - 'a' + 'A');
        if (y >= 'a' && y <= 'z')
            y = static_cast<unsigned char>(y - 'a' + 'A');
        if (x != y)
            return x < y ? -1 : 1;
        if (x == '\0')
            return 0;
    }
}

void SortModFolders(const char** names, size_t count)
{
    qsort(names, count, sizeof(names[0]), CompareEntries);
}

}  // namespace ol
