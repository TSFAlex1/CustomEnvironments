// Event targets. A selector is a list of terms separated by commas; an object is matched when any
// positive term matches it and no "!" term does. A term is atoms joined with "+" (all must match).
//
//   *            every object            #glow          tagged "glow"        type:box   every box
//   pillar       the object "pillar"     pillar[3]      repeat index 3       pillar[2-5] / pillar[4-]
//   pillar[even] / pillar[odd]           #glow+#left    tagged both          #glow,!pillar[0]
#pragma once
#include <memory>
#include <set>
#include <string>
#include <vector>

#include "core/scene.hpp"

namespace ce {

class Selector {
public:
    /// Returns null and sets error when the text is not a valid selector.
    static std::unique_ptr<Selector> parse(const std::string& text, std::string& error);

    bool matches(const SceneNode& node) const;

    /// Ids and tags that a term names, so the validator can warn about typos.
    std::vector<std::string> unknown(const std::set<std::string>& ids, const std::set<std::string>& tags) const;

private:
    enum class AtomKind { All, Tag, Id, Type };
    struct Atom {
        AtomKind kind = AtomKind::All;
        std::string name;
        ShapeType type = ShapeType::Group;
        int from = 0, to = -1;          // repeat index range, to = -1 for open ended
        int step = 1;                   // 2 with parity (0 = even, 1 = odd)
        int parity = 0;
        bool indexed = false;
    };
    struct Term { bool negate = false; std::vector<Atom> atoms; };
    std::vector<Term> terms_;

    static bool parseAtom(const std::string& text, Atom& atom, std::string& error);
    static bool matchesAtom(const Atom& a, const SceneNode& n);
};

}  // namespace ce
