#include "core/loader.hpp"

#include <algorithm>
#include <cctype>
#include <cmath>
#include <fstream>
#include <set>
#include <sstream>

namespace fs = std::filesystem;

namespace ce {

static void (*gWarn)(const std::string&) = nullptr;
static void (*gInfo)(const std::string&) = nullptr;
void setLogger(void (*warn)(const std::string&), void (*info)(const std::string&)) { gWarn = warn; gInfo = info; }
void logWarn(const std::string& t) { if (gWarn) gWarn(t); }
void logInfo(const std::string& t) { if (gInfo) gInfo(t); }

namespace {

std::string utf8(const Bytes& bytes) {
    size_t offset = bytes.size() >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
    return std::string((const char*)bytes.data() + offset, bytes.size() - offset);
}

std::string lowerCase(std::string s) { for (auto& c : s) c = (char)std::tolower((unsigned char)c); return s; }

bool endsWithNoCase(const std::string& s, const std::string& suffix) {
    return s.size() >= suffix.size() && lowerCase(s.substr(s.size() - suffix.size())) == suffix;
}

std::string fileName(const fs::path& p) {
    auto s = p.string();
    while (!s.empty() && (s.back() == '/' || s.back() == '\\')) s.pop_back();
    return fs::path(s).filename().string();
}

struct Resolver {
    LoadedEnvironment& env;
    AssetSource& package;
    const fs::path& assetsRoot;
    bool bundledWithMap;
    long long total = 0;

