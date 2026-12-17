// Loads a whole environment (definition, textures, meshes) and reads a map's request for one.
// The C++ twin of Loader.cs, MapReference.cs, Library.cs and the choosing logic of Session.cs.
#pragma once
#include <filesystem>
#include <map>
#include <memory>
#include <optional>
#include <string>
#include <vector>

#include "core/assets.hpp"
#include "core/mesh.hpp"
#include "core/model.hpp"
#include "core/parser.hpp"

namespace ce {

struct LoadedEnvironment {
    std::unique_ptr<EnvironmentDefinition> definition;
    std::map<std::string, Bytes> textures;
    std::map<std::string, MeshData> meshes;
    Problems problems;
    std::string sourcePath;
    bool ok() const { return definition != nullptr && !problems.hasErrors(); }
};

namespace loader {

/// path: a folder holding environment.json, a .bsenv/.zip package, or a .json definition file.
std::shared_ptr<LoadedEnvironment> load(const std::filesystem::path& path, const std::filesystem::path& assetsRoot,
                                        bool bundledWithMap = false, bool withAssets = true);

/// Reads the pixel size from a PNG or JPEG header without decoding it.
bool imageSize(const Bytes& d, int& width, int& height);

/// Warnings for opaque geometry standing where notes and walls come from.
void checkNoteLane(SceneModel& scene, Problems& problems);

}  // namespace loader

struct MapRequest {
    std::string source;          // file the request came from
    std::string environment;     // path relative to the map folder, may be empty
    std::string fallbackId;      // installed environment id to use instead, may be empty
    std::string events;          // events file relative to the map folder, may be empty
};

namespace mapref {
/// The request for one difficulty, or nullopt when the map asks for nothing. A broken request records an error.
std::optional<MapRequest> read(const std::filesystem::path& mapFolder, const std::string& characteristic, const std::string& difficulty, Problems& problems);
/// The full path of the requested environment inside the map folder, or empty (with error) if unsafe or absent.
std::filesystem::path locate(const std::filesystem::path& mapFolder, const std::string& relative, std::string& error);
}  // namespace mapref

struct EnvironmentSettings { bool enabled = true; };

struct ModSettings {
    bool enabled = true;
    bool allowMapEnvironments = true;
    bool useSelectedEnvironment = false;
    std::string selectedEnvironment;
    bool showMessages = true;
    std::vector<std::string> disabledMaps;
    std::map<std::string, EnvironmentSettings> environments;
};

struct InstalledEnvironment {
    std::string id, name, author, version, description;
    std::filesystem::path path;
    std::string error;           // why it cannot be used, empty if fine
};

class Library {
public:
    explicit Library(std::filesystem::path root) : root_(std::move(root)) {}
    std::filesystem::path environmentsFolder() const { return root_ / "Environments"; }
    std::filesystem::path assetsFolder() const { return root_ / "Assets"; }
    std::filesystem::path configFile() const { return root_ / "config.json"; }
    const std::filesystem::path& root() const { return root_; }

    ModSettings settings;
    std::vector<InstalledEnvironment> installed;
    std::string configWarning;

    const InstalledEnvironment* find(const std::string& id) const;
    bool isEnabled(const std::string& id) const;
    bool isMapDisabled(const std::string& levelId) const;
    void setMapDisabled(const std::string& levelId, bool disabled);
    void setEnabled(const std::string& id, bool enabled);
    /// Creates the folders, reads config.json and scans the installed environments.
    void refresh();
    void save();

private:
    void loadSettings();
    void scan();
    std::filesystem::path root_;
};

/// What a level gets, and why.
struct Selection {
    std::string levelId;
    std::shared_ptr<LoadedEnvironment> environment;     // null = the vanilla environment is used
    std::vector<MovementEvent> mapEvents;
    std::string origin;                                  // "map", "map fallback" or "your pick"
    std::string message;                                 // shown to the player, may be empty
    bool isProblem = false;
};

namespace session {
/// Priority: the map's request, then the player's own pick, then vanilla.
Selection resolve(Library& library, const std::filesystem::path& mapFolder, const std::string& characteristic,
                  const std::string& difficulty, const std::string& levelId);
}

/// For messages that should reach the game's log; set by the mod, defaults to nothing.
void setLogger(void (*warn)(const std::string&), void (*info)(const std::string&));
void logWarn(const std::string& text);
void logInfo(const std::string& text);

}  // namespace ce
