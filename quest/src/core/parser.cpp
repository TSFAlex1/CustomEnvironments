#include "core/parser.hpp"

#include <algorithm>
#include <cctype>
#include <cmath>
#include <limits>
#include <set>

#include "core/selector.hpp"

namespace ce::parser {

using json::Type;
using json::Value;

namespace {

bool validId(const std::string& id) {
    if (id.empty() || id.size() > 64) return false;
    for (unsigned char c : id)
        if (!(std::isalnum(c) || c == '_' || c == '.' || c == '-') || c >= 128) return false;
    return true;
}

const std::pair<const char*, int> kChannels[] = {{"backLights", 0}, {"ringLights", 1}, {"leftLasers", 2}, {"rightLasers", 3}, {"centerLights", 4}};
const std::pair<const char*, int> kTriggers[] = {{"backLights", 0}, {"ringLights", 1}, {"leftLasers", 2}, {"rightLasers", 3}, {"centerLights", 4},
                                                 {"ringRotation", 8}, {"ringZoom", 9}, {"leftLaserSpeed", 12}, {"rightLaserSpeed", 13}};

std::string join(const std::string& where, const std::string& name) { return where.empty() ? name : where + "." + name; }

// Mirrors C#'s int.TryParse for the small values used here.
bool tryInt(const std::string& s, int& out) {
    size_t i = 0;
    while (i < s.size() && std::isspace((unsigned char)s[i])) i++;
    size_t end = s.size();
    while (end > i && std::isspace((unsigned char)s[end - 1])) end--;
    if (i >= end) return false;
    size_t k = i;
    if (s[k] == '+' || s[k] == '-') k++;
    if (k >= end) return false;
    for (size_t j = k; j < end; j++) if (!std::isdigit((unsigned char)s[j])) return false;
    if (end - k > 9) return false;
    out = std::stoi(s.substr(i, end - i));
    return true;
}

struct Ctx {
    Problems& problems;

    void known(const Value& o, const std::string& where, std::initializer_list<const char*> names) {
        for (auto& m : o.members) {
            bool ok = !m.first.empty() && (m.first[0] == '$' || m.first[0] == '_');
            for (auto n : names) if (m.first == n) { ok = true; break; }
            if (!ok) problems.warn(where, "unknown property '" + m.first + "' is ignored");
        }
    }

    float asFloat(const Value& t, const std::string& where) {
        if (t.isNumber() && !std::isnan(t.number) && std::fabs(t.number) <= 1e6) return (float)t.number;
        problems.error(where, "must be a number between -1000000 and 1000000");
        return 0;
    }

    float number(const Value& o, const char* name, float fallback, const std::string& where) {
        auto* t = o.find(name);
        return t ? asFloat(*t, join(where, name)) : fallback;
    }

    bool boolean(const Value& o, const char* name, bool fallback, const std::string& where) {
        auto* t = o.find(name);
        if (!t) return fallback;
        if (t->isBool()) return t->boolean;
        problems.error(join(where, name), "must be true or false");
        return fallback;
    }

    /// Returns false (and leaves out untouched) when the member is absent; wrong types are reported.
    bool text(const Value& o, const char* name, const std::string& where, std::string& out) {
        auto* t = o.find(name);
        if (!t) return false;
        if (t->isString()) { out = t->text; return true; }
        problems.error(join(where, name), "must be a string");
        return false;
    }

    std::string textOr(const Value& o, const char* name, const std::string& fallback, const std::string& where) {
        std::string s;
        return text(o, name, where, s) ? s : fallback;
    }

    std::optional<Vec3> optionalVector(const Value& o, const char* name, const std::string& where) {
        auto* t = o.find(name);
        if (!t) return std::nullopt;
        if (t->isArray() && t->items.size() == 3) {
            auto at = join(where, name);
            float x = asFloat(t->items[0], at), y = asFloat(t->items[1], at), z = asFloat(t->items[2], at);
            return Vec3(x, y, z);
        }
        problems.error(join(where, name), "must be [x, y, z]");
        return std::nullopt;
    }

    Vec3 vector(const Value& o, const char* name, Vec3 fallback, const std::string& where) {
        auto v = optionalVector(o, name, where);
        return v ? *v : fallback;
    }

