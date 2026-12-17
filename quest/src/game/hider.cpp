#include "game/hider.hpp"

#include <algorithm>
#include <cstring>

#include "game/scene.hpp"

#include "GlobalNamespace/TrackLaneRing.hpp"
#include "UnityEngine/Component.hpp"
#include "UnityEngine/SceneManagement/Scene.hpp"
#include "UnityEngine/SceneManagement/SceneManager.hpp"

namespace ce::game {

namespace {

// Parts of an environment that belong to the game rather than the scenery.
const char* const kKeptComponents[] = {"CoreGameHUDController", "ComboUIController", "ScoreUIController",
                                       "ScoreMultiplierUIController", "GameEnergyUIPanel", "SongProgressUIController",
                                       "ImmediateRankUIPanel"};
const char* const kKeptNames[] = {"PlayersPlace", "PlayerPlace", "NarrowGameHUD", "BasicGameHUD", "HUD"};

template <size_t N>
bool oneOf(const char* const (&list)[N], const std::string& value) {
    for (auto* item : list) if (value == item) return true;
    return false;
}

// Bloom-fog lights are not renderers; they have to be switched off themselves.
bool isSceneryLight(const std::string& type) {
    return (type.find("BloomPrePass") != std::string::npos && type.find("Manager") == std::string::npos) ||
           type == "DirectionalLight" || type == "BloomFogEnvironment";
}

}  // namespace

void VanillaHider::hide(bool keepPlayersPlace) {
    const int count = UnityEngine::SceneManagement::SceneManager::get_sceneCount();
    for (int i = 0; i < count; i++) {
        auto scene = UnityEngine::SceneManagement::SceneManager::GetSceneAt(i);
        if (!scene.get_isLoaded() || !sceneFilter_(std::string(scene.get_name()))) continue;
        auto roots = scene.GetRootGameObjects();
        if (!roots) continue;
        for (auto root : roots) {
            if (!alive(root)) continue;
            if (std::string(root->get_name()) == SceneBuilder::kRootName) continue;
            visit(root->get_transform().ptr(), keepPlayersPlace);
        }
    }
}

void VanillaHider::hideRings() {
    for (auto* ring : findAll<GlobalNamespace::TrackLaneRing>())
        if (ring->get_gameObject()->get_scene().IsValid()) visit(ring->get_transform().ptr(), true);
}

void VanillaHider::visit(UnityEngine::Transform* t, bool keepPlayersPlace) {
    if (!t) return;
    if (keepPlayersPlace && oneOf(kKeptNames, std::string(t->get_name()))) return;

    auto components = t->GetComponents<UnityEngine::Component*>();
    if (components) {
        for (auto* c : components)
            if (c && oneOf(kKeptComponents, classNameOf(reinterpret_cast<Il2CppObject*>(c)))) return;

        for (auto* c : components) {
            if (!c) continue;
            auto* object = reinterpret_cast<Il2CppObject*>(c);
            if (auto* r = tryCast<UnityEngine::Renderer>(c)) {
                if (r->get_enabled() && seen_.insert(object).second) {
                    renderers_.emplace_back(r);
                    r->set_enabled(false);
                }
            } else if (isSceneryLight(classNameOf(object))) {
                if (auto* b = tryCast<UnityEngine::Behaviour>(c)) {
                    if (b->get_enabled() && seen_.insert(object).second) {
                        behaviours_.emplace_back(b);
                        b->set_enabled(false);
                    }
                }
            }
        }
    }

    const int children = t->get_childCount();
    for (int i = 0; i < children; i++) visit(t->GetChild(i).ptr(), keepPlayersPlace);
}

void VanillaHider::reassert() {
    for (auto& r : renderers_) if (r && r->get_enabled()) r->set_enabled(false);
    for (auto& b : behaviours_) if (b && b->get_enabled()) b->set_enabled(false);
}

void VanillaHider::restore() {
    for (auto& r : renderers_) if (r) r->set_enabled(true);
    for (auto& b : behaviours_) if (b) b->set_enabled(true);
    renderers_.clear();
    behaviours_.clear();
    seen_.clear();
}

}  // namespace ce::game
