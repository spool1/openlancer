// json.cpp - the small JSON reader of the harness. json.h tells what it reads.
// Our own code, test use only.

#include "json.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>

namespace harness {

const JsonValue* JsonValue::Find(const std::string& key) const
{
    if (kind != Kind::Object)
        return nullptr;
    for (size_t i = 0; i < keys.size(); ++i) {
        if (keys[i] == key)
            return &items[i];
    }
    return nullptr;
}

namespace {

bool IsDigit(char c)
{
    return c >= '0' && c <= '9';
}

class Parser {
public:
    explicit Parser(const std::string& text) : text_(text) {}

    bool Document(JsonValue& out, std::string& error)
    {
        bool ok = Value(out);
        if (ok) {
            Skip();
            if (pos_ != text_.size())
                ok = Fail("text after the end of the value");
        }
        error = error_;
        return ok;
    }

private:
    bool Fail(const char* reason)
    {
        if (error_.empty()) {
            char buffer[160];
            snprintf(buffer, sizeof(buffer), "line %d: %s", line_, reason);
            error_ = buffer;
        }
        return false;
    }

    void Skip()
    {
        while (pos_ < text_.size()) {
            char c = text_[pos_];
            if (c == '\n')
                ++line_;
            else if (c != ' ' && c != '\t' && c != '\r')
                return;
            ++pos_;
        }
    }

    bool Word(const char* word)
    {
        size_t length = strlen(word);
        if (text_.compare(pos_, length, word) != 0)
            return false;
        pos_ += length;
        return true;
    }

    bool Value(JsonValue& out)
    {
        Skip();
        out.line = line_;
        if (pos_ >= text_.size())
            return Fail("a value is missing");
        char c = text_[pos_];
        if (c == '{')
            return Object(out);
        if (c == '[')
            return Array(out);
        if (c == '"') {
            out.kind = JsonValue::Kind::String;
            return String(out.text);
        }
        if (c == '-' || IsDigit(c))
            return Number(out);
        if (Word("true") || Word("false")) {
            out.kind = JsonValue::Kind::Bool;
            out.boolean = c == 't';
            return true;
        }
        if (Word("null")) {
            out.kind = JsonValue::Kind::Null;
            return true;
        }
        return Fail("an unexpected character");
    }

    bool Object(JsonValue& out)
    {
        out.kind = JsonValue::Kind::Object;
        ++pos_;
        Skip();
        if (pos_ < text_.size() && text_[pos_] == '}') {
            ++pos_;
            return true;
        }
        for (;;) {
            Skip();
            if (pos_ >= text_.size() || text_[pos_] != '"')
                return Fail("a key in quotes is missing");
            std::string key;
            if (!String(key))
                return false;
            if (out.Find(key) != nullptr)
                return Fail("a key repeats in one object");
            Skip();
            if (pos_ >= text_.size() || text_[pos_] != ':')
                return Fail("a ':' is missing after a key");
            ++pos_;
            out.keys.push_back(key);
            out.items.emplace_back();
            if (!Value(out.items.back()))
                return false;
            if (!Next('}'))
                return error_.empty();
        }
    }

    bool Array(JsonValue& out)
    {
        out.kind = JsonValue::Kind::Array;
        ++pos_;
        Skip();
        if (pos_ < text_.size() && text_[pos_] == ']') {
            ++pos_;
            return true;
        }
        for (;;) {
            out.items.emplace_back();
            if (!Value(out.items.back()))
                return false;
            if (!Next(']'))
                return error_.empty();
        }
    }

    // After an item: true at a ',' (one more item comes), false at the close character or an
    // error. error_ tells the two false cases apart.
    bool Next(char close)
    {
        Skip();
        if (pos_ < text_.size() && text_[pos_] == ',') {
            ++pos_;
            return true;
        }
        if (pos_ < text_.size() && text_[pos_] == close) {
            ++pos_;
            return false;
        }
        Fail(close == '}' ? "a ',' or a '}' is missing" : "a ',' or a ']' is missing");
        return false;
    }

    bool Hex4(unsigned& value)
    {
        value = 0;
        for (int i = 0; i < 4; ++i, ++pos_) {
            if (pos_ >= text_.size())
                return Fail("a \\u escape has less than 4 digits");
            char c = text_[pos_];
            unsigned digit = IsDigit(c) ? static_cast<unsigned>(c - '0')
                             : c >= 'a' && c <= 'f' ? static_cast<unsigned>(c - 'a' + 10)
                             : c >= 'A' && c <= 'F' ? static_cast<unsigned>(c - 'A' + 10)
                                                    : 16u;
            if (digit == 16u)
                return Fail("a \\u escape has a character that is not a hex digit");
            value = value * 16 + digit;
        }
        return true;
    }

