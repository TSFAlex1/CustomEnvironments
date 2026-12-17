// Stops the loaded vanilla environment from being drawn without switching its objects off,
// so the game logic inside it keeps running. The HUD and the player's platform stay.
//
// The PC mod uses Renderer.forceRenderingOff. The Quest game build strips that member, so the renderers are
// disabled instead, and disabled again now and then in case the game switched one back on.
#pragma once
#include <functional>
#include <set>
#include <string>
#include <vector>

#include "game/unity.hpp"

#include "UnityEngine/Behaviour.hpp"
#include "UnityEngine/Renderer.hpp"

namespace ce::game {

class VanillaHider {
public:
    explicit VanillaHider(std::function<bool(const std::string&)> sceneFilter) : sceneFilter_(std::move(sceneFilter)) {}

    /// Safe to call again: it also catches objects created since the last call.
    void hide(bool keepPlayersPlace = true);
    /// The environment's track rings are created at run time in a shared scene, not in its own.
    void hideRings();
    /// Switches off again whatever the game switched back on.
    void reassert();
    void restore();

private:
    void visit(UnityEngine::Transform* t, bool keepPlayersPlace);

    std::function<bool(const std::string&)> sceneFilter_;
    std::vector<Keep<UnityEngine::Renderer>> renderers_;
    std::vector<Keep<UnityEngine::Behaviour>> behaviours_;
    std::set<Il2CppObject*> seen_;
};

}  // namespace ce::game
