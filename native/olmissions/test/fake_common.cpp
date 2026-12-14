// fake_common.cpp - a stand-in Common.dll for the offline test of olmissions.dll.
//
// With this DLL the harness runs with no game files, for example in CI. It exports the
// INI_Reader and FmtStr members that olmissions.dll and the harness find with
// GetProcAddress. The two exported classes below make the compiler produce exactly the
// decorated names of the game DLL.
//
// The INI_Reader of this file reads text files only. It follows the observed behavior of
// the game DLL:
// - A line that starts with '[' is a section header. The name ends at ']'. The reader
//   removes the spaces after the name, but not the spaces before it.
// - A value line is "name = value, value, ...". The reader removes the spaces around the
//   name and around each value. A line with no '=' is a name with no values. An empty
//   value after the last comma is a value.
// - read_value also reads the value lines before the first header.
// - ';' starts a comment. Empty lines and comment lines are skipped.
// - The names of sections and values do not use case. Sections and names can repeat.
// - get_value_int reads a sign and decimal digits. It stops at the first other character.
//   A number larger than 32 bits wraps around. get_value_float reads a C floating-point
//   number.
// - get_value_string gives an empty text for an index after the last value.
// - The line number is the number of the last line that the reader read. A read_value
//   that finds the next header gives the line back, so read_header reads it again. A
//   read at the end of the file also counts one line.
// - get_state and set_state save and restore the position, the line, the header and the
//   value.
// test/data/ini_rules.ini has a case of each rule above except the state. The CTest entry
// olmissions_ini_rules and each retail entry compare its dump with test/data/ini_rules.txt.
// The data of a reader is on the heap, so the reader object is only one pointer.
// Our own code, test use only.

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#include "game_api.h"

#define FAKE_EXPORT __declspec(dllexport)

namespace {
struct ReaderData;
}

class FAKE_EXPORT INI_Reader {
public:
    struct State;

    INI_Reader();
    ~INI_Reader();
    INI_Reader(const INI_Reader&) = delete;
    INI_Reader& operator=(const INI_Reader&) = delete;

    // The harness gives false as the second argument. The fake does not use it.
    bool open(const char* path, bool);
    void close();
    void reset();
    bool read_header();
    bool is_header(const char* name);
    bool read_value();
    bool is_value(const char* name);
    const char* get_value_string(unsigned int index);
    int get_value_int(unsigned int index);
    float get_value_float(unsigned int index);
    unsigned int get_num_parameters() const;
    const char* get_header_ptr();
    const char* get_name_ptr();
    int get_line_num() const;
    void get_state(State& state) const;
    void set_state(const State& state);

private:
    ReaderData* data_;
};

// The game DLL fills its FmtStr with a list of parts. The plugin uses only the text id, so
// the fake keeps only the text id, at the offset of the game DLL.
class FAKE_EXPORT FmtStr {
public:
    FmtStr(const FmtStr&) = delete;
    FmtStr& operator=(const FmtStr&) = delete;

    void begin_mad_lib(unsigned int textId);
    void end_mad_lib();
    void destroy();

private:
    void*         parts_;        // +0x00, always null in the fake
    unsigned int  textId_;       // +0x04
    unsigned char counts_[0x10];
};

static_assert(sizeof(FmtStr) == sizeof(ol::FmtText), "FmtStr has the size of the game FmtStr");

namespace {

const size_t NoLine = static_cast<size_t>(-1);

struct ReaderData {
    std::string text;                  // the whole file
    size_t pos = 0;                    // the start of the next line
    int line = 0;                      // the number of the last line read
    size_t headerAt = NoLine;          // the start of the line of the current header
    size_t valueAt = NoLine;           // the start of the line of the current value
    std::string header;
    std::string name;
    std::vector<std::string> values;
};

enum class LineKind { Empty, Header, Value };

bool IsSpace(char c)
{
    return c == ' ' || c == '\t' || c == '\r';
}

// The text of the line that starts at 'at', without the comment and the line end.
std::string LineText(const ReaderData& data, size_t at)
{
    size_t end = data.text.find('\n', at);
    std::string line = data.text.substr(at, end == std::string::npos ? std::string::npos : end - at);
    size_t comment = line.find(';');
    if (comment != std::string::npos)
        line.resize(comment);
    return line;
}

std::string Trim(const std::string& text)
{
    size_t first = 0;
    while (first < text.size() && IsSpace(text[first]))
        ++first;
    size_t last = text.size();
    while (last > first && IsSpace(text[last - 1]))
        --last;
    return text.substr(first, last - first);
}

LineKind Kind(const ReaderData& data, size_t at)
{
    std::string line = Trim(LineText(data, at));
    if (line.empty())
        return LineKind::Empty;
    return line[0] == '[' ? LineKind::Header : LineKind::Value;
}

// Reads the next line. Returns false at the end of the file. Each call counts a line.
bool NextLine(ReaderData& data, size_t& at)
{
    ++data.line;
    if (data.pos >= data.text.size())
        return false;
    at = data.pos;
    size_t end = data.text.find('\n', at);
    data.pos = end == std::string::npos ? data.text.size() : end + 1;
    return true;
}

void ParseHeader(ReaderData& data, size_t at)
{
    std::string line = Trim(LineText(data, at));
    size_t close = line.find(']');
    std::string name = line.substr(1, close == std::string::npos ? std::string::npos : close - 1);
    size_t last = name.size();
    while (last > 0 && IsSpace(name[last - 1]))
        --last;
    data.header = name.substr(0, last);
    data.headerAt = at;
}

void ParseValue(ReaderData& data, size_t at)
{
    std::string line = LineText(data, at);
    size_t equals = line.find('=');
    data.name = Trim(line.substr(0, equals));
    data.values.clear();
    data.valueAt = at;
    if (equals == std::string::npos)
        return;
    std::string rest = Trim(line.substr(equals + 1));
    if (rest.empty())
        return;
    size_t start = 0;
    for (;;) {
        size_t comma = rest.find(',', start);
        data.values.push_back(Trim(rest.substr(start, comma == std::string::npos ? std::string::npos : comma - start)));
        if (comma == std::string::npos)
            break;
        start = comma + 1;
    }
}

void ClearPosition(ReaderData& data)
{
    data.pos = 0;
    data.line = 0;
    data.headerAt = NoLine;
    data.valueAt = NoLine;
    data.header.clear();
    data.name.clear();
    data.values.clear();
}

const char* Value(const ReaderData* data, unsigned int index)
{
    if (data == nullptr || index >= data->values.size())
        return "";
    return data->values[index].c_str();
}

}  // namespace