    void PutUtf8(std::string& out, unsigned code)
    {
        if (code < 0x80) {
            out.push_back(static_cast<char>(code));
        } else if (code < 0x800) {
            out.push_back(static_cast<char>(0xC0 | (code >> 6)));
            out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
        } else if (code < 0x10000) {
            out.push_back(static_cast<char>(0xE0 | (code >> 12)));
            out.push_back(static_cast<char>(0x80 | ((code >> 6) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
        } else {
            out.push_back(static_cast<char>(0xF0 | (code >> 18)));
            out.push_back(static_cast<char>(0x80 | ((code >> 12) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | ((code >> 6) & 0x3F)));
            out.push_back(static_cast<char>(0x80 | (code & 0x3F)));
        }
    }

    bool String(std::string& out)
    {
        ++pos_;
        for (;;) {
            if (pos_ >= text_.size())
                return Fail("a string has no end quote");
            char c = text_[pos_++];
            if (c == '"')
                return true;
            if (static_cast<unsigned char>(c) < 0x20)
                return Fail("a string has a control character");
            if (c != '\\') {
                out.push_back(c);
                continue;
            }
            if (pos_ >= text_.size())
                return Fail("a string has no end quote");
            char escape = text_[pos_++];
            switch (escape) {
            case '"':  out.push_back('"'); break;
            case '\\': out.push_back('\\'); break;
            case '/':  out.push_back('/'); break;
            case 'b':  out.push_back('\b'); break;
            case 'f':  out.push_back('\f'); break;
            case 'n':  out.push_back('\n'); break;
            case 'r':  out.push_back('\r'); break;
            case 't':  out.push_back('\t'); break;
            case 'u': {
                unsigned code = 0;
                if (!Hex4(code))
                    return false;
                if (code >= 0xD800 && code < 0xDC00) {
                    unsigned low = 0;
                    if (!Word("\\u") || !Hex4(low) || low < 0xDC00 || low >= 0xE000)
                        return Fail("a \\u escape has a high surrogate without a low surrogate");
                    code = 0x10000 + ((code - 0xD800) << 10) + (low - 0xDC00);
                } else if (code >= 0xDC00 && code < 0xE000) {
                    return Fail("a \\u escape has a low surrogate without a high surrogate");
                }
                PutUtf8(out, code);
                break;
            }
            default:
                return Fail("a string has an unknown escape");
            }
        }
    }

    // -?(0|[1-9][0-9]*)(.[0-9]+)?([eE][+-]?[0-9]+)?
    bool Number(JsonValue& out)
    {
        size_t start = pos_;
        if (text_[pos_] == '-')
            ++pos_;
        if (pos_ >= text_.size() || !IsDigit(text_[pos_]))
            return Fail("a number has no digit");
        if (text_[pos_] == '0')
            ++pos_;
        else
            while (pos_ < text_.size() && IsDigit(text_[pos_]))
                ++pos_;
        if (pos_ < text_.size() && text_[pos_] == '.') {
            ++pos_;
            if (pos_ >= text_.size() || !IsDigit(text_[pos_]))
                return Fail("a number has no digit after the '.'");
            while (pos_ < text_.size() && IsDigit(text_[pos_]))
                ++pos_;
        }
        if (pos_ < text_.size() && (text_[pos_] == 'e' || text_[pos_] == 'E')) {
            ++pos_;
            if (pos_ < text_.size() && (text_[pos_] == '+' || text_[pos_] == '-'))
                ++pos_;
            if (pos_ >= text_.size() || !IsDigit(text_[pos_]))
                return Fail("a number has no digit in its exponent");
            while (pos_ < text_.size() && IsDigit(text_[pos_]))
                ++pos_;
        }
        out.kind = JsonValue::Kind::Number;
        out.number = strtod(text_.substr(start, pos_ - start).c_str(), nullptr);
        return true;
    }

    const std::string& text_;
    size_t             pos_ = 0;
    int                line_ = 1;
    std::string        error_;
};

}  // namespace

bool ParseJson(const std::string& text, JsonValue& out, std::string& error)
{
    out = JsonValue();
    Parser parser(text);
    return parser.Document(out, error);
}

}  // namespace harness
