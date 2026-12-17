#include "game/message.hpp"

#include "bsml/shared/BSML-Lite.hpp"

#include "TMPro/FontStyles.hpp"
#include "TMPro/TextMeshProUGUI.hpp"
#include "UnityEngine/Time.hpp"

namespace ce::game {

FloatingMessage::FloatingMessage(const std::string& text, bool problem, float seconds) : remaining_(seconds) {
    guarded("Showing a message", [&] {
        auto* canvas = BSML::Lite::CreateCanvas();
        root_ = canvas;
        auto* transform = canvas->get_transform().ptr();
        transform->set_position(UnityEngine::Vector3(0.f, 2.7f, 6.f));
        transform->set_localScale(UnityEngine::Vector3(0.02f, 0.02f, 0.02f));
        // Text from downloaded files is shown as it is: BSML Lite does not parse markup in it.
        auto* label = BSML::Lite::CreateText(transform, text, TMPro::FontStyles::Normal, 8.0f,
                                             UnityEngine::Vector2(0.f, 0.f), UnityEngine::Vector2(200.f, 60.f));
        label->set_richText(false);
        label->set_alignment(TMPro::TextAlignmentOptions::Center);
        label->set_color(problem ? UnityEngine::Color(1.f, 0.75f, 0.3f, 1.f) : UnityEngine::Color(1.f, 1.f, 1.f, 1.f));
    });
    if (!root_) remaining_ = 0;
}

void FloatingMessage::tick() {
    if (!root_) return;
    remaining_ -= UnityEngine::Time::get_deltaTime();
    if (remaining_ <= 0) dispose();
}

void FloatingMessage::dispose() {
    if (root_) UnityEngine::Object::Destroy(root_.ptr());
    root_ = nullptr;
}

}  // namespace ce::game