    bool resolve(const std::string& reference, const std::string& where, Bytes& data, bool& fatal) {
        AssetSource* source = &package;
        std::unique_ptr<FolderSource> external;
        std::string relative = reference;
        if (reference.rfind("shared:", 0) == 0 || reference.rfind("assets:", 0) == 0) {
            if (assetsRoot.empty()) { env.problems.error(where, "'" + reference + "' needs the CustomEnvironments/Assets folder"); return false; }
            fs::path folder = reference.rfind("shared:", 0) == 0 ? assetsRoot : assetsRoot / env.definition->id;
            external = std::make_unique<FolderSource>(folder);
            source = external.get();
            relative = reference.substr(7);
            if (bundledWithMap) env.problems.warn(where, "'" + reference + "' is not part of the map, so other players will not have it");
        }
        if (safePath(relative).empty()) { env.problems.error(where, "'" + reference + "' is not a safe relative path"); return false; }
        std::string error;
        if (!source->read(relative, limits::kMaxAssetBytes, data, error)) {
            if (!error.empty()) env.problems.error(where, error);
            else env.problems.error(where, "the asset '" + reference + "' does not exist");
            return false;
        }
        total += (long long)data.size();
        if (total > limits::kMaxTotalAssetBytes) {
            env.problems.error(where, "the assets are larger than " + std::to_string(limits::kMaxTotalAssetBytes / 1024 / 1024) + " MB together");
            fatal = true;
            return false;
        }
        return true;
    }
};

long long countVertices(LoadedEnvironment& env, const std::vector<ObjectPtr>& objects, long long multiplier) {
    long long sum = 0;
    for (auto& o : objects) {
        long long copies = multiplier * (o->repeat ? o->repeat->count : 1);
        long long own = 0;
        if (o->type == ShapeType::Mesh) {
            auto it = env.meshes.find(o->mesh);
            own = it != env.meshes.end() ? it->second.vertexCount() : 0;
        } else if (o->type != ShapeType::Group && o->type != ShapeType::DirectionalLight) own = MeshData::build(*o).vertexCount();
        sum += own * copies + countVertices(env, o->children, copies);
    }
    return sum;
}

void loadAssets(LoadedEnvironment& env, AssetSource& package, const fs::path& assetsRoot, bool bundledWithMap) {
    auto& problems = env.problems;
    auto& def = *env.definition;
    Resolver r{env, package, assetsRoot, bundledWithMap};
    bool fatal = false;

    for (auto& entry : def.materials) {
        auto& material = entry.second;
        if (material.texture.empty() || env.textures.count(material.texture)) continue;
        std::string where = "materials." + material.name + ".texture";
        Bytes data;
        if (!r.resolve(material.texture, where, data, fatal)) { if (fatal) return; continue; }
        int w, h;
        if (!loader::imageSize(data, w, h)) problems.error(where, "'" + material.texture + "' is not a PNG or JPEG image");
        else if (w > limits::kMaxTextureSize || h > limits::kMaxTextureSize)
            problems.error(where, "is " + std::to_string(w) + "x" + std::to_string(h) + "; the largest allowed is " + std::to_string(limits::kMaxTextureSize));
        else env.textures[material.texture] = std::move(data);
    }

    for (auto* o : def.allObjects()) {
        if (o->type != ShapeType::Mesh || o->mesh.empty() || env.meshes.count(o->mesh)) continue;
        Bytes data;
        if (!r.resolve(o->mesh, "mesh of " + (o->id.empty() ? std::string("an object") : o->id), data, fatal)) { if (fatal) return; continue; }
        MeshData mesh;
        std::string error;
        auto text = utf8(data);
        if (MeshData::parseObj(text, o->mesh, mesh, error)) env.meshes[o->mesh] = std::move(mesh);
        else problems.error(o->mesh, error);
    }

    if (!problems.hasErrors()) {
        long long vertices = countVertices(env, def.objects, 1);
        if (vertices > limits::kMaxSceneVertices)
            problems.error("objects", "about " + std::to_string(vertices) + " vertices in total; the limit is " + std::to_string(limits::kMaxSceneVertices));
    }
}

}  // namespace

namespace loader {

std::shared_ptr<LoadedEnvironment> load(const fs::path& path, const fs::path& assetsRoot, bool bundledWithMap, bool withAssets) {
    auto result = std::make_shared<LoadedEnvironment>();
    result->sourcePath = path.string();
    auto& problems = result->problems;
    auto name = fileName(path);
    std::unique_ptr<AssetSource> source;
    std::error_code ec;
    try {
        std::string definitionFile = format::kDefinitionFile;
        if (fs::is_directory(path, ec)) source = std::make_unique<FolderSource>(path);
        else if (!fs::exists(path, ec)) { problems.error(name, "the file does not exist"); return result; }
        else if (endsWithNoCase(path.string(), ".json")) {
            source = std::make_unique<FolderSource>(fs::absolute(path).parent_path());
            definitionFile = path.filename().string();
        } else {
            std::string error;
            source = ZipSource::open(path, error);
            if (!source) { problems.error(name, "could not be read: " + error); return result; }
        }

        Bytes bytes;
        std::string error;
        if (!source->read(definitionFile, limits::kMaxJsonBytes, bytes, error)) {
            if (!error.empty()) problems.error(name, "could not be read: " + error);
            else problems.error(name, std::string("has no ") + format::kDefinitionFile + " at its top level (zip the files themselves, not the folder around them)");
            return result;
        }
        result->definition = parser::parseEnvironment(utf8(bytes), problems);
        if (!result->definition || problems.hasErrors() || !withAssets) return result;
        loadAssets(*result, *source, assetsRoot, bundledWithMap);
    } catch (const std::exception& e) {
        problems.error(name, std::string("could not be loaded: ") + e.what());
    }
    return result;
}

bool imageSize(const Bytes& d, int& width, int& height) {
    width = height = 0;
    if (d.size() > 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') {
        width = (int)(((uint32_t)d[16] << 24) | ((uint32_t)d[17] << 16) | ((uint32_t)d[18] << 8) | d[19]);
        height = (int)(((uint32_t)d[20] << 24) | ((uint32_t)d[21] << 16) | ((uint32_t)d[22] << 8) | d[23]);
        return width > 0 && height > 0;
    }
    if (d.size() > 4 && d[0] == 0xFF && d[1] == 0xD8) {
        size_t i = 2;
        while (i + 9 < d.size() && d[i] == 0xFF) {
            int marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }
            int length = d[i + 2] << 8 | d[i + 3];
            if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC) {
                height = d[i + 5] << 8 | d[i + 6];
                width = d[i + 7] << 8 | d[i + 8];
                return width > 0 && height > 0;
            }
            if (length < 2) break;
            i += 2 + (size_t)length;
        }
    }
    return false;
}

