#include "game/laser.hpp"

#include <algorithm>

#include "game/scene.hpp"

#include "GlobalNamespace/Parametric3SliceSpriteController.hpp"
#include "GlobalNamespace/ParametricBoxController.hpp"
#include "GlobalNamespace/TubeBloomPrePassLight.hpp"
#include "UnityEngine/MonoBehaviour.hpp"
#include "UnityEngine/SceneManagement/Scene.hpp"

namespace ce::game {

namespace {

using Light = GlobalNamespace::TubeBloomPrePassLight;
using Box = GlobalNamespace::ParametricBoxController;
using Sprite = GlobalNamespace::Parametric3SliceSpriteController;

bool isOurs(UnityEngine::Transform* t) {
    for (; t; t = t->get_parent().ptr())
        if (std::string(t->get_name()) == SceneBuilder::kRootName) return true;
    return false;
}

template <class T>
int countInChildren(UnityEngine::GameObject* go) {
    return (int)go->GetComponentsInChildren<T*>(true).size();
}

/// A plain single beam: one light, one box and one glow sprite. Most environments have many.
Light* findTemplate() {
    Light* best = nullptr;
    int bestScore = -1;
    for (auto* light : findAll<Light>()) {
        auto* go = light->get_gameObject().ptr();
        if (!go->get_scene().IsValid() || isOurs(light->get_transform().ptr())) continue;
        if (go->GetComponents<Light*>().size() != 1 || countInChildren<Box>(go) != 1 || countInChildren<Sprite>(go) != 1) continue;
        const std::string name(go->get_name());
        const int score = (name.rfind("NeonTube", 0) == 0 ? 2 : 0) + (name.find("Laser") != std::string::npos ? 1 : 0);
        if (score > bestScore) {
            best = light;
            bestScore = score;
        }
    }
    return best;
}

template <class T>
T* firstInChildren(UnityEngine::GameObject* go) {
    auto found = go->GetComponentsInChildren<T*>(true);
    return found.size() ? static_cast<T*>(found[0]) : nullptr;
}

}  // namespace

LaserBeam::LaserBeam(Light* light, const std::vector<UnityEngine::Renderer*>& renderers) : light_(light) {
    for (auto* r : renderers) renderers_.emplace_back(r);
}

void LaserBeam::set(const Rgba& color, float intensity) {
    if (!light_) return;
    const bool on = intensity > 0.001f;
    auto* light = reinterpret_cast<Light*>(light_.ptr());
    light->set_color(UnityEngine::Color(color.r, color.g, color.b, on ? intensity : 0.f));
    light->Refresh();
    // An opaque beam that is off would still be drawn as a black bar.
    for (auto& r : renderers_) if (r) r->set_enabled(on);
}

std::unique_ptr<LaserBeam> LaserSource::create(UnityEngine::Transform* parent, float length, float width, float fog) {
    if (!searched_) {
        searched_ = true;
        source_ = findTemplate();
        if (!source_) PaperLogger.warn("No beam to copy in this environment; lasers are drawn as glowing rods");
    }
    if (!source_) return nullptr;

    // Cloned under an inactive holder, so nothing on the copy wakes up before it has been stripped.
    auto* holder = UnityEngine::GameObject::New_ctor(StringW("LaserHolder"));
    holder->SetActive(false);
    auto* copy = UnityEngine::Object::Instantiate<UnityEngine::GameObject*>(source_->get_gameObject().ptr(),
                                                                            holder->get_transform().ptr(), false);
    copy->set_name(StringW("Laser"));
    auto* root = copy->get_transform().ptr();

    for (int i = root->get_childCount() - 1; i >= 0; i--) {
        auto* child = root->GetChild(i)->get_gameObject().ptr();
        if (!child->GetComponent<Box*>() && !child->GetComponent<Sprite*>()) UnityEngine::Object::DestroyImmediate(child);
    }
    auto behaviours = copy->GetComponentsInChildren<UnityEngine::MonoBehaviour*>(true);
    for (int i = (int)behaviours.size() - 1; i >= 0; i--) {
        auto* b = static_cast<UnityEngine::MonoBehaviour*>(behaviours[i]);
        if (!tryCast<Light>(b) && !tryCast<Box>(b) && !tryCast<Sprite>(b)) UnityEngine::Object::DestroyImmediate(b);
    }

    auto* light = static_cast<Light*>(copy->GetComponent<Light*>());
    auto* box = firstInChildren<Box>(copy);
    auto* sprite = firstInChildren<Sprite>(copy);
    if (!light || !box || !sprite) {
        UnityEngine::Object::Destroy(holder);
        return nullptr;
    }

    light->_width = width;
    light->_length = length;
    light->_center = 0;
    light->_bloomFogIntensityMultiplier = fog;
    light->_fakeBloomIntensityMultiplier = 1;
    light->_colorAlphaMultiplier = 1;

    box->width = width;
    box->length = width;
    box->height = length;
    box->heightCenter = 0;
    sprite->width = width;
    sprite->length = length;
    sprite->center = 0;

    // The source may already have been hidden along with the rest of the vanilla scenery.
    std::vector<UnityEngine::Renderer*> renderers;
    for (auto* r : copy->GetComponentsInChildren<UnityEngine::Renderer*>(true)) {
        r->set_enabled(true);
        renderers.push_back(r);
    }
    light->set_enabled(true);
    box->set_enabled(true);
    sprite->set_enabled(true);

    root->SetParent(parent, false);
    root->set_localPosition(UnityEngine::Vector3(0, 0, 0));
    root->set_localEulerAngles(UnityEngine::Vector3(0, 0, 0));
    root->set_localScale(UnityEngine::Vector3(1, 1, 1));
    copy->SetActive(true);
    UnityEngine::Object::Destroy(holder);
    return std::make_unique<LaserBeam>(light, renderers);
}

}  // namespace ce::game
