// mod_order.h - the order of the mod folders. The first list in this order wins a duplicate
// nickname, so the order must not depend on the file system. OpenLancer Play must use the
// same order. The plugin and the harness both compile mod_order.cpp.
// All code in this file is our own.
#pragma once

#include <cstddef>

namespace ol {

// Compares two folder names byte by byte, with the letters a to z as A to Z. So the case of a
// letter does not change the order. Returns a value below 0, 0 or above 0, as strcmp does.
int CompareModFolders(const char* a, const char* b);

// Sorts the folder names in place with CompareModFolders.
void SortModFolders(const char** names, size_t count);

}  // namespace ol