void checkNoteLane(SceneModel& scene, Problems& problems) {
    std::vector<std::string> blocking;
    for (auto& n : scene.nodes) {
        if (n.def->type == ShapeType::Group || n.def->type == ShapeType::Laser || !n.def->visible) continue;
        Vec3 p = scene.worldPosition(n.index);
        if (std::fabs(p.x) < 1.5f && p.y > 0.4f && p.y < 2.5f && p.z > -0.5f && p.z < 20.f) blocking.push_back(n.path);
        if (blocking.size() >= 3) break;
    }
    if (!blocking.empty()) {
        std::string list;
        for (size_t i = 0; i < blocking.size(); i++) list += (i ? ", " : "") + blocking[i];
        problems.warn("objects", "objects stand in the note lane and can hide notes: " + list);
    }
}

}  // namespace loader

// ---- map reference ----

namespace mapref {

static std::string textOf(const json::Value& o, const char* name) {
    auto* v = o.find(name);
    return v && v->isString() ? v->text : std::string();
}

std::optional<MapRequest> read(const fs::path& mapFolder, const std::string& characteristic, const std::string& difficulty, Problems& problems) {
    try {
        FolderSource folder(mapFolder);
        std::string source = format::kMapReferenceFile;
        Bytes bytes;
        std::string error;
        json::Value root;
        if (folder.read(source, limits::kMaxJsonBytes, bytes, error)) {
            if (!parser::readObject(utf8(bytes), source, problems, root)) return std::nullopt;
        } else if (!error.empty()) {
            problems.error(source, "could not be read: " + error);
            return std::nullopt;
        } else {
            source = "Info.dat";
            Bytes info;
            std::string ignoredError;
            if (!folder.read("Info.dat", limits::kMaxJsonBytes, info, ignoredError) && !folder.read("info.dat", limits::kMaxJsonBytes, info, ignoredError)) return std::nullopt;
            // A broken Info.dat is the game's business, not ours.
            Problems ignored;
            json::Value parsed;
            if (!parser::readObject(utf8(info), source, ignored, parsed)) return std::nullopt;
            const json::Value* node = nullptr;
            if (auto* cd = parsed.find("customData"); cd && cd->isObject()) node = cd->find("customEnvironments");
            if (!node || !node->isObject()) {
                node = nullptr;
                if (auto* cd = parsed.find("_customData"); cd && cd->isObject()) node = cd->find("_customEnvironments");
            }
            if (!node || !node->isObject()) return std::nullopt;
            root = *node;
        }

        int version = 1;
        if (auto* v = root.find("formatVersion"); v && v->type == json::Type::Int) version = (int)v->number;
        if (version > format::kVersion) {
            problems.error(source, "uses format " + std::to_string(version) + " which is newer than this mod. Update Custom Environments.");
            return std::nullopt;
        }

        MapRequest request;
        request.source = source;
        request.environment = textOf(root, "environment");
        request.fallbackId = textOf(root, "fallbackId");
        request.events = textOf(root, "events");

        // "Characteristic/Difficulty" beats plain "Difficulty".
        if (auto* difficulties = root.find("difficulties"); difficulties && difficulties->isObject()) {
            for (auto& key : {difficulty, characteristic + "/" + difficulty}) {
                for (auto& member : difficulties->members) {
                    if (lowerCase(member.first) != lowerCase(key) || !member.second.isObject()) continue;
                    auto env = textOf(member.second, "environment");
                    auto fb = textOf(member.second, "fallbackId");
                    auto ev = textOf(member.second, "events");
                    if (!env.empty()) request.environment = env;
                    if (!fb.empty()) request.fallbackId = fb;
                    if (!ev.empty()) request.events = ev;
                    break;
                }
            }
        }
        if (request.environment.empty() && request.fallbackId.empty()) return std::nullopt;
        return request;
    } catch (const std::exception& e) {
        problems.error(format::kMapReferenceFile, std::string("could not be read: ") + e.what());
        return std::nullopt;
    }
}

fs::path locate(const fs::path& mapFolder, const std::string& relative, std::string& error) {
    error.clear();
    if (relative == "." || relative == "./") return mapFolder;
    auto safe = safePath(relative);
    if (safe.empty()) { error = "'" + relative + "' is not a path inside the map folder"; return {}; }
    auto full = mapFolder / fs::path(safe);
    std::error_code ec;
    if (!fs::exists(full, ec)) { error = "the map refers to '" + relative + "' but does not contain it"; return {}; }
    return full;
}

}  // namespace mapref

