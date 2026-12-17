// Creates the Unity objects for a loaded environment and applies the animator to them.
#pragma once
#include <memory>
#include <vector>

#include "game/materials.hpp"
#include "game/unity.hpp"

#include "UnityEngine/Mesh.hpp"
#include "UnityEngine/MaterialPropertyBlock.hpp"
#include "UnityEngine/Renderer.hpp"

#include "core/animator.hpp"
#include "core/loader.hpp"
#include "core/scene.hpp"
#include "game/laser.hpp"

namespace GlobalNamespace { struct DirectionalLight; }

namespace ce::game {

namespace layers {
int forKind(MaterialKind kind);
}

class SceneBuilder {
public:
    static constexpr const char* kRootName = "CustomEnvironment";

    explicit SceneBuilder(std::shared_ptr<LoadedEnvironment> env);
    ~SceneBuilder() { dispose(); }
    SceneBuilder(const SceneBuilder&) = delete;
    SceneBuilder& operator=(const SceneBuilder&) = delete;

    void start(const SongEvents& song, const Palette& palette, const std::vector<MovementEvent>& mapEvents, float time);
    void update(float time);
    void dispose();

    int objectCount() const { return (int)transforms_.size(); }
    /// The transform of the real mirror, or null when the environment has none.
    UnityEngine::Transform* mirrorPlane() const { return mirrorPlane_ ? mirrorPlane_.ptr() : nullptr; }

private:
    UnityEngine::Mesh* createMesh(const ObjectDef& def);
    void paint(int index, const NodeState& s);

    std::shared_ptr<LoadedEnvironment> env_;
    std::unique_ptr<SceneModel> model_;
    std::unique_ptr<MaterialSet> materials_;
    std::unique_ptr<Animator> animator_;
    Keep<UnityEngine::GameObject> root_;
    std::vector<Keep<UnityEngine::Transform>> transforms_;
    std::vector<Keep<UnityEngine::Renderer>> renderers_;
    std::vector<Keep<UnityEngine::Component>> lights_;
    std::vector<std::unique_ptr<LaserBeam>> lasers_;
    std::vector<Keep<UnityEngine::Mesh>> meshes_;
    Hold<UnityEngine::MaterialPropertyBlock> block_;
    Keep<UnityEngine::Transform> mirrorPlane_;
    std::vector<NodeState> states_, applied_;
    std::vector<char> painted_, flat_;
    std::vector<int> flatNodes_;
    Rgba lightTint_{0.3f, 0.3f, 0.3f, 1.f};
    Palette palette_;
    bool started_ = false;
};

}  // namespace ce::game
