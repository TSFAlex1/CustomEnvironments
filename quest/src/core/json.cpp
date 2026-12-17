#include "core/json.hpp"

#include <charconv>
#include <cmath>
#include <cstdio>
#include <cstdlib>

namespace ce::json {

const Value* Value::find(std::string_view name) const {
    if (type != Type::Object) return nullptr;
    for (auto& m : members)
        if (m.first == name) return &m.second;
    return nullptr;
}

namespace {

struct Reader {
    std::string_view s;
    size_t i = 0;
    int maxDepth;
    std::string error;

    bool fail(const std::string& why) {
        if (!error.empty()) return false;
        int line = 1, col = 1;
        for (size_t k = 0; k < i && k < s.size(); k++) {
            if (s[k] == '\n') { line++; col = 1; } else col++;
        }
        error = why + " (line " + std::to_string(line) + ", column " + std::to_string(col) + ")";
        return false;
    }

    void skip() {
        while (i < s.size() && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
    }

    static void appendUtf8(std::string& out, uint32_t cp) {
        if (cp < 0x80) out += (char)cp;
        else if (cp < 0x800) { out += (char)(0xC0 | (cp >> 6)); out += (char)(0x80 | (cp & 0x3F)); }
        else if (cp < 0x10000) { out += (char)(0xE0 | (cp >> 12)); out += (char)(0x80 | ((cp >> 6) & 0x3F)); out += (char)(0x80 | (cp & 0x3F)); }
        else { out += (char)(0xF0 | (cp >> 18)); out += (char)(0x80 | ((cp >> 12) & 0x3F)); out += (char)(0x80 | ((cp >> 6) & 0x3F)); out += (char)(0x80 | (cp & 0x3F)); }
    }

    bool hex4(uint32_t& out) {
        if (i + 4 > s.size()) return fail("bad \\u escape");
        out = 0;
        for (int k = 0; k < 4; k++) {
            char c = s[i++];
            out <<= 4;
            if (c >= '0' && c <= '9') out |= c - '0';
            else if (c >= 'a' && c <= 'f') out |= c - 'a' + 10;
            else if (c >= 'A' && c <= 'F') out |= c - 'A' + 10;
            else return fail("bad \\u escape");
        }
        return true;
    }

    bool string(std::string& out) {
        i++;  // opening quote
        while (true) {
            if (i >= s.size()) return fail("unterminated string");
            char c = s[i++];
            if (c == '"') return true;
            if ((unsigned char)c < 0x20) { i--; return fail("control character in string"); }
            if (c != '\\') { out += c; continue; }
            if (i >= s.size()) return fail("unterminated string");
            char e = s[i++];
            switch (e) {
                case '"': out += '"'; break;
                case '\\': out += '\\'; break;
                case '/': out += '/'; break;
                case 'b': out += '\b'; break;
                case 'f': out += '\f'; break;
                case 'n': out += '\n'; break;
                case 'r': out += '\r'; break;
                case 't': out += '\t'; break;
                case 'u': {
                    uint32_t cp;
                    if (!hex4(cp)) return false;
                    if (cp >= 0xD800 && cp < 0xDC00 && i + 1 < s.size() && s[i] == '\\' && s[i + 1] == 'u') {
                        i += 2;
                        uint32_t lo;
                        if (!hex4(lo)) return false;
                        cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00);
                    }
                    appendUtf8(out, cp);
                    break;
                }
                default: i--; return fail("bad escape");
            }
        }
    }

    bool number(Value& v) {
        size_t start = i;
        if (s[i] == '-') i++;
        if (i >= s.size() || !(s[i] >= '0' && s[i] <= '9')) return fail("bad number");
        if (s[i] == '0' && i + 1 < s.size() && s[i + 1] >= '0' && s[i + 1] <= '9') return fail("bad number");
        while (i < s.size() && s[i] >= '0' && s[i] <= '9') i++;
        bool isFloat = false;
        if (i < s.size() && s[i] == '.') {
            isFloat = true; i++;
            if (i >= s.size() || !(s[i] >= '0' && s[i] <= '9')) return fail("bad number");
            while (i < s.size() && s[i] >= '0' && s[i] <= '9') i++;
        }
        if (i < s.size() && (s[i] == 'e' || s[i] == 'E')) {
            isFloat = true; i++;
            if (i < s.size() && (s[i] == '+' || s[i] == '-')) i++;
            if (i >= s.size() || !(s[i] >= '0' && s[i] <= '9')) return fail("bad number");
            while (i < s.size() && s[i] >= '0' && s[i] <= '9') i++;
        }
        std::string token(s.substr(start, i - start));
        v.number = std::strtod(token.c_str(), nullptr);
        v.type = isFloat ? Type::Float : Type::Int;
        return true;
    }