// ---- library ----

const InstalledEnvironment* Library::find(const std::string& id) const {
    for (auto& e : installed) if (e.id == id) return &e;
    return nullptr;
}

bool Library::isEnabled(const std::string& id) const {
    auto it = settings.environments.find(id);
    return it == settings.environments.end() || it->second.enabled;
}

bool Library::isMapDisabled(const std::string& levelId) const {
    return !levelId.empty() && std::find(settings.disabledMaps.begin(), settings.disabledMaps.end(), levelId) != settings.disabledMaps.end();
}

void Library::setMapDisabled(const std::string& levelId, bool disabled) {
    if (levelId.empty()) return;
    auto& v = settings.disabledMaps;
    v.erase(std::remove(v.begin(), v.end(), levelId), v.end());
    if (disabled && v.size() < 5000) v.push_back(levelId);
    save();
}

void Library::setEnabled(const std::string& id, bool enabled) {
    settings.environments[id].enabled = enabled;
    save();
}

void Library::refresh() {
    std::error_code ec;
    fs::create_directories(environmentsFolder(), ec);
    fs::create_directories(assetsFolder(), ec);
    loadSettings();
    scan();
    save();
}

void Library::loadSettings() {
    configWarning.clear();
    std::error_code ec;
    if (!fs::exists(configFile(), ec)) { settings = ModSettings(); return; }
    std::ifstream in(configFile(), std::ios::binary);
    std::stringstream buffer;
    buffer << in.rdbuf();
    auto parsed = json::parse(buffer.str(), 64);
    if (!parsed.ok() || !parsed.value.isObject()) {
        // Keep the unreadable file so nothing the player typed is lost.
        fs::copy_file(configFile(), fs::path(configFile().string() + ".broken"), fs::copy_options::overwrite_existing, ec);
        configWarning = "config.json could not be read (" + (parsed.ok() ? std::string("not an object") : parsed.error) +
                        "). Defaults are used; your file was copied to config.json.broken";
        settings = ModSettings();
        return;
    }
    ModSettings s;
    auto& root = parsed.value;
    auto flag = [&](const char* name, bool& target) { if (auto* v = root.find(name); v && v->isBool()) target = v->boolean; };
    flag("enabled", s.enabled);
    flag("allowMapEnvironments", s.allowMapEnvironments);
    flag("useSelectedEnvironment", s.useSelectedEnvironment);
    flag("showMessages", s.showMessages);
    if (auto* v = root.find("selectedEnvironment"); v && v->isString()) s.selectedEnvironment = v->text;
    if (auto* v = root.find("disabledMaps"); v && v->isArray())
        for (auto& item : v->items) if (item.isString() && s.disabledMaps.size() < 5000) s.disabledMaps.push_back(item.text);
    if (auto* v = root.find("environments"); v && v->isObject())
        for (auto& m : v->members)
            if (m.second.isObject()) {
                EnvironmentSettings e;
                if (auto* en = m.second.find("enabled"); en && en->isBool()) e.enabled = en->boolean;
                s.environments[m.first] = e;
            }
    settings = std::move(s);
}