struct INI_Reader::State {
    size_t pos;
    int    line;
    size_t headerAt;
    size_t valueAt;
};

static_assert(sizeof(INI_Reader::State) <= sizeof(ol::ReaderState), "State fits in the ReaderState of the plugin");

INI_Reader::INI_Reader() : data_(nullptr) {}

INI_Reader::~INI_Reader()
{
    close();
}

bool INI_Reader::open(const char* path, bool)
{
    close();
    FILE* file = nullptr;
    if (path == nullptr || fopen_s(&file, path, "rb") != 0 || file == nullptr)
        return false;
    data_ = new ReaderData;
    char buffer[4096];
    size_t count;
    while ((count = fread(buffer, 1, sizeof(buffer), file)) > 0)
        data_->text.append(buffer, count);
    fclose(file);
    return true;
}

void INI_Reader::close()
{
    delete data_;
    data_ = nullptr;
}

void INI_Reader::reset()
{
    if (data_ != nullptr)
        ClearPosition(*data_);
}

bool INI_Reader::read_header()
{
    if (data_ == nullptr)
        return false;
    size_t at = 0;
    while (NextLine(*data_, at)) {
        if (Kind(*data_, at) == LineKind::Header) {
            ParseHeader(*data_, at);
            data_->valueAt = NoLine;
            data_->name.clear();
            data_->values.clear();
            return true;
        }
    }
    return false;
}

bool INI_Reader::is_header(const char* name)
{
    return data_ != nullptr && name != nullptr && _stricmp(data_->header.c_str(), name) == 0;
}

bool INI_Reader::read_value()
{
    if (data_ == nullptr)
        return false;
    for (;;) {
        size_t before = data_->pos;
        size_t at = 0;
        if (!NextLine(*data_, at))
            return false;
        LineKind kind = Kind(*data_, at);
        if (kind == LineKind::Header) {
            // Give the header line back to read_header.
            data_->pos = before;
            --data_->line;
            return false;
        }
        if (kind == LineKind::Value) {
            ParseValue(*data_, at);
            return true;
        }
    }
}

bool INI_Reader::is_value(const char* name)
{
    return data_ != nullptr && name != nullptr && _stricmp(data_->name.c_str(), name) == 0;
}

const char* INI_Reader::get_value_string(unsigned int index)
{
    return Value(data_, index);
}

int INI_Reader::get_value_int(unsigned int index)
{
    const char* text = Value(data_, index);
    bool negative = false;
    if (*text == '-' || *text == '+')
        negative = *text++ == '-';
    unsigned int value = 0;
    for (; *text >= '0' && *text <= '9'; ++text)
        value = value * 10u + static_cast<unsigned int>(*text - '0');
    return static_cast<int>(negative ? 0u - value : value);
}

float INI_Reader::get_value_float(unsigned int index)
{
    return static_cast<float>(strtod(Value(data_, index), nullptr));
}

unsigned int INI_Reader::get_num_parameters() const
{
    return data_ != nullptr ? static_cast<unsigned int>(data_->values.size()) : 0u;
}

const char* INI_Reader::get_header_ptr()
{
    return data_ != nullptr ? data_->header.c_str() : "";
}

const char* INI_Reader::get_name_ptr()
{
    return data_ != nullptr ? data_->name.c_str() : "";
}

int INI_Reader::get_line_num() const
{
    return data_ != nullptr ? data_->line : 0;
}

void INI_Reader::get_state(State& state) const
{
    state = State{0, 0, NoLine, NoLine};
    if (data_ == nullptr)
        return;
    state.pos = data_->pos;
    state.line = data_->line;
    state.headerAt = data_->headerAt;
    state.valueAt = data_->valueAt;
}

// The state holds offsets in the text of the file. The reader parses the header line and
// the value line again from these offsets.
void INI_Reader::set_state(const State& state)
{
    if (data_ == nullptr)
        return;
    ClearPosition(*data_);
    data_->pos = state.pos;
    data_->line = state.line;
    if (state.headerAt != NoLine)
        ParseHeader(*data_, state.headerAt);
    if (state.valueAt != NoLine)
        ParseValue(*data_, state.valueAt);
}

void FmtStr::begin_mad_lib(unsigned int textId)
{
    parts_ = nullptr;
    textId_ = textId;
    memset(counts_, 0, sizeof(counts_));
}

void FmtStr::end_mad_lib() {}

void FmtStr::destroy()
{
    parts_ = nullptr;
}
