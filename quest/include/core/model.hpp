// The in-memory form of environment.json; the C++ twin of Definition.cs. See docs/FORMAT.md for the file format.
#pragma once
#include <functional>
#include <map>
#include <memory>
#include <optional>
#include <string>
#include <vector>

#include "core/values.hpp"

namespace ce {

namespace format {
constexpr int kVersion = 1;
constexpr const char* kDefinitionFile = "environment.json";
constexpr const char* kPackageExtension = ".bsenv";
constexpr const char* kMapReferenceFile = "customenvironment.json";
/// Names an environment may list in "requires".
extern const char* const kFeatures[];
extern const int kFeatureCount;
}  // namespace format

/// Limits applied to every environment, because maps are downloaded from strangers.
namespace limits {
constexpr int kMaxInstances = 4000;
constexpr int kMaxRepeat = 500;
constexpr int kMaxDepth = 16;
constexpr int kMaxMeshVertices = 200000;
constexpr long long kMaxSceneVertices = 1500000;
constexpr int kMaxEvents = 20000;
constexpr long long kMaxJsonBytes = 8LL * 1024 * 1024;
constexpr long long kMaxAssetBytes = 32LL * 1024 * 1024;
constexpr long long kMaxTotalAssetBytes = 128LL * 1024 * 1024;
constexpr int kMaxTextureSize = 4096;
}  // namespace limits

enum class Severity { Warning, Error };

struct Problem {
    Severity severity;
    std::string where, message;
    std::string str() const {
        return std::string(severity == Severity::Error ? "error" : "warning") + (where.empty() ? "" : " at " + where) + ": " + message;
    }
};

struct Problems {
    std::vector<Problem> all;
    bool hasErrors() const {
        for (auto& p : all) if (p.severity == Severity::Error) return true;
        return false;
    }
    std::string firstError() const {
        for (auto& p : all) if (p.severity == Severity::Error) return p.str();
        return {};
    }
    void error(const std::string& where, const std::string& message) { add(Severity::Error, where, message); }
    void warn(const std::string& where, const std::string& message) { add(Severity::Warning, where, message); }
private:
    void add(Severity s, const std::string& where, const std::string& message) {
        if (all.size() < 200) all.push_back({s, where, message});
    }
};

enum class ShapeType { Group, Box, Quad, Plane, Cylinder, Sphere, Ring, Mesh, Disc, Cone, Torus, Capsule, Wedge, DirectionalLight, Laser };
/// Case-insensitive; false for an unknown name or one starting with a digit.
bool tryParseShape(const std::string& name, ShapeType& out);
const char* shapeName(ShapeType t);   // lower case

enum class LightingMode { Auto, Off };
enum class MaterialKind { Solid, Unlit, Glow, Mirror };

struct MaterialDef {
    std::string name;
    MaterialKind kind = MaterialKind::Solid;
    ColorRef color = ColorRef::fromRgba(Rgba::white());
    std::string texture;                    // asset reference, empty for none
    float tilingX = 1, tilingY = 1;
    float glow = 1.f;                       // bloom strength of glow materials, 0..1
    float shading = 0.6f;                   // baked directional shading of unlit materials, 0..1
    float metallic = 0;
    float smoothness = 0.35f;
    float reflections = 0.3f;               // mirror: how strongly it reflects, 0..2
    bool specular = true;
    ColorRef emissionColor = ColorRef::fromRgba(Rgba::white());
    float emission = 0;
    bool doubleSided = false;
    bool isLit() const { return kind == MaterialKind::Solid || kind == MaterialKind::Mirror; }
};

struct LightDef {
    std::string channel;                    // canonical name, empty when groupId >= 0
    int eventType = -1;                     // basic beatmap event type
    int groupId = -1;                       // v3 group lighting
    int element = -1;                       // v3 element id; -1 = use the repeat index
    float intensity = 1.f;
    float idleIntensity = 0;
    ColorRef idleColor = ColorRef::fromToken("@color1");
    float delayPerIndexSeconds = 0;
};

enum class ReactionMode { Step, Toggle, Pulse, Spin };

struct Trigger {
    int eventType = -1;                     // basic event type
    bool boost = false;                     // colour boost changes
    float everyBeats = 0;                   // > 0 : beat trigger
};

struct ReactionDef {
    Trigger on;
    ReactionMode mode = ReactionMode::Step;
    Vec3 rotate, move;
    Vec3 scale = Vec3::one();
    Vec3 perIndexRotate, perIndexMove;
    float durationSeconds = 0.6f;
    float staggerSeconds = 0;
    Ease ease = Ease::outCubic();
};

struct RepeatDef {
    int count = 1;
    Vec3 offset, rotate;
    Vec3 scale = Vec3::one();
};

struct ObjectDef {
    std::string id;                         // empty for none
    ShapeType type = ShapeType::Group;
    Vec3 position, rotation;
    Vec3 scale = Vec3::one();
    Vec3 size = Vec3::one();                // box / quad / plane
    float radius = 0.5f, topRadius = -1.f, height = 1.f, thickness = 0.1f, arc = 360.f;
    float intensity = 1.f;                  // directionalLight or laser without a "light" channel
    float length = 100.f, width = 0.1f, fog = 1.f;   // laser
    ColorRef color = ColorRef::fromRgba(Rgba::white());
    int segments = 24;
    std::string material;
    std::string mesh;
    bool visible = true;
    std::vector<std::string> tags;
    std::optional<LightDef> light;
    std::vector<ReactionDef> reactions;
    std::optional<RepeatDef> repeat;
    std::vector<std::shared_ptr<ObjectDef>> children;
    bool hasTag(const std::string& tag) const { return std::find(tags.begin(), tags.end(), tag) != tags.end(); }
};
using ObjectPtr = std::shared_ptr<ObjectDef>;

enum class MoveType { Move, Rotate, Scale, Color, Intensity, Visibility, Spin, Reset };

struct MovementEvent {
    float beat = 0;
    float duration = 0;                     // beats
    float staggerBeats = 0;                 // extra delay per matched instance
    std::string target;
    MoveType type = MoveType::Move;
    std::optional<Vec3> to, from, by;
    std::optional<ColorRef> colorTo, colorFrom;
    std::optional<float> valueTo, valueFrom;
    bool visible = true;
    Ease ease = Ease::linear();
};

struct EnvironmentDefinition {
    int formatVersion = 0;
    std::vector<std::string> requires_;
    std::string id, name, author, version = "1.0.0", description;
    std::map<std::string, MaterialDef> materials;
    std::vector<ObjectPtr> objects;
    std::vector<MovementEvent> events;
    float eventLoopBeats = 0;               // > 0 : repeat events every N beats
    LightingMode lighting = LightingMode::Auto;
    std::vector<ObjectPtr> autoLights;      // the default light rig, when it is used

    /// Every object, parents before their children, in file order.
    std::vector<ObjectDef*> allObjects() const;
};

}  // namespace ce
