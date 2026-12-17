// A small strict JSON reader, so the format code does not depend on the game's libraries.
// Numbers remember whether they were written as integers, objects keep their order.
#pragma once
#include <cstdint>
#include <memory>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

namespace ce::json {

enum class Type { Null, Bool, Int, Float, String, Array, Object };

struct Value {
    Type type = Type::Null;
    bool boolean = false;
    double number = 0;
    std::string text;
    std::vector<Value> items;
    std::vector<std::pair<std::string, Value>> members;

    bool isNumber() const { return type == Type::Int || type == Type::Float; }
    bool isString() const { return type == Type::String; }
    bool isArray() const { return type == Type::Array; }
    bool isObject() const { return type == Type::Object; }
    bool isBool() const { return type == Type::Bool; }

    /// The member with this name, or nullptr (also when this is not an object).
    const Value* find(std::string_view name) const;
};

struct ParseResult {
    Value value;
    std::string error;   // empty when it parsed
    bool ok() const { return error.empty(); }
};

/// maxDepth: arrays and objects nested deeper than this are an error.
ParseResult parse(std::string_view text, int maxDepth = 64);

/// Writes compact JSON; used for the mod's own settings file.
std::string write(const Value& value, bool pretty = false);

Value makeBool(bool b);
Value makeNumber(double n);
Value makeString(std::string s);
Value makeArray();
Value makeObject();
void set(Value& object, std::string name, Value value);

}  // namespace ce::json
