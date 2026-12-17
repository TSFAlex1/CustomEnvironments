// Engine-independent value types; the C++ twin of Values.cs. Nothing here may include Unity or game headers.
#pragma once
#include <algorithm>
#include <cmath>
#include <optional>
#include <string>
#include <string_view>

namespace ce {

struct Vec3 {
    float x = 0, y = 0, z = 0;
    constexpr Vec3() = default;
    constexpr Vec3(float x_, float y_, float z_) : x(x_), y(y_), z(z_) {}
    static constexpr Vec3 one() { return {1, 1, 1}; }
    Vec3 operator+(const Vec3& o) const { return {x + o.x, y + o.y, z + o.z}; }
    Vec3 operator-(const Vec3& o) const { return {x - o.x, y - o.y, z - o.z}; }
    Vec3 operator*(float s) const { return {x * s, y * s, z * s}; }
    Vec3& operator+=(const Vec3& o) { x += o.x; y += o.y; z += o.z; return *this; }
    static Vec3 scale(const Vec3& a, const Vec3& b) { return {a.x * b.x, a.y * b.y, a.z * b.z}; }
    static Vec3 lerp(const Vec3& a, const Vec3& b, float t) { return a + (b - a) * t; }
};

struct Rgba {
    float r = 0, g = 0, b = 0, a = 1;
    constexpr Rgba() = default;
    constexpr Rgba(float r_, float g_, float b_, float a_ = 1.f) : r(r_), g(g_), b(b_), a(a_) {}
    static Rgba black() { return {0, 0, 0, 1}; }
    static Rgba white() { return {1, 1, 1, 1}; }
    static Rgba lerp(const Rgba& x, const Rgba& y, float t) {
        return {x.r + (y.r - x.r) * t, x.g + (y.g - x.g) * t, x.b + (y.b - x.b) * t, x.a + (y.a - x.a) * t};
    }
    /// #RGB is not accepted on purpose: only #RRGGBB and #RRGGBBAA.
    static bool tryParseHex(std::string_view text, Rgba& out);
};

struct Palette {
    Rgba color0{0.85f, 0.085f, 0.085f}, color1{0.19f, 0.675f, 1.f}, white{1.f, 1.f, 1.f};
    Rgba color0Boost{0.85f, 0.085f, 0.085f}, color1Boost{0.19f, 0.675f, 1.f}, whiteBoost{1.f, 1.f, 1.f};
    Rgba saberA{0.78f, 0.08f, 0.08f}, saberB{0.16f, 0.56f, 0.82f};

    /// type: 0 = colour 0, 1 = colour 1, 2 = white (the game's EnvironmentColorType).
    const Rgba& environment(int type, bool boost) const {
        switch (type) {
            case 1: return boost ? color1Boost : color1;
            case 2: return boost ? whiteBoost : white;
            default: return boost ? color0Boost : color0;
        }
    }
};

/// A literal colour or a reference into the palette ("@color0", "@saberA", ...).
struct ColorRef {
    std::string token;   // empty for a literal
    Rgba literal;

    static ColorRef fromRgba(const Rgba& c) { ColorRef r; r.literal = c; return r; }
    static ColorRef fromToken(std::string t) { ColorRef r; r.token = std::move(t); return r; }
    static bool tryParse(std::string_view text, ColorRef& out);
    static const char* const* tokens(int& count);
    Rgba resolve(const Palette& p, bool boost) const;
};

/// Easing by id so values stay copyable. Names are the same as in the format ("outCubic", "inOutSine", ...).
struct Ease {
    int id = 0;   // 0 = linear
    float operator()(float t) const;
    static bool tryGet(std::string_view name, Ease& out);
    static Ease linear() { return {0}; }
    static Ease outCubic();
};

}  // namespace ce