    ColorRef color(const Value& t, const std::string& where, const ColorRef& fallback) {
        ColorRef c;
        if (t.isString() && ColorRef::tryParse(t.text, c)) return c;
        std::string list;
        int count;
        auto tokens = ColorRef::tokens(count);
        for (int i = 0; i < count; i++) list += std::string(i ? ", " : "") + tokens[i];
        problems.error(where, "must be \"#RRGGBB\", \"#RRGGBBAA\" or one of " + list);
        return fallback;
    }

    Ease ease(const Value& o, const std::string& where, Ease fallback) {
        std::string name;
        if (!text(o, "easing", where, name)) return fallback;
        Ease e;
        if (Ease::tryGet(name, e)) return e;
        problems.warn(join(where, "easing"), "unknown easing '" + name + "', using the default");
        return fallback;
    }
};

float clamp01(float v) { return std::max(0.f, std::min(1.f, v)); }

MaterialDef parseMaterial(Ctx& c, const std::string& name, const Value& m, const std::string& where) {
    c.known(m, where, {"type", "color", "texture", "tiling", "glow", "shading", "metallic", "smoothness", "reflections",
                       "specular", "emission", "emissionColor", "doubleSided"});
    MaterialDef def;
    def.name = name;
    auto type = c.textOr(m, "type", "solid", where);
    if (type == "solid") def.kind = MaterialKind::Solid;
    else if (type == "unlit") def.kind = MaterialKind::Unlit;
    else if (type == "glow") def.kind = MaterialKind::Glow;
    else if (type == "mirror") def.kind = MaterialKind::Mirror;
    else c.problems.warn(where + ".type", "unknown material type '" + type + "', using \"solid\"");
    if (auto* t = m.find("color")) def.color = c.color(*t, where + ".color", def.color);
    c.text(m, "texture", where, def.texture);
    if (!def.texture.empty() && (def.kind == MaterialKind::Glow || def.kind == MaterialKind::Mirror))
        c.problems.warn(where + ".texture", std::string(def.kind == MaterialKind::Glow ? "glow" : "mirror") + " materials do not use a texture");
    if (auto* t = m.find("tiling")) {
        if (t->isArray() && t->items.size() == 2) { def.tilingX = c.asFloat(t->items[0], where + ".tiling"); def.tilingY = c.asFloat(t->items[1], where + ".tiling"); }
        else c.problems.error(where + ".tiling", "must be [x, y]");
    }
    def.glow = clamp01(c.number(m, "glow", 1.f, where));
    def.shading = clamp01(c.number(m, "shading", 0.6f, where));
    def.metallic = clamp01(c.number(m, "metallic", 0.f, where));
    def.smoothness = clamp01(c.number(m, "smoothness", def.kind == MaterialKind::Mirror ? 0.9f : 0.35f, where));
    def.reflections = std::max(0.f, std::min(2.f, c.number(m, "reflections", 0.5f, where)));
    def.specular = c.boolean(m, "specular", true, where);
    def.emission = std::max(0.f, std::min(10.f, c.number(m, "emission", 0.f, where)));
    if (auto* t = m.find("emissionColor")) def.emissionColor = c.color(*t, where + ".emissionColor", def.emissionColor);
    def.doubleSided = c.boolean(m, "doubleSided", false, where);

    if (def.kind != MaterialKind::Unlit && m.find("shading"))
        c.problems.warn(where + ".shading", "only unlit materials use \"shading\"; lit materials are shaded by the lights");
    if (def.kind != MaterialKind::Mirror && m.find("reflections"))
        c.problems.warn(where + ".reflections", "only mirror materials use \"reflections\"; use metallic and smoothness for solid materials");
    if (def.kind != MaterialKind::Solid && (m.find("metallic") || m.find("specular") || m.find("emission") || m.find("emissionColor")))
        c.problems.warn(where, "metallic, specular and emission only apply to \"solid\" materials");
    return def;
}

std::optional<LightDef> parseLight(Ctx& c, const Value& token, const std::string& where) {
    LightDef light;
    std::string channel;
    bool haveChannel = false;
    if (token.isString()) { channel = token.text; haveChannel = true; }
    else if (token.isObject()) {
        c.known(token, where, {"channel", "intensity", "idleIntensity", "idleColor", "element", "delayPerIndexSeconds"});
        haveChannel = c.text(token, "channel", where, channel);
        light.intensity = std::max(0.f, c.number(token, "intensity", 1.f, where));
        light.idleIntensity = std::max(0.f, c.number(token, "idleIntensity", 0.f, where));
        if (auto* t = token.find("idleColor")) light.idleColor = c.color(*t, where + ".idleColor", light.idleColor);
        light.element = (int)c.number(token, "element", -1.f, where);
        light.delayPerIndexSeconds = c.number(token, "delayPerIndexSeconds", 0.f, where);
    } else {
        c.problems.error(where, "must be a channel name or an object");
        return std::nullopt;
    }

    if (!haveChannel) { c.problems.error(where, "needs a \"channel\""); return std::nullopt; }
    int type = channelType(channel);
    int n;
    if (type >= 0) { light.channel = channel; light.eventType = type; }
    else if (channel.rfind("event:", 0) == 0 && tryInt(channel.substr(6), n) && n >= 0 && n < 100) { light.channel = channel; light.eventType = n; }
    else if (channel.rfind("group:", 0) == 0 && tryInt(channel.substr(6), n) && n >= 0) light.groupId = n;
    else {
        c.problems.warn(where, "unsupported light channel '" + channel + "'; the object stays at its idle light");
        light.channel = channel;
    }
    return light;
}

bool parseReactionMode(const std::string& s, ReactionMode& out) {
    if (s.empty() || std::isdigit((unsigned char)s[0])) return false;
    std::string l;
    for (char ch : s) l += (char)std::tolower((unsigned char)ch);
    if (l == "step") out = ReactionMode::Step;
    else if (l == "toggle") out = ReactionMode::Toggle;
    else if (l == "pulse") out = ReactionMode::Pulse;
    else if (l == "spin") out = ReactionMode::Spin;
    else return false;
    return true;
}

bool parseMoveType(const std::string& s, MoveType& out) {
    if (s.empty() || std::isdigit((unsigned char)s[0])) return false;
    std::string l;
    for (char ch : s) l += (char)std::tolower((unsigned char)ch);
    static const char* names[] = {"move", "rotate", "scale", "color", "intensity", "visibility", "spin", "reset"};
    for (int i = 0; i < 8; i++)
        if (l == names[i]) { out = (MoveType)i; return true; }
    return false;
}

std::optional<ReactionDef> parseReaction(Ctx& c, const Value& o, const std::string& where) {
    if (!o.isObject()) { c.problems.error(where, "must be an object"); return std::nullopt; }
    c.known(o, where, {"on", "mode", "rotate", "move", "scale", "perIndexRotate", "perIndexMove", "durationSeconds", "staggerSeconds", "easing", "every"});
    std::string on;
    if (!c.text(o, "on", where, on)) { c.problems.error(where, "needs \"on\""); return std::nullopt; }
    Trigger trigger;
    int type = -1;
    for (auto& t : kTriggers) if (on == t.first) type = t.second;
    int n;
    if (type >= 0) trigger.eventType = type;
    else if (on == "boost") trigger.boost = true;
    else if (on == "beat") trigger.everyBeats = std::max(0.125f, c.number(o, "every", 1.f, where));
    else if (on.rfind("event:", 0) == 0 && tryInt(on.substr(6), n) && n >= 0 && n < 100) trigger.eventType = n;
    else { c.problems.warn(where, "unsupported event '" + on + "'; this reaction is ignored"); return std::nullopt; }

    ReactionDef r;
    r.on = trigger;
    auto mode = c.textOr(o, "mode", "step", where);
    if (!parseReactionMode(mode, r.mode)) { c.problems.warn(where, "unsupported reaction mode '" + mode + "'; this reaction is ignored"); return std::nullopt; }
    r.rotate = c.vector(o, "rotate", Vec3(), where);
    r.move = c.vector(o, "move", Vec3(), where);
    r.scale = c.vector(o, "scale", Vec3::one(), where);
    r.perIndexRotate = c.vector(o, "perIndexRotate", Vec3(), where);
    r.perIndexMove = c.vector(o, "perIndexMove", Vec3(), where);
    r.durationSeconds = std::max(0.f, c.number(o, "durationSeconds", 0.6f, where));
    r.staggerSeconds = c.number(o, "staggerSeconds", 0.f, where);
    r.ease = c.ease(o, where, r.ease);
    return r;
}

void parseObjects(Ctx& c, const Value& array, const std::string& where, std::vector<ObjectPtr>& into, EnvironmentDefinition& def,
                  std::set<std::string>& ids, int& instances, int depth, int multiplier) {
    if (depth >= limits::kMaxDepth) { c.problems.error(where, "objects are nested deeper than " + std::to_string(limits::kMaxDepth)); return; }
    for (size_t i = 0; i < array.items.size(); i++) {
        std::string at = where + "[" + std::to_string(i) + "]";
        auto& o = array.items[i];
        if (!o.isObject()) { c.problems.error(at, "must be an object"); continue; }
        c.known(o, at, {"id", "type", "position", "rotation", "scale", "size", "radius", "topRadius", "height", "thickness", "arc", "segments",
                        "material", "mesh", "visible", "tags", "light", "reactions", "repeat", "children", "intensity", "color", "length", "width", "fog"});

        auto d = std::make_shared<ObjectDef>();
        c.text(o, "id", at, d->id);
        if (!d->id.empty()) {
            at = where + "[" + std::to_string(i) + "](" + d->id + ")";
            if (!validId(d->id)) c.problems.error(at, "ids may only contain letters, digits, '.', '_' and '-'");
            else if (!ids.insert(d->id).second) c.problems.error(at, "the id '" + d->id + "' is used twice");
        }

        auto type = c.textOr(o, "type", "group", at);
        ShapeType shape;
        if (!tryParseShape(type, shape)) { c.problems.warn(at, "unsupported object type '" + type + "'; it and its children are skipped"); continue; }
        d->type = shape;
        d->position = c.vector(o, "position", Vec3(), at);
        d->rotation = c.vector(o, "rotation", Vec3(), at);
        d->scale = c.vector(o, "scale", Vec3::one(), at);
        auto* size = o.find("size");
        if (size && size->isArray() && size->items.size() == 2) {
            float w = c.asFloat(size->items[0], at + ".size"), h = c.asFloat(size->items[1], at + ".size");
            d->size = shape == ShapeType::Plane ? Vec3(w, 1, h) : Vec3(w, h, 1);
        } else d->size = c.vector(o, "size", Vec3::one(), at);
        d->radius = c.number(o, "radius", shape == ShapeType::DirectionalLight ? 120.f : 0.5f, at);
        d->intensity = std::max(0.f, c.number(o, "intensity", 1.f, at));
        if (auto* t = o.find("color")) d->color = c.color(*t, at + ".color", d->color);
        d->topRadius = c.number(o, "topRadius", -1.f, at);
        d->height = c.number(o, "height", 1.f, at);
        d->length = std::max(0.1f, std::min(2000.f, c.number(o, "length", 100.f, at)));
        d->width = std::max(0.005f, std::min(5.f, c.number(o, "width", 0.1f, at)));
        d->fog = std::max(0.f, std::min(10.f, c.number(o, "fog", 1.f, at)));
        d->thickness = c.number(o, "thickness", 0.1f, at);
        d->arc = std::max(1.f, std::min(360.f, c.number(o, "arc", 360.f, at)));
        d->segments = std::max(3, std::min(128, (int)c.number(o, "segments", shape == ShapeType::Ring ? 8.f : 24.f, at)));
        d->visible = c.boolean(o, "visible", true, at);
        c.text(o, "material", at, d->material);
        c.text(o, "mesh", at, d->mesh);

        if (shape == ShapeType::Mesh && d->mesh.empty()) c.problems.error(at, "a mesh object needs \"mesh\": \"path/to/model.obj\"");
        if (shape != ShapeType::Group && shape != ShapeType::DirectionalLight && shape != ShapeType::Laser) {
            if (d->material.empty()) c.problems.error(at, "needs a \"material\"");
            else if (!def.materials.count(d->material)) c.problems.error(at, "uses the material '" + d->material + "' which is not defined");
        }
        if (shape == ShapeType::DirectionalLight && !d->material.empty())
            c.problems.warn(at, "a directionalLight has no material; \"material\" is ignored");
        if (shape == ShapeType::Laser && !d->material.empty()) {
            c.problems.warn(at, "a laser has no material; \"material\" is ignored");
            d->material.clear();
        }
        if (auto* tags = o.find("tags"); tags && tags->isArray())
            for (auto& t : tags->items) d->tags.push_back(t.isString() ? t.text : json::write(t));
        if (auto* l = o.find("light")) d->light = parseLight(c, *l, at + ".light");
        if (auto* reactions = o.find("reactions")) {
            if (reactions->isArray()) {
                for (size_t r = 0; r < reactions->items.size(); r++) {
                    auto parsed = parseReaction(c, reactions->items[r], at + ".reactions[" + std::to_string(r) + "]");
                    if (parsed) d->reactions.push_back(*parsed);
                }
            } else c.problems.error(at + ".reactions", "must be an array");
        }

        if (auto* rep = o.find("repeat"); rep && rep->isObject()) {
            c.known(*rep, at + ".repeat", {"count", "offset", "rotate", "scale"});
            int count = (int)c.number(*rep, "count", 1.f, at + ".repeat");
            if (count < 1 || count > limits::kMaxRepeat) { c.problems.error(at + ".repeat.count", "must be between 1 and " + std::to_string(limits::kMaxRepeat)); count = 1; }
            RepeatDef r;
            r.count = count;
            r.offset = c.vector(*rep, "offset", Vec3(), at + ".repeat");
            r.rotate = c.vector(*rep, "rotate", Vec3(), at + ".repeat");
            r.scale = c.vector(*rep, "scale", Vec3::one(), at + ".repeat");
            d->repeat = r;
        }

        long long total = (long long)multiplier * (d->repeat ? d->repeat->count : 1);
        if (instances + total > limits::kMaxInstances) {
            c.problems.error(at, "the environment has more than " + std::to_string(limits::kMaxInstances) + " objects after repeats");
            return;
        }
        instances += (int)total;
        into.push_back(d);
        if (auto* children = o.find("children")) {
            if (children->isArray()) parseObjects(c, *children, at + ".children", d->children, def, ids, instances, depth + 1, (int)total);
            else c.problems.error(at + ".children", "must be an array");
        }
    }
}

std::vector<MovementEvent> parseEvents(Ctx& c, const Value& token, const std::string& where) {
    std::vector<MovementEvent> list;
    if (!token.isArray()) { c.problems.error(where, "must be an array"); return list; }
    if ((int)token.items.size() > limits::kMaxEvents) { c.problems.error(where, "has more than " + std::to_string(limits::kMaxEvents) + " events"); return list; }
    for (size_t i = 0; i < token.items.size(); i++) {
        std::string at = where + "[" + std::to_string(i) + "]";
        auto& o = token.items[i];
        if (!o.isObject()) { c.problems.warn(at, "is not an object and was skipped"); continue; }
        std::string type;
        bool haveType = c.text(o, "type", at, type);
        MoveType moveType;
        if (!haveType || !parseMoveType(type, moveType)) { c.problems.warn(at, "unsupported event type '" + type + "' was skipped"); continue; }
        c.known(o, at, {"beat", "duration", "staggerBeats", "target", "type", "to", "from", "by", "easing"});
        MovementEvent e;
        e.type = moveType;
        e.beat = c.number(o, "beat", std::numeric_limits<float>::quiet_NaN(), at);
        e.duration = std::max(0.f, c.number(o, "duration", 0.f, at));
        e.staggerBeats = c.number(o, "staggerBeats", 0.f, at);
        c.text(o, "target", at, e.target);
        e.ease = c.ease(o, at, Ease::linear());
        if (std::isnan(e.beat)) { c.problems.warn(at, "has no \"beat\" and was skipped"); continue; }
        if (e.target.empty()) { c.problems.warn(at, "has no \"target\" and was skipped"); continue; }

        bool ok = true;
        switch (moveType) {
            case MoveType::Move: case MoveType::Rotate: case MoveType::Scale: case MoveType::Spin:
                e.to = c.optionalVector(o, "to", at);
                e.from = c.optionalVector(o, "from", at);
                e.by = c.optionalVector(o, "by", at);
                ok = e.to.has_value() || e.by.has_value();
                break;
            case MoveType::Color:
                if (auto* t = o.find("to")) e.colorTo = c.color(*t, at + ".to", ColorRef::fromRgba(Rgba::white()));
                if (auto* t = o.find("from")) e.colorFrom = c.color(*t, at + ".from", ColorRef::fromRgba(Rgba::white()));
                ok = e.colorTo.has_value();
                break;
            case MoveType::Intensity:
                if (auto* t = o.find("to")) e.valueTo = c.asFloat(*t, at + ".to");
                if (auto* t = o.find("from")) e.valueFrom = c.asFloat(*t, at + ".from");
                ok = e.valueTo.has_value();
                break;
            case MoveType::Visibility: {
                auto* t = o.find("to");
                ok = t && t->isBool();
                if (ok) e.visible = t->boolean;
                break;
            }
            case MoveType::Reset: break;
        }
        if (!ok) { c.problems.warn(at, "a '" + type + "' event needs a valid \"to\" and was skipped"); continue; }
        list.push_back(std::move(e));
    }
    return list;
}

/// Lit materials are black without lights, so an environment that has none gets a small default rig:
/// a white key light and three lights that follow the left lasers, right lasers and back lights.
void addAutoLights(EnvironmentDefinition& def) {
    if (def.lighting == LightingMode::Off) return;
    bool anyLit = false;
    for (auto& m : def.materials) if (m.second.isLit()) anyLit = true;
    if (!anyLit) return;
    for (auto* o : def.allObjects()) if (o->type == ShapeType::DirectionalLight) return;

    auto make = [&](const char* id, Vec3 rotation, const char* token, float intensity, const char* channel) {
        auto o = std::make_shared<ObjectDef>();
        o->id = id;
        o->type = ShapeType::DirectionalLight;
        o->rotation = rotation;
        o->position = Vec3(0, 6, 12);
        o->radius = 160;
        o->color = ColorRef::fromToken(token);
        o->intensity = intensity;
        o->tags.push_back("auto-light");
        if (channel) {
            LightDef l;
            l.channel = channel;
            l.eventType = channelType(channel);
            l.intensity = intensity;
            l.idleIntensity = intensity * 0.45f;
            l.idleColor = ColorRef::fromToken(token);
            o->light = l;
        }
        def.autoLights.push_back(o);
    };
    make("_auto-key", Vec3(52, -15, 0), "@white", 1.5f, nullptr);
    make("_auto-left", Vec3(25, 55, 0), "@color0", 2.2f, "leftLasers");
    make("_auto-right", Vec3(25, -55, 0), "@color1", 2.2f, "rightLasers");
    make("_auto-back", Vec3(20, 180, 0), "@white", 1.6f, "backLights");
}

}  // namespace

int channelType(const std::string& name) {
    for (auto& c : kChannels) if (name == c.first) return c.second;
    return -1;
}

bool readObject(std::string_view text, const std::string& file, Problems& problems, json::Value& out) {
    auto r = json::parse(text, 64);
    if (!r.ok()) { problems.error(file, "not valid JSON: " + r.error); return false; }
    if (!r.value.isObject()) { problems.error(file, "the file must contain a JSON object"); return false; }
    out = std::move(r.value);
    return true;
}

std::unique_ptr<EnvironmentDefinition> parseEnvironment(std::string_view text, Problems& problems) {
    Value root;
    if (!readObject(text, format::kDefinitionFile, problems, root)) return nullptr;
    Ctx c{problems};
    c.known(root, "", {"$schema", "formatVersion", "id", "name", "author", "version", "description", "requires", "materials", "objects", "events", "eventLoopBeats", "lighting"});

    auto def = std::make_unique<EnvironmentDefinition>();
    def->formatVersion = (int)c.number(root, "formatVersion", 0.f, "");
    if (def->formatVersion < 1) { problems.error("formatVersion", "is required (current version is " + std::to_string(format::kVersion) + ")"); return nullptr; }
    if (def->formatVersion > format::kVersion) {
        problems.error("formatVersion", "this environment uses format " + std::to_string(def->formatVersion) + " but this mod only reads up to " + std::to_string(format::kVersion) + ". Update Custom Environments.");
        return nullptr;
    }
    if (auto* requires_ = root.find("requires"); requires_ && requires_->isArray()) {
        for (auto& t : requires_->items) {
            std::string feature = t.isString() ? t.text : json::write(t);
            def->requires_.push_back(feature);
            bool known = false;
            for (int i = 0; i < format::kFeatureCount; i++) if (feature == format::kFeatures[i]) known = true;
            if (!known) problems.error("requires", "needs the feature '" + feature + "' which this version of the mod does not have. Update Custom Environments.");
        }
    }

    c.text(root, "id", "", def->id);
    if (!validId(def->id) || def->id.find("..") != std::string::npos)
        problems.error("id", "is required: 1-64 letters, digits, '.', '_' or '-' (for example \"yourname.neon-grid\")");
    def->name = c.textOr(root, "name", def->id, "");
    def->author = c.textOr(root, "author", "", "");
    def->version = c.textOr(root, "version", "1.0.0", "");
    def->description = c.textOr(root, "description", "", "");
    def->eventLoopBeats = std::max(0.f, c.number(root, "eventLoopBeats", 0.f, ""));
    auto lighting = c.textOr(root, "lighting", "auto", "");
    if (lighting == "off") def->lighting = LightingMode::Off;
    else if (lighting != "auto") problems.warn("lighting", "must be \"auto\" or \"off\"; using \"auto\"");

    if (auto* materials = root.find("materials"); materials && materials->isObject()) {
        for (auto& p : materials->members) {
            if (p.second.isObject()) def->materials[p.first] = parseMaterial(c, p.first, p.second, "materials." + p.first);
            else problems.error("materials." + p.first, "must be an object");
        }
    }

    std::set<std::string> ids;
    int count = 0;
    if (auto* objects = root.find("objects"); objects && objects->isArray()) parseObjects(c, *objects, "objects", def->objects, *def, ids, count, 0, 1);
    else problems.error("objects", "is required and must be an array");

    if (auto* events = root.find("events")) def->events = parseEvents(c, *events, "events");
    checkTargets(*def, def->events, "events", problems);
    addAutoLights(*def);
    return def;
}

std::vector<MovementEvent> parseEventsFile(std::string_view text, const std::string& file, Problems& problems) {
    Value root;
    if (!readObject(text, file, problems, root)) return {};
    Ctx c{problems};
    int version = (int)c.number(root, "formatVersion", 1.f, file);
    if (version > format::kVersion) {
        problems.warn(file, "uses events format " + std::to_string(version) + " which is newer than this mod; the events are ignored");
        return {};
    }
    c.known(root, file, {"$schema", "formatVersion", "events"});
    auto* events = root.find("events");
    if (!events) { problems.warn(file, "has no \"events\" array"); return {}; }
    return parseEvents(c, *events, file + ".events");
}

void checkTargets(const EnvironmentDefinition& def, const std::vector<MovementEvent>& events, const std::string& where, Problems& problems) {
    std::set<std::string> ids, tags, reported;
    for (auto* o : def.allObjects()) {
        if (!o->id.empty()) ids.insert(o->id);
        for (auto& t : o->tags) tags.insert(t);
    }
    for (auto& e : events) {
        if (e.target.empty() || !reported.insert(e.target).second) continue;
        std::string error;
        auto selector = Selector::parse(e.target, error);
        if (!selector) { problems.warn(where, "the target '" + e.target + "' " + error + "; those events do nothing"); continue; }
        auto unknown = selector->unknown(ids, tags);
        std::sort(unknown.begin(), unknown.end());
        unknown.erase(std::unique(unknown.begin(), unknown.end()), unknown.end());
        auto all = selector->unknown(ids, tags);
        for (auto& u : unknown)
            problems.warn(where, "no object matches '" + u + "' in the target '" + e.target + "'" + (all.size() > 1 ? "" : "; those events do nothing"));
    }
}

}  // namespace ce::parser
