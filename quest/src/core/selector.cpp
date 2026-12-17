#include "core/selector.hpp"

#include <cctype>

namespace ce {

static std::string trim(const std::string& s) {
    size_t a = 0, b = s.size();
    while (a < b && std::isspace((unsigned char)s[a])) a++;
    while (b > a && std::isspace((unsigned char)s[b - 1])) b--;
    return s.substr(a, b - a);
}

static std::vector<std::string> splitTop(const std::string& text, char separator) {
    std::vector<std::string> parts;
    int depth = 0;
    size_t start = 0;
    for (size_t i = 0; i < text.size(); i++) {
        if (text[i] == '[') depth++;
        else if (text[i] == ']') depth--;
        else if (text[i] == separator && depth == 0) { parts.push_back(text.substr(start, i - start)); start = i + 1; }
    }
    parts.push_back(text.substr(start));
    return parts;
}

static bool digitsOnly(const std::string& s, int& out) {
    if (s.empty() || s.size() > 9) return false;
    for (char c : s) if (!std::isdigit((unsigned char)c)) return false;
    out = std::stoi(s);
    return true;
}

bool Selector::parseAtom(const std::string& text, Atom& atom, std::string& error) {
    atom = Atom();
    atom.step = 1;
    atom.to = -1;
    if (text.empty()) { error = "has an empty part"; return false; }
    if (text == "*") { atom.kind = AtomKind::All; return true; }
    if (text[0] == '#') {
        atom.kind = AtomKind::Tag;
        atom.name = text.substr(1);
        if (atom.name.empty()) { error = "has a '#' without a tag name"; return false; }
        return true;
    }
    if (text.rfind("type:", 0) == 0) {
        auto name = text.substr(5);
        ShapeType type;
        if (!tryParseShape(name, type)) { error = "'" + name + "' is not an object type"; return false; }
        atom.kind = AtomKind::Type;
        atom.type = type;
        return true;
    }

    atom.kind = AtomKind::Id;
    auto bracket = text.find('[');
    if (bracket == std::string::npos) { atom.name = text; return true; }
    if (text.back() != ']') { error = "'" + text + "' is missing a ']'"; return false; }
    atom.name = text.substr(0, bracket);
    auto inside = trim(text.substr(bracket + 1, text.size() - bracket - 2));
    atom.indexed = true;
    if (inside == "*") atom.indexed = false;
    else if (inside == "even") { atom.step = 2; atom.parity = 0; }
    else if (inside == "odd") { atom.step = 2; atom.parity = 1; }
    else {
        auto dash = inside.find('-');
        if (dash == std::string::npos) {
            if (!digitsOnly(inside, atom.from)) { error = "'" + inside + "' is not an index"; return false; }
            atom.to = atom.from;
        } else {
            auto a = trim(inside.substr(0, dash));
            auto b = trim(inside.substr(dash + 1));
            if (!digitsOnly(a, atom.from)) { error = "'" + inside + "' is not an index range"; return false; }
            if (!b.empty() && !digitsOnly(b, atom.to)) { error = "'" + inside + "' is not an index range"; return false; }
            if (atom.to >= 0 && atom.to < atom.from) { error = "the range '" + inside + "' ends before it starts"; return false; }
        }
    }
    if (atom.name.empty()) { error = "'" + text + "' has no object id"; return false; }
    return true;
}

std::unique_ptr<Selector> Selector::parse(const std::string& text, std::string& error) {
    error.clear();
    auto selector = std::unique_ptr<Selector>(new Selector());
    if (trim(text).empty()) { error = "is empty"; return nullptr; }
    for (auto& rawTerm : splitTop(text, ',')) {
        auto termText = trim(rawTerm);
        if (termText.empty()) { error = "has an empty part"; return nullptr; }
        Term term;
        if (termText[0] == '!') { term.negate = true; termText = trim(termText.substr(1)); }
        for (auto& rawAtom : splitTop(termText, '+')) {
            Atom atom;
            if (!parseAtom(trim(rawAtom), atom, error)) return nullptr;
            term.atoms.push_back(std::move(atom));
        }
        selector->terms_.push_back(std::move(term));
    }
    bool allNegative = true;
    for (auto& t : selector->terms_) if (!t.negate) allNegative = false;
    if (allNegative) { error = "only excludes objects (add a positive term such as *)"; return nullptr; }
    return selector;
}

bool Selector::matchesAtom(const Atom& a, const SceneNode& n) {
    switch (a.kind) {
        case AtomKind::All: return true;
        case AtomKind::Tag: return n.def->hasTag(a.name);
        case AtomKind::Type: return n.def->type == a.type;
        default:
            if (n.def->id != a.name) return false;
            if (!a.indexed && a.step == 1) return true;
            if (a.step == 2) return n.repeatIndex % 2 == a.parity;
            return n.repeatIndex >= a.from && (a.to < 0 || n.repeatIndex <= a.to);
    }
}

bool Selector::matches(const SceneNode& node) const {
    bool hit = false;
    for (auto& term : terms_) {
        bool all = true;
        for (auto& a : term.atoms) if (!matchesAtom(a, node)) { all = false; break; }
        if (!all) continue;
        if (term.negate) return false;
        hit = true;
    }
    return hit;
}

std::vector<std::string> Selector::unknown(const std::set<std::string>& ids, const std::set<std::string>& tags) const {
    std::vector<std::string> result;
    for (auto& term : terms_)
        for (auto& atom : term.atoms) {
            if (atom.kind == AtomKind::Id && !ids.count(atom.name)) result.push_back(atom.name);
            else if (atom.kind == AtomKind::Tag && !tags.count(atom.name)) result.push_back("#" + atom.name);
        }
    return result;
}

// ---- SceneModel (it lives here because it owns selectors) ----

SceneModel::SceneModel(const EnvironmentDefinition& def) {
    add(def.objects, -1, "", 0);
    add(def.autoLights, -1, "", 0);
}
SceneModel::~SceneModel() = default;

void SceneModel::add(const std::vector<ObjectPtr>& objects, int parent, const std::string& prefix, int inherited) {
    int unnamed = 0;
    for (auto& o : objects) {
        int count = o->repeat ? o->repeat->count : 1;
        std::string name = !o->id.empty() ? o->id : (std::string(shapeName(o->type)) + "#" + std::to_string(unnamed++));
        for (int i = 0; i < count; i++) {
            if ((int)nodes.size() >= limits::kMaxInstances) return;
            SceneNode node;
            node.index = (int)nodes.size();
            node.parent = parent;
            node.def = o.get();
            node.repeatIndex = i;
            node.inheritedIndex = o->repeat ? i : inherited;
            node.path = prefix + name + (o->repeat ? "[" + std::to_string(i) + "]" : "");
            node.position = o->position;
            node.rotation = o->rotation;
            node.scale = o->scale;
            if (o->repeat) {
                node.position = node.position + o->repeat->offset * (float)i;
                node.rotation = node.rotation + o->repeat->rotate * (float)i;
                for (int k = 0; k < i; k++) node.scale = Vec3::scale(node.scale, o->repeat->scale);
            }
            nodes.push_back(node);
            int index = node.index;
            std::string childPrefix = nodes[index].path + "/";
            int childInherited = nodes[index].inheritedIndex;
            add(o->children, index, childPrefix, childInherited);
        }
    }
}

Vec3 SceneModel::worldPosition(int index) const {
    Vec3 p;
    for (int i = index; i >= 0; i = nodes[i].parent) p += nodes[i].position;
    return p;
}

std::vector<const SceneNode*> SceneModel::match(const std::string& target) {
    auto it = selectors_.find(target);
    if (it == selectors_.end()) {
        std::string error;
        it = selectors_.emplace(target, Selector::parse(target, error)).first;
    }
    std::vector<const SceneNode*> result;
    if (!it->second) return result;
    for (auto& n : nodes) if (it->second->matches(n)) result.push_back(&n);
    return result;
}

}  // namespace ce
