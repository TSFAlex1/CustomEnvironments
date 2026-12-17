#include "game/mirrors.hpp"

#include <algorithm>

#include "GlobalNamespace/Mirror.hpp"
#include "UnityEngine/Bounds.hpp"
#include "UnityEngine/Mesh.hpp"
#include "UnityEngine/MeshFilter.hpp"
#include "UnityEngine/SceneManagement/Scene.hpp"

#include "game/scene.hpp"

namespace ce::game {

namespace {

std::string nameOf(UnityEngine::Object* o) { auto n = o->get_name(); return n ? std::string(n) : std::string(); }

bool isOurs(GlobalNamespace::Mirror* m) {
    for (auto* t = m->get_transform().ptr(); t; t = t->get_parent().ptr())
        if (nameOf(t) == SceneBuilder::kRootName) return true;
    return false;
}

bool inPlayersPlace(GlobalNamespace::Mirror* m) {
    for (auto* t = m->get_transform().ptr(); t; t = t->get_parent().ptr()) {
        auto name = nameOf(t);
        if (name == "PlayersPlace" || name == "PlayerPlace") return true;
    }
    return false;
}

float meshSize(GlobalNamespace::Mirror* m) {
    auto* filter = m->GetComponent<UnityEngine::MeshFilter*>();
    if (!filter) return 0;
    auto* mesh = filter->get_sharedMesh().ptr();
    if (!mesh) return 0;
    auto size = mesh->get_bounds().get_size();
    return size.x * size.x + size.y * size.y + size.z * size.z;
}

/// The track mirror: the biggest vanilla mirror that is not the small one under the player.
GlobalNamespace::Mirror* trackMirror() {
    GlobalNamespace::Mirror* best = nullptr;
    float bestSize = -1;
    for (auto* m : mirrors::vanilla()) {
        if (inPlayersPlace(m)) continue;
        auto size = meshSize(m);
        if (size > bestSize) { best = m; bestSize = size; }
    }
    if (!best) {
        auto all = mirrors::vanilla();
        if (!all.empty()) best = all.front();
    }
    return best;
}

}  // namespace

namespace mirrors {

std::vector<GlobalNamespace::Mirror*> vanilla() {
    std::vector<GlobalNamespace::Mirror*> result;
    for (auto* m : findAll<GlobalNamespace::Mirror>()) {
        auto go = m->get_gameObject();
        if (!go || !go->get_scene().IsValid() || isOurs(m)) continue;
        result.push_back(m);
    }
    return result;
}

UnityEngine::Material* createMaterial(const MaterialDef& def) {
    UnityEngine::Material* copy = nullptr;
    guarded("Preparing a mirror material", [&] {
        auto* source = trackMirror();
        if (!source) return;
        auto material = source->_mirrorMaterial;
        if (!material) return;
        copy = UnityEngine::Material::New_ctor(material.ptr());
        copy->set_name(StringW("CustomEnvironment " + def.name + " (mirror)"));
        if (copy->HasProperty(StringW("_ReflectionIntensity"))) copy->SetFloat(StringW("_ReflectionIntensity"), def.reflections);
        if (copy->HasProperty(StringW("_Smoothness"))) copy->SetFloat(StringW("_Smoothness"), def.smoothness);
    });
    return copy;
}

bool attach(UnityEngine::GameObject* go, UnityEngine::Renderer* renderer, UnityEngine::Material* mirrorMaterial,
            UnityEngine::Material* fallback) {
    if (!mirrorMaterial) {
        PaperLogger.warn("This game has no mirror material to copy; mirror materials stay glossy surfaces.");
        return false;
    }
    auto* source = trackMirror();
    if (!source) return false;
    bool ok = false;
    guarded("Creating the mirror", [&] {
        auto wasActive = go->get_activeSelf();
        go->SetActive(false);
        auto* mirror = go->AddComponent<GlobalNamespace::Mirror*>();
        mirror->_mirrorRenderer = source->_mirrorRenderer;
        mirror->_renderer = reinterpret_cast<UnityEngine::MeshRenderer*>(renderer);
        mirror->_mirrorMaterial = mirrorMaterial;
        mirror->_noMirrorMaterial = fallback;
#ifdef CE_GAME_V1_45_3
        mirror->_reflectionPlaneTransform = go->get_transform();
#endif
        go->set_layer(source->get_gameObject()->get_layer());
        go->SetActive(wasActive);
        ok = true;
    });
    return ok;
}

}  // namespace mirrors

void MirrorControl::apply() {
    for (auto* m : mirrors::vanilla()) {
        if (inPlayersPlace(m)) {
#ifdef CE_GAME_V1_45_3
            // The small mirror under the player follows our mirror's plane.
            if (plane_ && std::none_of(planes_.begin(), planes_.end(), [&](auto& p) { return p.first.ptr() == m; })) {
                planes_.emplace_back(m, m->_reflectionPlaneTransform.ptr());
                m->_reflectionPlaneTransform = plane_.ptr();
            }
#endif
        } else if (m->get_enabled()) {
            m->set_enabled(false);
            disabled_.emplace_back(m);
        }
    }
}

void MirrorControl::restore() {
    for (auto& m : disabled_) if (m) m->set_enabled(true);
    disabled_.clear();
#ifdef CE_GAME_V1_45_3
    for (auto& [mirror, plane] : planes_) if (mirror) mirror->_reflectionPlaneTransform = plane.ptr();
#endif
    planes_.clear();
}

}  // namespace ce::game
