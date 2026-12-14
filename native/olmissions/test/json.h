// json.h - a small JSON reader for the scenario file of the harness. It reads objects, arrays,
// strings, numbers, true, false and null. Our own code, test use only.
#pragma once

#include <string>
#include <vector>

namespace harness {

struct JsonValue {
    enum class Kind { Null, Bool, Number, String, Array, Object };

    Kind                     kind = Kind::Null;
    bool                     boolean = false;
    double                   number = 0.0;
    std::string              text;      // a string
    std::vector<JsonValue>   items;     // the items of an array, or the values of an object
    std::vector<std::string> keys;      // the keys of an object, in the order of the file
    int                      line = 0;  // the line of the value in the file

    // The value of an object member, or nullptr when the object has no such key.
    const JsonValue* Find(const std::string& key) const;
};

// Reads a JSON text. On an error, returns false, and error gets the line and the reason.
bool ParseJson(const std::string& text, JsonValue& out, std::string& error);

}  // namespace harness
