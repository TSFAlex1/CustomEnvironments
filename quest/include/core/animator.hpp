// Works out every instance's state at any song time (twin of Animator in Animator.cs).
#pragma once
#include <memory>
#include <vector>

#include "core/scene.hpp"
#include "core/song.hpp"

namespace ce {

struct NodeState {
    Vec3 position, rotation, scale;
    bool visible = true;
    Rgba color{0.f, 0.f, 0.f, 0.f};   // like the C# default: transparent black for groups
    float intensity = 0;
};

class Animator {
public:
    /// scene and song must outlive the animator.
    Animator(const EnvironmentDefinition& def, SceneModel& scene, const SongEvents& song, const Palette& palette,
             const std::vector<MovementEvent>& mapEvents = {});
    ~Animator();
    Animator(const Animator&) = delete;
    Animator& operator=(const Animator&) = delete;

    /// states must have one entry per scene node.
    void evaluate(float time, std::vector<NodeState>& states) const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}  // namespace ce