void Library::scan() {
    std::vector<fs::path> paths;
    std::error_code ec;
    for (auto& entry : fs::directory_iterator(environmentsFolder(), ec)) {
        auto name = entry.path().string();
        if (entry.is_directory(ec) || endsWithNoCase(name, format::kPackageExtension) || endsWithNoCase(name, ".zip")) paths.push_back(entry.path());
    }
    std::sort(paths.begin(), paths.end(), [](const fs::path& a, const fs::path& b) { return lowerCase(a.string()) < lowerCase(b.string()); });

    std::vector<InstalledEnvironment> found;
    for (auto& path : paths) {
        auto loaded = loader::load(path, assetsFolder(), false, false);
        auto file = fileName(path);
        InstalledEnvironment entry;
        auto* def = loaded->definition.get();
        entry.id = def ? def->id : file;
        entry.name = def ? def->name : file;
        entry.author = def ? def->author : "";
        entry.version = def ? def->version : "";
        entry.description = def ? def->description : "";
        entry.path = path;
        entry.error = loaded->problems.firstError();
        for (auto& f : found)
            if (f.id == entry.id) {
                entry.error = "has the same id as " + fileName(f.path) + " and is not used";
                entry.id = entry.id + " (" + file + ")";
                break;
            }
        found.push_back(std::move(entry));
    }
    installed = std::move(found);
    for (auto& e : installed) if (e.error.empty()) settings.environments.emplace(e.id, EnvironmentSettings());
}

void Library::save() {
    std::error_code ec;
    fs::create_directories(root_, ec);
    json::Value root = json::makeObject();
    json::set(root, "formatVersion", json::makeNumber(format::kVersion));
    json::set(root, "enabled", json::makeBool(settings.enabled));
    json::set(root, "allowMapEnvironments", json::makeBool(settings.allowMapEnvironments));
    json::set(root, "useSelectedEnvironment", json::makeBool(settings.useSelectedEnvironment));
    json::set(root, "selectedEnvironment", json::makeString(settings.selectedEnvironment));
    json::set(root, "showMessages", json::makeBool(settings.showMessages));
    auto maps = json::makeArray();
    for (auto& m : settings.disabledMaps) maps.items.push_back(json::makeString(m));
    json::set(root, "disabledMaps", std::move(maps));
    auto envs = json::makeObject();
    for (auto& entry : settings.environments) {
        auto e = json::makeObject();
        json::set(e, "enabled", json::makeBool(entry.second.enabled));
        for (auto& i : installed)
            if (i.id == entry.first) {
                json::set(e, "name", json::makeString(i.name));
                json::set(e, "author", json::makeString(i.author));
                json::set(e, "version", json::makeString(i.version));
                json::set(e, "file", json::makeString("Environments/" + fileName(i.path)));
            }
        json::set(envs, entry.first, std::move(e));
    }
    json::set(root, "environments", std::move(envs));
    auto temp = fs::path(configFile().string() + ".tmp");
    {
        std::ofstream out(temp, std::ios::binary | std::ios::trunc);
        out << json::write(root, true);
    }
    fs::rename(temp, configFile(), ec);
    if (ec) { fs::remove(configFile(), ec); fs::rename(temp, configFile(), ec); }
}

// ---- session (the choosing logic) ----

