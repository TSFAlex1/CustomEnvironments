// Real mirrors, made from the game's own Mirror component and Custom/Mirror shader.
// The game reflects the scene in one plane at a time, so an environment has one real mirror:
// the first object that uses a "mirror" material. The game's own mirrors are switched off or pointed at it.
#pragma once
#include <map>
#include <vector>

#include "game/unity.hpp"

#include "GlobalNamespace/Mirror.hpp"
#include "UnityEngine/Material.hpp"
#include "UnityEngine/Renderer.hpp"

#include "core/model.hpp"

namespace ce::game {

namespace mirrors {
/// The game's own mirrors in the loaded scenes.
std::vector<GlobalNamespace::Mirror*> vanilla();
/// A copy of the game's mirror material tuned for the definition, or null when the game has no mirror to copy.
UnityEngine::Material* createMaterial(const MaterialDef& def);
/// Makes the object a real mirror. Returns false when this game version's mirror cannot be driven.
bool attach(UnityEngine::GameObject* go, UnityEngine::Renderer* renderer, UnityEngine::Material* mirrorMaterial,
            UnityEngine::Material* fallback);
}  // namespace mirrors

/// Keeps the game's own mirrors out of the way while a custom mirror (or none) is used, and puts them back afterwards.
class MirrorControl {
public:
    explicit MirrorControl(UnityEngine::Transform* plane) { if (plane) plane_ = plane; }
    void apply();
    void restore();

private:
    Keep<UnityEngine::Transform> plane_;
    std::vector<Keep<GlobalNamespace::Mirror>> disabled_;
    std::vector<std::pair<Keep<GlobalNamespace::Mirror>, Keep<UnityEngine::Transform>>> planes_;
};

}  // namespace ce::game
