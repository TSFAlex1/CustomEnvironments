// Real game lasers: a copy of one of the loaded environment's own beams (its box, baked glow and bloom fog),
// cut loose from the game's lighting events so that the environment file drives it instead.
#pragma once
#include <memory>
#include <vector>

#include "game/unity.hpp"

#include "UnityEngine/Renderer.hpp"

namespace GlobalNamespace { class TubeBloomPrePassLight; }

namespace ce::game {

class LaserBeam {
public:
    LaserBeam(GlobalNamespace::TubeBloomPrePassLight* light, const std::vector<UnityEngine::Renderer*>& renderers);
    void set(const Rgba& color, float intensity);

private:
    Keep<UnityEngine::Component> light_;
    std::vector<Keep<UnityEngine::Renderer>> renderers_;
};

/// Looks for a beam to copy the first time one is asked for. Lives only while a scene is being built.
class LaserSource {
public:
    /// A beam from the parent's origin along its +Y axis, or null when the loaded environment has none to copy.
    std::unique_ptr<LaserBeam> create(UnityEngine::Transform* parent, float length, float width, float fog);

private:
    GlobalNamespace::TubeBloomPrePassLight* source_ = nullptr;
    bool searched_ = false;
};

}  // namespace ce::game