namespace session {

static std::shared_ptr<LoadedEnvironment> usable(Library& library, const std::string& id) {
    auto* entry = library.find(id);
    if (!entry || !entry->error.empty() || !library.isEnabled(id)) return nullptr;
    auto loaded = loader::load(entry->path, library.assetsFolder());
    for (auto& p : loaded->problems.all) logWarn(entry->name + ": " + p.str());
    return loaded->ok() ? loaded : nullptr;
}

static void readEvents(const fs::path& mapFolder, const std::string& relative, Selection& selection, Problems& problems) {
    try {
        FolderSource folder(mapFolder);
        Bytes bytes;
        std::string error;
        if (!folder.read(relative, limits::kMaxJsonBytes, bytes, error)) {
            problems.error(relative, error.empty() ? "the map refers to this events file but does not contain it" : "could not be read: " + error);
            return;
        }
        selection.mapEvents = parser::parseEventsFile(utf8(bytes), relative, problems);
        parser::checkTargets(*selection.environment->definition, selection.mapEvents, relative, problems);
    } catch (const std::exception& e) {
        problems.error(relative, std::string("could not be read: ") + e.what());
    }
}

Selection resolve(Library& library, const fs::path& mapFolder, const std::string& characteristic, const std::string& difficulty, const std::string& levelId) {
    Selection selection;
    selection.levelId = levelId;
    auto& settings = library.settings;
    if (!settings.enabled) return selection;

    Problems problems;
    std::optional<MapRequest> request;
    if (!mapFolder.empty()) request = mapref::read(mapFolder, characteristic, difficulty, problems);
    std::string mapProblem = problems.hasErrors() ? problems.firstError() : std::string();

    bool turnedOffHere = false;
    if (request && library.isMapDisabled(levelId)) {
        selection.message = "Custom environment turned off for this map.";
        request.reset();
        turnedOffHere = true;
    } else if (request && !settings.allowMapEnvironments) {
        selection.message = "This map has a custom environment; map environments are turned off.";
        request.reset();
    }

    if (request) {
        if (!request->environment.empty()) {
            std::string missing;
            auto path = mapref::locate(mapFolder, request->environment, missing);
            if (path.empty()) mapProblem = missing;
            else {
                auto loaded = loader::load(path, library.assetsFolder(), true);
                for (auto& p : loaded->problems.all) logWarn(request->environment + ": " + p.str());
                if (!loaded->ok()) mapProblem = loaded->problems.firstError();
                else if (!library.isEnabled(loaded->definition->id))
                    selection.message = "You disabled the environment '" + loaded->definition->name + "' that this map uses.";
                else { selection.environment = loaded; selection.origin = "map"; }
            }
        }

        if (!selection.environment && !request->fallbackId.empty()) {
            auto installed = usable(library, request->fallbackId);
            if (installed) { selection.environment = installed; selection.origin = "map fallback"; }
            else if (mapProblem.empty() && selection.message.empty()) {
                auto* entry = library.find(request->fallbackId);
                if (!entry) mapProblem = "it needs the environment '" + request->fallbackId + "' which is not installed";
                else if (!library.isEnabled(entry->id)) selection.message = "You disabled the environment '" + entry->name + "' that this map uses.";
                else mapProblem = "the installed environment '" + entry->name + "' that it needs cannot be loaded";
            }
        }

        if (selection.environment && !request->events.empty()) {
            Problems eventProblems;
            readEvents(mapFolder, request->events, selection, eventProblems);
            for (auto& p : eventProblems.all) logWarn(request->events + ": " + p.str());
            if (eventProblems.hasErrors()) mapProblem = eventProblems.firstError();
        }
    }

    if (!mapProblem.empty()) {
        selection.message = "Custom environment problem: " + mapProblem;
        if (selection.environment && selection.origin == "map fallback")
            selection.message += ". Using '" + selection.environment->definition->name + "' instead.";
        selection.isProblem = true;
        logWarn(selection.message + " (" + mapFolder.string() + ")");
    }

    // The player's own pick fills in when the map asked for nothing.
    if (!request && !turnedOffHere && !problems.hasErrors() && !selection.environment
        && settings.useSelectedEnvironment && !settings.selectedEnvironment.empty()) {
        auto installed = usable(library, settings.selectedEnvironment);
        if (installed) { selection.environment = installed; selection.origin = "your pick"; }
        else {
            selection.message = "Your selected environment '" + settings.selectedEnvironment + "' is missing, broken or disabled.";
            selection.isProblem = true;
        }
    }
    return selection;
}

}  // namespace session

}  // namespace ce
