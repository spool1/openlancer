// heap.h - growable arrays and text copies on the heap of the process.
//
// The lists of the plugin have no fixed sizes. The plugin takes their memory from the heap
// of the process with KERNEL32 calls. No call throws: a call that cannot get memory returns
// false or nullptr and changes nothing. The plugin then goes passive.
// All code in this file is our own.
#pragma once

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstddef>
#include <cstring>
#include <type_traits>

namespace ol {

inline void* HeapGet(size_t bytes)
{
    return HeapAlloc(GetProcessHeap(), 0, bytes);
}

inline void* HeapResize(void* block, size_t bytes)
{
    return block == nullptr ? HeapGet(bytes) : HeapReAlloc(GetProcessHeap(), 0, block, bytes);
}

inline void HeapPut(void* block)
{
    if (block != nullptr)
        HeapFree(GetProcessHeap(), 0, block);
}

// A growable array. A resize moves the items as bytes, so an item must be trivially copyable.
template <class T>
class Array {
    static_assert(std::is_trivially_copyable<T>::value, "Array moves its items as bytes");

public:
    Array() = default;
    ~Array() { HeapPut(items_); }
    Array(const Array&) = delete;
    Array& operator=(const Array&) = delete;

    // Adds a copy of item at the end. Returns false when the heap has no memory.
    bool Push(const T& item)
    {
        T copy = item;   // item can be an item of this array, which the resize moves
        if (count_ == capacity_) {
            if (capacity_ > static_cast<size_t>(-1) / 2 / sizeof(T))
                return false;
            size_t capacity = capacity_ == 0 ? 8 : capacity_ * 2;
            void* items = HeapResize(items_, capacity * sizeof(T));
            if (items == nullptr)
                return false;
            items_ = static_cast<T*>(items);
            capacity_ = capacity;
        }
        items_[count_++] = copy;
        return true;
    }

    size_t Count() const { return count_; }
    T& operator[](size_t index) { return items_[index]; }
    const T& operator[](size_t index) const { return items_[index]; }

    // Removes all items. The memory stays for the next items.
    void Clear() { count_ = 0; }

private:
    T*     items_ = nullptr;
    size_t count_ = 0;
    size_t capacity_ = 0;
};

// Copies of texts. Each copy lives until Clear or the end of the pool.
class TextPool {
public:
    TextPool() = default;
    ~TextPool() { Clear(); }
    TextPool(const TextPool&) = delete;
    TextPool& operator=(const TextPool&) = delete;

    // Returns a copy of the first length characters of text, with a NUL at the end. Returns
    // nullptr when the heap has no memory.
    const char* Copy(const char* text, size_t length)
    {
        if (length == static_cast<size_t>(-1))
            return nullptr;
        char* copy = static_cast<char*>(HeapGet(length + 1));
        if (copy == nullptr)
            return nullptr;
        memcpy(copy, text, length);
        copy[length] = '\0';
        if (!texts_.Push(copy)) {
            HeapPut(copy);
            return nullptr;
        }
        return copy;
    }

    const char* Copy(const char* text) { return Copy(text, strlen(text)); }

    void Clear()
    {
        for (size_t i = 0; i < texts_.Count(); ++i)
            HeapPut(texts_[i]);
        texts_.Clear();
    }

private:
    Array<char*> texts_;
};

}  // namespace ol