    bool value(Value& v, int depth) {
        skip();
        if (i >= s.size()) return fail("unexpected end of file");
        char c = s[i];
        if (c == '{') {
            if (depth >= maxDepth) return fail("nested too deeply");
            i++;
            v.type = Type::Object;
            skip();
            if (i < s.size() && s[i] == '}') { i++; return true; }
            while (true) {
                skip();
                if (i >= s.size() || s[i] != '"') return fail("expected a property name");
                std::string name;
                if (!string(name)) return false;
                skip();
                if (i >= s.size() || s[i] != ':') return fail("expected ':'");
                i++;
                Value member;
                if (!value(member, depth + 1)) return false;
                // A repeated name keeps the last value, like Newtonsoft.
                bool replaced = false;
                for (auto& m : v.members)
                    if (m.first == name) { m.second = std::move(member); replaced = true; break; }
                if (!replaced) v.members.emplace_back(std::move(name), std::move(member));
                skip();
                if (i < s.size() && s[i] == ',') { i++; continue; }
                if (i < s.size() && s[i] == '}') { i++; return true; }
                return fail("expected ',' or '}'");
            }
        }
        if (c == '[') {
            if (depth >= maxDepth) return fail("nested too deeply");
            i++;
            v.type = Type::Array;
            skip();
            if (i < s.size() && s[i] == ']') { i++; return true; }
            while (true) {
                Value item;
                if (!value(item, depth + 1)) return false;
                v.items.push_back(std::move(item));
                skip();
                if (i < s.size() && s[i] == ',') { i++; continue; }
                if (i < s.size() && s[i] == ']') { i++; return true; }
                return fail("expected ',' or ']'");
            }
        }
        if (c == '"') { v.type = Type::String; return string(v.text); }
        if (c == '-' || (c >= '0' && c <= '9')) return number(v);
        auto literal = [&](std::string_view word) {
            if (s.substr(i, word.size()) == word) { i += word.size(); return true; }
            return false;
        };
        if (literal("true")) { v.type = Type::Bool; v.boolean = true; return true; }
        if (literal("false")) { v.type = Type::Bool; v.boolean = false; return true; }
        if (literal("null")) { v.type = Type::Null; return true; }
        return fail(std::string("unexpected '") + c + "'");
    }
};

void writeString(std::string& out, const std::string& text) {
    out += '"';
    for (unsigned char c : text) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (c < 0x20) { char buf[8]; std::snprintf(buf, sizeof buf, "\\u%04x", c); out += buf; }
                else out += (char)c;
        }
    }
    out += '"';
}

void writeValue(std::string& out, const Value& v, bool pretty, int indent) {
    auto newline = [&](int level) {
        if (!pretty) return;
        out += '\n';
        out.append((size_t)level * 2, ' ');
    };
    switch (v.type) {
        case Type::Null: out += "null"; break;
        case Type::Bool: out += v.boolean ? "true" : "false"; break;
        case Type::Int: out += std::to_string((long long)v.number); break;
        case Type::Float: {
            char buf[40];
            std::snprintf(buf, sizeof buf, "%.9g", v.number);
            out += buf;
            break;
        }
        case Type::String: writeString(out, v.text); break;
        case Type::Array:
            out += '[';
            for (size_t k = 0; k < v.items.size(); k++) {
                if (k) out += ',';
                newline(indent + 1);
                writeValue(out, v.items[k], pretty, indent + 1);
            }
            if (!v.items.empty()) newline(indent);
            out += ']';
            break;
        case Type::Object:
            out += '{';
            for (size_t k = 0; k < v.members.size(); k++) {
                if (k) out += ',';
                newline(indent + 1);
                writeString(out, v.members[k].first);
                out += pretty ? ": " : ":";
                writeValue(out, v.members[k].second, pretty, indent + 1);
            }
            if (!v.members.empty()) newline(indent);
            out += '}';
            break;
    }
}

}  // namespace

ParseResult parse(std::string_view text, int maxDepth) {
    ParseResult r;
    Reader reader{text, 0, maxDepth, {}};
    if (text.size() >= 3 && (unsigned char)text[0] == 0xEF && (unsigned char)text[1] == 0xBB && (unsigned char)text[2] == 0xBF) reader.i = 3;
    if (!reader.value(r.value, 0)) { r.error = reader.error; return r; }
    reader.skip();
    if (reader.i < text.size()) { reader.fail("unexpected content after the JSON value"); r.error = reader.error; }
    return r;
}

std::string write(const Value& value, bool pretty) {
    std::string out;
    writeValue(out, value, pretty, 0);
    if (pretty) out += '\n';
    return out;
}

Value makeBool(bool b) { Value v; v.type = Type::Bool; v.boolean = b; return v; }
Value makeNumber(double n) { Value v; v.type = (n == std::floor(n) && std::fabs(n) < 1e15) ? Type::Int : Type::Float; v.number = n; return v; }
Value makeString(std::string s) { Value v; v.type = Type::String; v.text = std::move(s); return v; }
Value makeArray() { Value v; v.type = Type::Array; return v; }
Value makeObject() { Value v; v.type = Type::Object; return v; }
void set(Value& object, std::string name, Value value) {
    for (auto& m : object.members)
        if (m.first == name) { m.second = std::move(value); return; }
    object.members.emplace_back(std::move(name), std::move(value));
}

}  // namespace ce::json
