#include "core/values.hpp"

#include <cstdlib>
#include <cstring>

namespace ce {

bool Rgba::tryParseHex(std::string_view text, Rgba& out) {
    out = white();
    if ((text.size() != 7 && text.size() != 9) || text[0] != '#') return false;
    float parts[4] = {1, 1, 1, 1};
    auto digit = [](char c) -> int {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1;
    };
    for (size_t i = 0; i < (text.size() - 1) / 2; i++) {
        int hi = digit(text[1 + i * 2]), lo = digit(text[2 + i * 2]);
        if (hi < 0 || lo < 0) return false;
        parts[i] = (float)(hi * 16 + lo) / 255.f;
    }
    out = Rgba(parts[0], parts[1], parts[2], parts[3]);
    return true;
}

static const char* const kTokens[] = {"@color0", "@color1", "@white", "@saberA", "@saberB"};

const char* const* ColorRef::tokens(int& count) { count = 5; return kTokens; }

bool ColorRef::tryParse(std::string_view text, ColorRef& out) {
    out = ColorRef();
    if (text.empty()) return false;
    if (text[0] == '@') {
        for (auto t : kTokens)
            if (text == t) { out.token = std::string(text); return true; }
        return false;
    }
    return Rgba::tryParseHex(text, out.literal);
}

Rgba ColorRef::resolve(const Palette& p, bool boost) const {
    if (token.empty()) return literal;
    if (token == "@color0") return p.environment(0, boost);
    if (token == "@color1") return p.environment(1, boost);
    if (token == "@white") return p.environment(2, boost);
    if (token == "@saberA") return p.saberA;
    if (token == "@saberB") return p.saberB;
    return literal;
}

// Ids: 0 linear, 1 step, then 3 per family: in, out, inOut.
static const char* const kFamilies[] = {"Sine", "Quad", "Cubic", "Quart", "Expo", "Back"};
constexpr int kFamilyCount = 6;

static float easeIn(int family, float t) {
    switch (family) {
        case 0: return 1.f - (float)std::cos(t * 3.14159265358979323846 / 2);
        case 1: return t * t;
        case 2: return t * t * t;
        case 3: return t * t * t * t;
        case 4: return t <= 0.f ? 0.f : (float)std::pow(2.0, 10 * (t - 1));
        default: return t * t * (2.70158f * t - 1.70158f);
    }
}

float Ease::operator()(float t) const {
    if (id == 0) return t;
    if (id == 1) return t >= 1.f ? 1.f : 0.f;
    int family = (id - 2) / 3, kind = (id - 2) % 3;
    if (kind == 0) return easeIn(family, t);
    if (kind == 1) return 1.f - easeIn(family, 1.f - t);
    return t < 0.5f ? easeIn(family, t * 2.f) / 2.f : 1.f - easeIn(family, (1.f - t) * 2.f) / 2.f;
}

bool Ease::tryGet(std::string_view name, Ease& out) {
    if (name == "linear") { out = {0}; return true; }
    if (name == "step") { out = {1}; return true; }
    for (int f = 0; f < kFamilyCount; f++) {
        std::string family = kFamilies[f];
        if (name == "in" + family) { out = {2 + f * 3}; return true; }
        if (name == "out" + family) { out = {3 + f * 3}; return true; }
        if (name == "inOut" + family) { out = {4 + f * 3}; return true; }
    }
    return false;
}

Ease Ease::outCubic() { Ease e; tryGet("outCubic", e); return e; }

}  // namespace ce
